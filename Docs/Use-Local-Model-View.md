# Use Local Model View：大世界坐标下的角色与载具绘制

> 本文说明这套方案现在怎么做。工程基线是 Unity 2022.3.60f1 和 URP 14.0.12。它先在空战场景的 F-15C 上验证，绘制路径按第一人称和载具射击来写：手臂、枪械、瞄具和刚性配件都可以留在大世界坐标里，可见像素不再依赖那次大数平移。

## 一句话概括

Use Local Model View **不会把角色、载具或摄像机搬到原点**。Rigidbody、动画、碰撞和 HUD 仍用原来的世界坐标。

它只换掉角色根节点下面那些网格的可见绘制。蒙皮先在根节点局部空间里完成，刚性网格用同一条局部链得到 `MeshToRoot`。两者再乘相机相对变换和原来的投影。光照使用「相机在原点」的相对世界坐标，这样阴影、附加光和反射不必再拿很大的世界平移去做一次加减。

## 为什么要这样做

普通绘制是：

```text
clipPosition = Projection × View × Model × meshVertex
```

Model 和 View 都带着世界平移。人和相机离原点很远时，单精度浮点会在相减之前丢掉毫米级位移，第一人称的枪和准星会比机体更明显。

这条路径没有改成双精度，也没有做整场景浮动原点。它让**角色根下的可见网格**直接使用局部变换。场景、弹体、粒子和另一台画中画瞄具相机仍走 URP 原来的世界坐标。

## 它和「把角色放在原点」的差别

| 项目 | 当前做法 |
|---|---|
| 角色或载具根节点、Rigidbody | 仍在游戏世界里运动 |
| 飞行、碰撞、武器逻辑、HUD | 继续用原来的游戏逻辑 |
| 摄像机 | 仍是原来的摄像机，且必须是根节点的子物体 |
| 蒙皮网格的可见像素 | 自定义 Shader，在根节点局部空间蒙皮后投影 |
| 枪、配件等刚性网格 | 同一套局部矩阵；URP Lit 走自定义 PBR，专用 Shader 保留原材质 |
| 阴影 | 场景投影仍由 Shadows Only 的原 Renderer 投进 URP 世界阴影图。自定义 Shader 的自身阴影来自一张相机相对的局部阴影图。保留原 Shader 的网格，在绘制期间改用本帧的相机相对级联矩阵，画完写回 |
| 其他物体与环境 | URP 原有路径 |

## 每个顶点经过哪些坐标

蒙皮：

```text
网格顶点
  → 最多 4 个骨骼权重，蒙皮到角色根局部空间
  → LocalMVP 投影到屏幕
  → 同时变到「相机在原点」的相对世界空间，供阴影、附加光、反射和法线使用
```

刚性网格把第一步换成 `MeshToRoot`。这条矩阵每帧按当前挂点的 `localPosition`、`localRotation`、`localScale` 重算，所以握把、瞄具会跟着骨骼动。

```text
clipPosition = GPUProjection × RootToCamera × MeshToRoot × meshVertex
```

蒙皮时 `MeshToRoot` 是单位矩阵，骨骼矩阵已经把顶点带到根节点。相对世界坐标保留根节点世界矩阵的左上 3×3，平移不用两个世界坐标相减。相机在根节点局部空间中的位置来自局部链，再乘这组旋转和缩放：

```text
relativeWorld.translation = WorldFromRoot.MultiplyVector(−cameraPosInRoot)
positionRWS = relativeWorld × rootLocalPosition
```

`positionRWS` 和角色尺寸同一量级。相机在这套坐标的原点附近。

## 绘制是怎么接进 URP 的

`CharacterLocalModelView` 挂在角色或载具根上。要绘制的相机填在组件自己的 **Cameras** 数组里，必须是根节点的子物体。数组留空时不会自动搜集子相机，避免把小地图或画中画相机算进去。玩家生成之后才创建的相机，用 `SetCameras` 写入并重建缓冲。根下暂时没有网格也可以先启用；武器之后挂上来，下一帧会按新增的渲染器收进来。开关已有网格的显隐不会重建材质。

URP Renderer 上要有 `CharacterLocalModelViewRendererFeature`。Feature 在两个时机提交 CommandBuffer：

