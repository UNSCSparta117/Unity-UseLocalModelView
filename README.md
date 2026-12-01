# Use Local Model View

Unity 2022.3 + URP 14 下的角色与载具局部空间绘制。根节点和摄像机仍留在大世界坐标里。蒙皮在根节点局部空间完成，刚性网格用同一条局部链；光照使用以当前相机为原点的相对世界坐标。

说明见 [Docs/Use-Local-Model-View.md](Docs/Use-Local-Model-View.md)。

## 目录

```text
Assets/UseLocalModelView/Scripts/CharacterLocalModelView.cs
Assets/UseLocalModelView/Scripts/CharacterLocalModelViewRendererFeature.cs
Assets/UseLocalModelView/Scripts/LocalSpacePose.cs
Assets/UseLocalModelView/Shaders/CharacterLocalModelView.shader
Docs/Use-Local-Model-View.md
```

`.meta` 与 OperationMaverick 工程里的脚本、Shader GUID 一致。

## 放进 Unity 工程

把 `Assets/UseLocalModelView` 拷进目标工程的 `Assets` 目录。工程需要 URP 14（Unity 2022.3 对应的 Universal RP）。

在 URP Renderer 资产上添加 **Character Local Model View**。

`CharacterLocalModelView` 挂在角色或载具根节点上。把要绘制的相机拖进组件的 **Cameras**。这些相机必须是根节点的子物体。不要留空后指望自动收集，小地图和画中画相机不该画这套局部网格。玩家生成之后才有的相机，调用 `SetCameras` 绑定并重建缓冲。

根下的 `SkinnedMeshRenderer` 和 `MeshRenderer` 会被接管：开启后可见像素改由局部绘制，原渲染器改为只投射阴影。自定义 Shader 的自身阴影来自一张相机相对的 1024 阴影图。保留原 Shader 的网格在绘制期间使用本帧的相机相对级联矩阵，场景阴影图仍由 URP 生成。根下暂时没有网格也可以先挂上组件，武器实例化之后会自动收进来。只切换已有网格的显隐不会重建材质；增删网格才会。

- 蒙皮网格需要 BlendIndices，骨骼不超过 128 根，每顶点最多 4 个权重。
- URP Lit 刚性网格走 `OperationMaverick/CharacterLocalModelView` 的 PBR。没勾选 Emission 的材质不会把残留的自发光颜色画出来。
- 全息准星等非 Lit Shader 保留原材质，绘制平移来自局部链，不使用世界坐标相减。透明网格在透明物体之后绘制。
- 换装后调用 `MarkRenderersDirty()`。手部 IK、开镜和后坐力用 `LocalSpacePose`，不要把世界坐标回写成 `localPosition`。
- 组件上的 Shader 引用要在预制体里拖好。运行时 `AddComponent` 且该引用为空时，独立包可能裁掉 `Shader.Find("OperationMaverick/CharacterLocalModelView")`。把这支 Shader 放进 **Always Included Shaders**，或在 Inspector 上指定。

这个文件夹不要再放进 OperationMaverick 的 `Assets` 里，否则这些类型会被编译两次。
