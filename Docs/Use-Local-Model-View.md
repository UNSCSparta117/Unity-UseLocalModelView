# Use Local Model View 的工作原理

在离原点很远的载具里，人眼往往先在贴近镜头的座舱边框、仪表和瞄具上发现抖动。玩家、相机和瞄具明明挂在同一棵 Transform 树上，为什么它们还会相对滑动？

以 Unity 单位为米计算，靠近坐标 `16000` 时，相邻两个单精度浮点数已经相差约 **0.98 毫米**。一个挂点先被写成世界坐标，再减去相机的世界坐标，两次运算之间就可能丢掉亚毫米位移。摄像机离物体越近，这点误差越容易投影成可见的像素偏移。

Use Local Model View 从根节点以下的局部变换直接算出镜头所见的顶点位置。玩家、物理和摄像机仍在原来的大世界坐标上运行。本文对应 **Unity 2022.3.60f1、URP 14.0.12、Universal Renderer 的 Forward 路径**。[返回项目与接入说明](../README.md)

## 一、从模型顶点到屏幕

设 `R` 是载具根节点。摄像机可以挂在炮塔、座椅、观察支架等多层节点下，只要向上追溯能够找到 `R`。组件从目标节点开始，把沿途各节点的 `localPosition`、`localRotation`、`localScale` 组装成矩阵并向左累乘，到达 `R` 就停止。刚性网格和摄像机使用同一条求解规则，分别得到 `MeshToRoot` 和 `CameraToRoot`。

采用列向量时，刚性网格的顶点依次经过以下变换。

```text
RootToView = Scale(1, 1, −1) × inverse(CameraToRoot)
LocalMVP   = GPUProjection × RootToView
clipPos    = LocalMVP × MeshToRoot × meshVertex
```

这里求逆的矩阵只含相机相对角色根节点的位姿。即使载具的世界 X 坐标是 32000，相机在驾驶座上半米的移动仍以半米参与计算。Z 轴翻转处理 Unity Transform 前方和观察空间前方的约定。投影来自当前相机，GPU 投影矩阵还考虑了当前 URP 渲染目标的翻转。实现可从 `TryBuildLocalToRoot`、`BuildCameraDrawBuffers` 和着色器的 `vert` 顺着阅读。[根节点与相机变换](../Assets/UseLocalModelView/Scripts/CharacterLocalModelView.cs) · [顶点着色器](../Assets/UseLocalModelView/Shaders/CharacterLocalModelView.shader)

下面两条局部变换链在观察空间汇合。把相机从座椅切换到车外支架时，组件从新挂点重新计算相机到载具根的变换。

```mermaid
flowchart LR
    M["模型顶点"] --> R["载具根空间顶点"]
    C["相机到载具根的局部变换"] --> V["根到观察空间的矩阵"]
    R --> X["观察空间顶点"]
    V --> X
    X --> P["当前相机投影"]
    P --> S["屏幕"]
```

### 蒙皮和手部姿势

对蒙皮网格，每根骨骼同样先沿局部层级求出 `BoneToRoot`，再乘对应的绑定姿势 `bindPose`。顶点着色器按权重混合这些矩阵变换后的顶点，此时顶点已经位于角色根空间，可以直接乘 `LocalMVP`。每个蒙皮网格支持 **1–128 根骨骼、每顶点最多 4 个权重**。绑定姿势和骨骼数量需要一致，网格需要提供 `BlendIndices`，骨骼需要位于同一根层级。收集阶段遇到无法处理的蒙皮网格，会终止该组件本轮接管。Blend Shape 形变不在这条手写蒙皮路径中。

姿势输入也要有足够精度。如果手部 IK 在大世界里先算出一个已经量化的握持点，再写回骨骼，精确的投影矩阵无法补回丢掉的位移。`LocalSpacePose` 可以直接读取根空间中的握把和肘部引导点，并在该空间求解双骨骼 IK。`SolveTwoBone` 适合上臂、前臂直接相接的骨链。带中间扭转骨的骨架需要单独适配。[局部姿势与 IK](../Assets/UseLocalModelView/Scripts/LocalSpacePose.cs)

## 二、为什么可以照亮局部绘制的物体

