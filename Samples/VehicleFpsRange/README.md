# 坦克与开舱视角测试场

坦克在水平坐标 `(16000, 16000)` 附近生成，距原点约 22.6 公里。可以在同一台相机上切换车内、开舱和车外观察，用车体、手臂和细枪管比较不同尺度的几何与阴影。场景启动时用 Unity 基础网格生成车辆、靶标与遮挡物，天空使用 Unity 内置材质。

## 在编辑器运行

1. 使用 Unity 2022.3 LTS 的 3D URP 项目。参考环境为 Unity 2022.3.60f1 和 URP 14.0.12，渲染路径为 Forward。
2. 从仓库复制 `Assets/UseLocalModelView` 到项目的 `Assets`。在 Package Manager 中安装 Input System，参考版本为 1.11.2。在 **Project Settings → Player → Other Settings → Active Input Handling** 选择 **Input System Package (New)** 或 **Both**。如果 Unity 提示重启，重启编辑器。
3. 将整个 `Samples/VehicleFpsRange` 文件夹连同其中的 `.meta` 复制到项目的 `Assets/Samples/` 下。样例场景、Builder 和管线资产沿用源工程的 GUID，并对独立导入做了适配。已有这些文件的项目可以在单独工程里体验样例，或先核对差异，再合并到相应文件。
4. 双击 `VehicleFpsRange.unity` 并进入 Play Mode。场景的 Builder 在活动期间使用 `Settings/VehicleFpsRange_URP.asset`，恢复原画质管线的逻辑也在 Builder 中。该资产引用示例专用 Forward Renderer，其中已挂好 Character Local Model View Renderer Feature。
5. 在 Hierarchy 中选中运行时生成的 `Tank`，找到 **Character Local Model View → Use Local Model View**。在相同机位切换开关，观察手臂、红点、车顶和地面投影。HUD 显示坦克世界坐标、水平原点距离及相机在坦克根节点中的位置。

这个场景可直接使用默认碰撞层。如果项目已经有 `Player`、`Ground` 和 `Object` 层，生成器会使用相应层。自定义过 Layer Collision Matrix 的项目需要允许坦克与地面互相碰撞。

## 观察与操作

| 按键 | 用途 |
| --- | --- |
| WASD、空格 | 驾驶与刹车 |
| C | 探身或缩回舱内 |
| V | 切换当前乘员视角与第三人称 |
| 第三人称按住 Alt 移动鼠标 | 绕车观察，同时保留炮塔指向 |
| 闭舱时移动鼠标 | 控制炮塔与炮管俯仰 |
| 开舱后按住鼠标右键 | 通过红点瞄具观察 |
| 鼠标左键、R | 按当前乘员状态进行测试射击、步枪换弹 |
| Esc | 切换鼠标锁定 |

在第三人称绕到侧上方，可以看到主炮影从车体落向地面的过程以及随炮塔旋转的承托座圈。打开舱盖并向下看，可以观察步枪和手臂投到炮塔上的阴影。红点使用原始透明材质绘制。

## 阴影配置与构建

测试场使用 2048 主光阴影图集、50 米阴影距离和三级级联，分割比例为 0.034、0.34，法线偏移为 0.4。URP 会根据当前相机计算级联包围球。默认由场景阴影图同时提供车辆自阴影和环境遮挡。在进入 Play Mode 前勾选场景 Builder 上的 **Use Local Self Shadow Map**，即可额外启用近景自阴影图做对照。

构建该示例的独立 Player 时，将场景加入 **File → Build Settings → Scenes In Build**，同时把 `VehicleFpsRange_URP.asset` 指派到 Graphics 的默认管线或目标平台已启用的一个 Quality 等级。URP 构建时据此收集三级级联与软阴影所需的 Shader 变体。若只在编辑器运行，可直接使用场景已有的管线引用。
