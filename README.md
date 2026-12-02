# Use Local Model View

在固定世界原点的 Unity 游戏中，玩家离原点越远，驾驶舱边框、握持点和贴近镜头的瞄具越容易出现可见抖动。这个组件从角色根节点以下的局部变换直接计算模型到相机的矩阵，用它绘制刚性或蒙皮网格。角色、相机、物理和 HUD 仍可使用原来的世界坐标。

此源码快照对应 2026-12-02。参考环境为 **Unity 2022.3.60f1、URP 14.0.12、Universal Renderer / Forward**。局部 Shader 的目标级别为 4.5。这里提供可移植的源码与一个独立的坦克测试场。

- 阅读原理文档，了解顶点、骨骼、相机和阴影图集之间的变换，以及手工绘制对材质和渲染通道的影响。[技术文档](Docs/Use-Local-Model-View.md)
- 运行可选示例，可在距原点约 22.6 公里处观察坦克。可以从车内切到车外，原地对比局部模式的开启和关闭。[坦克测试场与操作说明](Samples/VehicleFpsRange/README.md)

## 接入自己的角色或载具

1. 把本仓库的 `Assets/UseLocalModelView` 文件夹及同级的 `UseLocalModelView.meta` 复制到目标 Unity 工程的 `Assets`。核心代码依赖 URP。新版沿用核心文件原有的 GUID。若项目已经装有这些类型，请更新原文件，以免 Unity 编译两份同名类。
2. 找到玩家相机实际使用的 **Universal Renderer Data**，在 **Add Renderer Feature** 中添加 **Character Local Model View Renderer Feature**。如果相机或画质档位会切换 Renderer，请核对那些 Renderer 的配置。
3. 在角色或载具根节点挂 **Character Local Model View**，把随包的 `CharacterLocalModelView.shader` 拖入 **Local Model View Shader**，将参与局部绘制的相机填入 **Cameras**。这些相机需要位于同一根节点下。运行时创建的相机可通过 `SetCameras(Camera[])` 指定。
4. 进入 Play Mode，在固定机位切换根节点上的 **Use Local Model View**。先核对角色轮廓、前后遮挡和挂点位置，再比较远离原点时的细微抖动。换装或改动源材质后，调用 `MarkRenderersDirty()` 刷新网格与替换材质。

## 阴影怎么选

主光的 URP 场景阴影图已经包含场景物体和角色投下的实时阴影。要评估它的效果，可以先关闭组件上的 **Use Local Self Shadow Map**，再让外部物体在角色表面投下一块阴影。

如果驾驶舱等近景部件需要更细的自阴影，可开启 **Use Local Self Shadow Map**。要把开销限制在驾驶舱相机，将该相机列入 **Local Self Shadow Cameras**。列表为空时，所有已注册的视角都可以使用额外的 1024 × 1024 阴影图。坦克示例默认使用 URP 场景图集，近景、中景和远景共享一套为测试场调过的三级级联。

## 材质与发布

蒙皮网格和采用 Lit 系材质的刚性网格使用随包的局部 PBR Shader，支持的材质属性会从源材质复制。刚性网格的专用材质可以保留原 Shader，并使用相机相对的绘制矩阵。依赖绝对世界坐标的效果、复杂 Shader Graph、自定义多 Pass 和运动矢量需要在目标项目中逐项验证。[材质、光照与兼容范围](Docs/Use-Local-Model-View.md)

运行时动态添加组件时，应让场景或预制体持有局部 Shader 的序列化引用，或将其加入 **Always Included Shaders**，以便构建 Player 时能找到它。随包的示例提供 Input System 操作和一份独立的 Forward Renderer。只接入核心功能时，导入 `Assets/UseLocalModelView` 即可。

## 导入验证

已在独立的 Unity 2022.3.60f1 工程导入随包内容并进入 Play Mode。验证项目使用 URP 14.0.12 和 Input System 1.11.2。编辑器识别了局部 Shader 的两个 Pass 和示例的 Renderer Feature，在水平坐标 `(16000, 16000)` 生成了坦克及炮塔承托座圈，并启用了局部绘制。验证范围为编辑器导入和运行。

## 文件与来源

| 文件 | 职责 |
| --- | --- |
| [CharacterLocalModelView.cs](Assets/UseLocalModelView/Scripts/CharacterLocalModelView.cs) | 收集网格、求局部矩阵、准备光照与逐相机绘制 |
| [CharacterLocalModelViewRendererFeature.cs](Assets/UseLocalModelView/Scripts/CharacterLocalModelViewRendererFeature.cs) | 将局部阴影、不透明和透明绘制接入 URP |
| [LocalSpacePose.cs](Assets/UseLocalModelView/Scripts/LocalSpacePose.cs) | 根空间位姿与双骨骼 IK |
| [CharacterLocalModelView.shader](Assets/UseLocalModelView/Shaders/CharacterLocalModelView.shader) | 局部蒙皮、前向 PBR 及可选自阴影投射 |

本实现开发和验证于 Operation Maverick 的本地 URP 移植工程。随包四个核心文件保留了原工程的 Unity GUID。上游项目作者代码的版权与许可声明随附于仓库中。[上游项目](https://github.com/lunetis/OperationMaverick) · [上游许可原文](LICENSES/OperationMaverick.txt)