- 不透明：`BeforeRenderingOpaques`
- 透明：`AfterRenderingTransparents`，让不写深度的瞄具和座舱玻璃画在枪口焰、烟雾和云之后

CommandBuffer 内部把 `_WorldSpaceCameraPos` 设为 0，画完恢复。保留原 Shader 的主光阴影淡出因此按相机相对距离计算。自定义 Shader 的自身阴影不走 URP 级联，没有这段淡出。只有网格里存在需要保留原 Shader 的子材质时，才会把视图矩阵改成「相机在原点、旋转不变」，并用 URP 当帧的视图矩阵和未做 GPU 转换的投影矩阵还原。自定义 Shader 自己乘 `LocalMVP`，不读这次替换的视图矩阵。URP 下不透明和透明 Pass 共用同一份当帧缓冲，不会在 `beginCameraRendering` 里再构建一次。不透明阶段如果有自定义 PBR，会先提交局部阴影 CommandBuffer；透明阶段只复用这张图。

开启局部绘制后，被接管的 Renderer 改为 **Shadows Only**：彩色像素不再由它画，它仍负责投进 URP 的世界阴影图。这张图在大世界坐标里光栅，角色投到地面上的影子仍可能发飘。自定义 Shader 另渲一张 1024 的局部阴影图，只用来接收自身阴影。关掉 **Use Local Model View**，或 Feature 不可用时，阴影模式恢复原状。

收集范围是根节点下的 `SkinnedMeshRenderer` 和 `MeshRenderer`。没有网格、不在根层级里、或者带 `CanvasRenderer` 的对象会跳过。判定按每张子材质分开：`TextMeshPro`、`UI/`、`Sprites/`、`Hidden/` 留原 Shader；Lit、Simple Lit、Baked Lit、Complex Lit 和 Standard 换成局部 PBR；其余专用 Shader 也留原材质。一个渲染器里如果全是被跳过的 Shader，就继续交给 URP。只要有一张子材质要接管，整份渲染器改为只投射阴影，被跳过的子材质仍用原 Shader 画在同一条相机相对路径里，避免弹药数字或仪表被 PBR 换掉。换枪、装卸配件后调用 `MarkRenderersDirty()`。不调用的话，下一帧用预先分配的列表核对渲染器数量、实例和启用状态。

## 两类网格怎么画

### 蒙皮，以及 URP Lit 刚性网格

这两类里，蒙皮网格以及 Lit 系刚性子材质使用 `OperationMaverick/CharacterLocalModelView`。运行时会按对应源材质复制一张，抄走反照率、法线、金属度、光滑度、遮蔽、透明混合和裁剪。自发光只在源材质启用了 `_EMISSION` 关键字时保留；取消勾选后，材质里残留的 `_EmissionColor` 会写成黑色。法线贴图使用自己的 `_BumpMap_ST`。刚性网格按每张子材质判断，而不是只看第一张：

- `Universal Render Pipeline/Lit`
- `Universal Render Pipeline/Simple Lit`
- `Universal Render Pipeline/Baked Lit`
- `Universal Render Pipeline/Complex Lit`
- `Standard`

片元使用 URP 的 `InitializeBRDFData`、`EnvironmentBRDF` 和 `LightingPhysicallyBased` 组成光照，不再调用 `UniversalFragmentPBR`。环境高光只来自这支 Shader 自己采样的反射立方体贴图，`_GlossyReflections` 关掉时这一项也不再叠加天空盒底色。主光自身阴影采样局部阴影图，着色器不再平移 `_MainLightWorldToShadow`。附加光阴影仍在着色器里把 URP 切片矩阵右乘相机位置。没有接入屏幕空间阴影变体，避免在没有深度预通道时采样到背后的地面。`LocalMVP` 使用当帧的 `GetProjectionMatrix()`，视图覆盖使用当帧的 `GetViewMatrix()`，从而和 TAA 抖动保持同一相位。

`DrawMesh` 拿不到每个物体自己的附加光索引，所以这支 Shader 不开启 `_ADDITIONAL_LIGHTS`。附加光另传最多 8 盏，位置用 `UniversalRenderPipeline.InitializeLightConstants_Common` 编成 URP 的距离和锥角衰减，点光和聚光再减去相机位置，然后用 `LightingPhysicallyBased` 加上。附加光阴影仍按 URP 的阴影切片采样，并右乘相机平移。