投影只需要观察空间的位置，但太阳方向、环境反射和附加光来自世界。为让两者使用相同的方向，组件为光照保留**世界坐标轴的方向**，同时把光照计算的原点放到相机上。设 `A` 是角色根世界矩阵左上角的 3×3 线性部分，`cameraInRoot` 来自前面的局部矩阵。

```text
positionRWS = A × (vertexInRoot − cameraInRoot)
```

这就是代码中的相机相对世界位置（RWS）。太阳向下照在车顶上，车身怎么转、摄像机怎么环绕，光照的世界方向都能保持一致。手工绘制时，命令缓冲将 `_WorldSpaceCameraPos` 临时设为零，结束后恢复该相机的世界位置。

### 主平行光的场景阴影

建筑投到车身的影子存放在 URP 的主光阴影图集里。组件从本次渲染的剔除结果和阴影配置取得各级联的变换，用 `ShadowUtils.ExtractDirectionalLightMatrix` 重建矩阵。设 `M` 是 URP 的世界到阴影矩阵，`C` 是相机世界位置，对应的相对变换可以写成下面的形式。

```text
M_relative = M × Translate(C)
M_relative × positionRWS = M × positionWS       （齐次点，w = 1）
cascadeCenterRWS = cascadeCenterWS − C
```

C# 在提交这些网格前绑定相对矩阵和级联球心，并在该队列绘制后恢复世界空间数据。自定义 PBR 的 `SampleSceneShadow` 逐像素选级联，直接读主光图集，采用 URP 的强度、过滤和阴影距离淡出。即使启用了屏幕空间阴影变体，这支接收器仍读图集，以免背景深度被误当作手工绘制物体的深度。外界物体和载具自身的投影都可以出现在同一张图中。[主光矩阵构造与绑定](../Assets/UseLocalModelView/Scripts/CharacterLocalModelView.cs) · [主光接收器](../Assets/UseLocalModelView/Shaders/CharacterLocalModelView.shader)

### 可选的近景自阴影

`Use Local Self Shadow Map` 控制额外的 **1024 × 1024** 局部深度图。适用例子是驾驶舱里距离眼睛很近的部件。开关启用、有合适的主光且相机符合 `Local Self Shadow Cameras` 选择时，组件可以将本层级符合条件的投射网格再画一次。该列表留空表示所有已注册的视角均可使用。额外阴影图在需要时分配，组件释放相机缓冲时一并释放。

接收端对场景图和局部图取较小的可见度，即 `min(sceneVisibility, localVisibility)`，避免同一份遮挡被相乘两次。调用 `SetLocalSelfShadowFiltering(true)` 后，局部图跟随主灯的阴影强度，并在主灯使用软阴影时进行加权 3×3 采样。附加深度图的投射 Pass 以不透明队列几何为主，带孔遮罩或自定义顶点动画的材质应实际比较剪影。

**图集清晰度和几何抖动是两个可以独立测量的问题。** 例如在坦克测试场，把观察点放在距原点约 22.6 公里的位置，车外炮管的地面投影曾横跨两级，轮廓中途突然变糊。最终的测试场使用 2048 图集、50 米距离、三级级联，分割比例为 0.034 和 0.34，法线偏移为 0.4。复测时开舱近级约为 4.1 毫米/纹素，参考车外机位的主炮投影则完整落在第二级。这组数值针对该载具尺寸和相机距离。接入自己的场景时，观察近景接收面和远端投影分别落在哪一级，比仅看 Inspector 的分割比例更有意义。

## 三、材质和相机如何接入 URP

`CharacterLocalModelViewRendererFeature` 在 `BeforeRenderingOpaques` 提交局部不透明绘制，在 `AfterRenderingTransparents` 提交局部透明绘制。若启用局部自阴影，该相机的不透明队列先执行深度图命令。组件按子网格通过 `CommandBuffer.DrawMesh` 提交。不透明和透明队列可以复用同一相机本帧准备的矩阵与命令。[Renderer Feature](../Assets/UseLocalModelView/Scripts/CharacterLocalModelViewRendererFeature.cs)

| 网格或材质 | 当前提交方式 |
| --- | --- |
| 蒙皮网格的有效材质槽 | 每个槽生成局部 PBR 材质，顶点着色器完成局部蒙皮。 |
| 刚性网格上的 URP Lit、Simple Lit、Complex Lit、Baked Lit、Standard | 从源材质复制受支持的属性，交给同一支局部 PBR Shader。包括底色、法线、金属度、光滑度、遮蔽、自发光和部分透明/裁剪设置。 |
| 刚性网格上的其他专用 Shader | 保留原材质。组件把绘制矩阵的平移列换成精确的相机相对位置，并临时使用去掉平移的视图矩阵。原 Shader 需能用所选的前向 Pass 以及这种物体、相机矩阵组合工作。 |
| 刚性网格全部为 TextMeshPro、UI、Sprites 或 Hidden 类材质 | 整个网格保留原 Renderer。混合材质网格一旦被接管，上述槽会随其余子网格用原材质手工绘制。 |

原 Renderer 上启用了阴影投射的网格通常切到 `ShadowsOnly`，继续向场景图集投影。原本设置为 `Off` 的可见网格用 `forceRenderingOff` 抑制原生颜色提交，例如不投影的透明准星玻璃。组件记录来源状态，退出局部模式时恢复。这个抑制作用于原 Renderer 的所有相机。第三人称、后视镜或画中画需要看见同一角色时，应把对应相机纳入接入设计。参与绘制的相机要列在 `Cameras` 并位于角色根层级内。

### 接入现有材质时要核对什么

- **PBR 属性。** 替换 Shader 用 URP 的 BRDF 函数组合光照。Clear Coat、视差、细节材质、烘焙光照贴图等特性需要额外实现。Simple Lit 或 Baked Lit 经过替换后的外观也可能与原材质不同。材质属性在替换材质创建时复制。运行时更换源材质或修改其参数后，可调用 `MarkRenderersDirty()` 重建。
- **附加光、探针和雾。** 自定义 PBR 从本相机的可见灯列表中取最多 8 盏附加光，手工传入位置、颜色和衰减。环境漫反射使用在角色根真实世界位置每帧采样的球谐。反射取各 Renderer 的首个匹配探针并与默认环境贴图混合，支持相对坐标下的盒投影。雾使用投影深度。原材质分支的逐物体灯光索引和探针数据与这条手工 PBR 路径不同，需要单独核对。
- **Shader Graph 和世界坐标。** 刚性网格的原材质可以得到相机相对的物体位置。依赖绝对海拔、世界空间纹理锚点或自定义顶点位移的图，需要显式处理其坐标含义。仅保留原材质不能保证它的每项输入都与常规 URP Renderer 相同。
- **多通道效果。** Feature 手工提交前向颜色绘制。GBuffer、DepthNormals、逐物体运动矢量以及依赖这些数据的 SSAO、TAA 等效果需要分别核对。透明网格在常规透明队列之后提交，与场景玻璃、烟雾交叠时也需要检查顺序。Forward+ 的分簇光源选择和 Deferred 的 GBuffer 光照超出已验证的 Forward 配置。

## 四、如何验证移植效果

1. 在同一机位切换 `Use Local Model View`，比较远离原点时的近景边线和准星。保持角色、相机局部姿势、视场和动画阶段一致，才能看清开关引起的变化。
2. 临时用一个外部遮挡物给角色投影，再开关额外的局部自阴影图。比较受光面和遮挡面，检查角色向地面的投影，同时观察重叠处的亮度。
3. 换装时用 `MarkRenderersDirty()` 明确通知组件。直接子物体变化会标记刷新，更深层且未通知的 Renderer 增删由每 0.5 秒一次的签名核对发现。启用状态在绘制时读取。关闭局部模式后停止周期扫描，恢复原 Renderer 并释放相机命令缓冲。
4. 用 Frame Debugger 分别查看场景 ShadowCaster、可选的 `LOCAL_SHADOW` 和颜色 `LOCAL_MV`。记录相同画面下的 Draw Calls，再在目标平台单独测 CPU/GPU 帧时。额外自阴影会增加投射绘制。逐子网格提交、骨骼矩阵传输和探针查询也有成本。发布 Player 时，确认构建保留了局部 Shader 和实际启用的阴影变体。