环境高光由每个 Renderer 自己的最近一枚反射探针提供，可选 Box Projection，再和默认环境贴图按权重混合。球谐在角色根的真实世界坐标上每帧采样一次，并按 Unity `ShadeSH9` 的方式把 \(L_2^0\) 折进常数项和 \(z^2\) 项。法线方向与世界方向一致。雾用局部投影的裁剪深度。

细节贴图、视差和 Clear Coat 没有进这支 Shader。需要这些效果、又必须是 Lit 的部件，目前会退到上面的金属度、光滑度、法线和自发光子集。

### 专用 Shader

全息准星、发光机瞄和其他非 Lit Shader 保留原材质。绘制矩阵沿用该网格世界矩阵的左上 3×3，平移列是 `WorldFromRoot.MultiplyVector(meshPosInRoot − cameraPosInRoot)`。视图矩阵来自当帧的 `GetViewMatrix()`，只把平移列写成 0。这样顶点变换不再做两个大世界坐标的相减，也和 TAA 使用同一套视图。原 Shader 里的 `TransformObjectToWorld` 和 `TransformWorldToHClip` 得到的是相机相对位置。没有这类材质时，不会改全局视图矩阵。没有实际绘制的队列也不会写入相机位置。

自定义 Shader 的投影是否上下翻转，在 URP 渲染过程中用 `cameraData.IsCameraProjectionMatrixFlipped()`。没有 RenderingData 的内置回退路径仍按目标纹理和编辑器来判断。

画中画倍率镜是另一台相机在画远处场景。这次绘制改不到那台相机里的世界坐标。

## 骨骼和权重

骨骼矩阵沿父节点累乘局部 TRS，不读骨骼的世界矩阵：

```text
BoneToRoot = 骨骼到根节点的局部变换链
LocalBoneMatrix = BoneToRoot × BindPose
```

`_LocalBoneMatrices` 有 128 项。超过 128 根会在收集时失败。顶点最多混合 4 个权重；网格若只有 1 到 3 个，多余分量当 0，再归一化。蒙皮网格必须有 BlendIndices，且每根骨骼都在根节点下面。

## 手部 IK、开镜和后坐力

渲染只能保证「干净的局部姿势到像素」不再经过大世界平移。脚本若先读 `transform.position`，再 `InverseTransformPoint` 写回骨骼，两次大数都是 float，毫米误差在写入骨骼之前就已经没了。

`LocalSpacePose` 只沿局部链计算：

- `TryGetPosition` / `TryGetRotation`：目标在根节点局部空间中的位置和旋转。
- `SetLocalPose`：直接写 `localPosition` 和 `localRotation`。
- `SolveTwoBone`：上臂、前臂和末端都在根局部空间里求解。`targetRootLocal` 和 `poleRootLocal` 也必须是根局部坐标，例如护木挂点的局部位置，而不是世界坐标。

后坐力、晃动和开镜用局部姿势混合。面向远处敌人的朝向可以用世界方向；贴在镜头前的对准不能走世界坐标回写。Unity 的 `OnAnimatorIK` 和 Animation Rigging 默认把目标写成世界坐标，接入手部时要改成相对角色根的目标。这个组件不会替那些系统改写。

## 主光阴影

可见几何在相机相对坐标里。URP 的级联矩阵按真实世界坐标存放，而且写在 CommandBuffer 里，CPU 上的 `Shader.GetGlobal*` 在提交前读不到本帧。

保留原 Shader 的网格会采样这些全局矩阵。局部绘制开始前，用本帧的 `CullingResults.ComputeDirectionalShadowMatricesAndCullingPrimitives`（通过 `ShadowUtils.ExtractDirectionalLightMatrix`，参数与 URP 主光阴影 Pass 相同）重算级联。矩阵右乘 `Translate(相机世界坐标)`，级联球心减去同一位置，半径不动。绘制结束后把未平移的矩阵和球心写回去，场景里其他物体仍用世界空间阴影。自定义 Shader 不再对这组矩阵做一次平移，否则会偏两次。

```text
worldToShadow × Translate(camera) × positionRWS
    = worldToShadow × worldPosition
```

这一步只让保留原 Shader 的采样和网格对齐。阴影图仍由世界空间的 Shadows Only Renderer 光栅，远距离下投到地面上的影子还可能闪。

自定义 Shader 的自身阴影不采样这张世界阴影图。不透明阶段用同一套局部蒙皮和 `MeshToRoot`，沿主光方向对「相机在原点」的相对世界为每台相机渲一张 1024 正交阴影图，只给 `CharacterLocalModelView.shader` 采样。光源位置来自局部链上的相对原点，矩阵里没有大世界坐标。透明阶段复用这张图。附加光阴影仍采样 URP 的附加光阴影图，并在着色器里右乘相机位置。

## 如何开关

在测试场景里选中挂有 `CharacterLocalModelView` 的根节点，使用 **Use Local Model View**。

- 勾选：可见网格由局部绘制接管，原 Renderer 改为只投射阴影。
- 取消勾选：恢复原来的 URP 绘制。

Renderer Feature 要留在 URP Renderer 上。多份画质 Renderer 同时存在时，只要还有一份 Feature 活着，局部绘制就保持可用。Feature 全部销毁后，组件不再维持局部绘制。

## 适用范围和限制

- 自定义 Shader 的 PBR 覆盖反照率、法线、金属度、光滑度、遮蔽、自发光、主光、最多 8 盏附加光、球谐、单探针反射和雾。它不是完整的 `URP/Lit`。
- 专用 Shader 走原材质和被临时替换的视图矩阵，适用于 Unlit、自发光，或需要实时阴影的材质。绘制期间主光级联矩阵改成相机相对，画完写回。Shader Graph Lit 留在这条分支时，阴影和网格对齐；它采样的仍是世界空间阴影图，远距离下还可能闪。它自己若不用 Unity 标准物体矩阵，而在顶点阶段另算位置，视图替换也帮不到它。
- 彩色像素避开了大世界平移。自定义 Shader 的自身阴影在局部空间生成。角色投到场景上的影子仍来自世界空间阴影图。
- 只绘制组件 **Cameras** 数组里、并且挂在根节点下的相机。
- 运行时用 `AddComponent` 挂上、且没有在 Inspector 里指定 Shader 时，独立包可能裁掉 `Shader.Find` 用到的 Shader。预制体上拖好 Shader，或把它放进 Always Included Shaders。
- 骨骼上限 128，每顶点最多 4 个权重。
- 反射只用最近的一枚探针，加上默认环境贴图。
- 子网格数量多于材质槽时，多出来的子网格不会画。Unity 原生渲染器会改用最后一张材质。网格和材质数量一致时碰不到。
- `LocalSpacePose.SolveTwoBone` 假定前臂的父节点就是上臂。常规手臂这样绑即可。中间有扭转骨时要改成取 `lower.parent` 的旋转。祖先存在负缩放时，`Matrix4x4.rotation` 会丢掉符号。
- 物理、碰撞、武器逻辑和 HUD 的大坐标误差不在这条绘制路径里解决。手部 IK 必须调用 `LocalSpacePose`，或自己做同等的局部运算。

## 相关文件

- `Assets/Scripts/Rendering/CharacterLocalModelView.cs`：收集网格、局部矩阵、PBR 材质、专用 Shader 绘制、光照数据。
- `Assets/Scripts/Rendering/CharacterLocalModelViewRendererFeature.cs`：不透明阶段先提交局部阴影图，再提交彩色 CommandBuffer；透明物体之后只提交彩色缓冲。
- `Assets/Scripts/Rendering/LocalSpacePose.cs`：根节点局部空间的姿势读取、写回和 Two-Bone IK。
- `Assets/Shaders/CharacterLocalModelView.shader`：4 权重蒙皮、刚性 `MeshToRoot`、URP 的 `EnvironmentBRDF` / `LightingPhysicallyBased`、局部自身阴影，以及相机相对的附加光阴影。
- `Assets/Settings/OperationMaverick_UniversalRenderer.asset`：挂载 Renderer Feature 的 URP Renderer。
