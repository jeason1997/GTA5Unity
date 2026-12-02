# GTA V Enhanced · CodeWalker 地图视图的 Unity 移植

## 第一阶段

Unity 6000.3.18f1（Windows x64，Direct3D 11）在进程内编译、运行 CodeWalker 的世界和渲染代码。场景相机控制 GTA 世界里的机位。地图视图沿用 CodeWalker 的 RPF 读取、空间索引、模型和纹理缓存、LOD 选择、天气、光照和原版着色器。

## Unity 原生渲染

`Assets/Scenes/CodeWalkerMap.unity` 默认勾选相机组件的 **Unity World Rendering**。World、Ymaps 和 Model 都由 Unity 提交网格，继续使用 CodeWalker 的档案读取、可见性与 LOD 数据。取消勾选可切回原版渲染。原生启动时无需创建 CodeWalker 的 D3D 设备。

场景中的地图相机在运行时创建 Unity Mesh、贴图和材质参数，并通过相机的 CommandBuffer 提交地图绘制。当前工程面向 Windows x64，需要本机 GTA V Enhanced 目录。原版路径另外使用 Windows D3D11 共享纹理插件。

原生路径使用 GTA 的贴图和模型数据，包含地形混合、草实例、水面、随时间变化的天空和光照、方向阴影、远处夜景灯以及道路和导航覆盖层。水面与光照使用 Unity 实现的近似效果。

用 `./Tools/VerifyStage1.ps1 -Native` 在后台验证原生渲染。可用 `-ProjectPath` 指定隔离的工程副本。测试截图在 `Builds/Verification`，日志为 `Logs/unity-native-verification.log`。

用 `./Tools/VerifyVisualParity.ps1 -ProjectPath <工程副本>` 采集原版和原生的同机位画面并对照。脚本使用 Unity 6000.3.18f1、D3D11 和 Python Pillow。五个固定机位涵盖城区两个角度、海岸、郊外和城区夜景。每个机位使用相同的游戏档案、相机、天气和时间，各保存一张 960 × 540 PNG。结果目录为工程副本下的 `Builds/Verification/VisualParity`，内含原始截图、差异图和 `metrics.json`。

每个机位都要通过三项阈值。RGB 平均绝对误差上限为 0.10，缩至 120 × 68 后上限为 0.065，按 8 × 6 网格比较时最差区域上限为 0.14。自动检查返回非零表示仍有机位未通过。

### 在编辑器里看地图

打开 `Assets/Scenes/CodeWalkerMap.unity`。相机上的 **Code Walker World View** 组件指定 GTA V Enhanced 游戏目录，当前预设为 `F:/SteamLibrary/steamapps/common/Grand Theft Auto V Enhanced`。进入 Play 后等待资源索引和模型加载，Game 视图会显示城区。Play 期间改变该相机的 Transform，可以检查其他机位。Unity 坐标的 Y 为高度，对应 GTA 的 Z。

### 键鼠与菜单

在 Game 视图中，WASD 飞行，R/F 升降，Shift 五倍加速，Ctrl 减速。左键拖动转向，在 2D 地图中则平移。滚轮或 Z/X 缩放并改变飞行速度。右键拖动改变一天中的时间，也可以在 Lighting 里选择直接调整太阳方向。

右上角的 << 展开工具箱。View → World 提供地图和加载选项。Options → General 提供相机模式及反转鼠标，Options → Render 提供绘制选项，Options → Lighting 提供时间、天气和太阳控制。

### 源码入口

| 位置 | 职责 |
| --- | --- |
| `Assets/CodeWalker/Core/GameFiles/` | RPF、YMAP、YTYP、YDR、YDD、YTD 等格式及 GameFileCache |
| `Assets/CodeWalker/Core/World/Space.cs` | 世界空间索引与可见地图查询 |
| `Assets/CodeWalker/Rendering/Renderer.cs` | 原版世界绘制和 RenderLodManager |
| `Assets/CodeWalker/Rendering/ShaderManager.cs`、`Shaders/` | 原有 Direct3D 11 绘制通道及着色器参数 |
| `Assets/Scripts/GtaWorldSource.cs` | 以增强版模式初始化 CodeWalker 资源缓存和空间索引 |
| `Assets/Scripts/CodeWalkerWorldView.cs` | Unity 的场景生命周期、资源加载线程、相机姿态与逐帧世界绘制 |
| `Assets/CodeWalker/Rendering/DirectX/DXManager.cs` | 在与 Unity 相同的显卡上建立 CodeWalker 绘制目标 |
| `Tools/UnityD3D11Bridge/CodeWalkerD3D11.cpp` | 在 Unity 渲染线程将共享的 GPU 纹理复制到相机使用的 RenderTexture |

原着色器和解析元数据放在 `Assets/StreamingAssets/CodeWalker`，SharpDX 托管依赖及 Windows x64 原生插件在 `Assets/Plugins`。游戏资源直接从 Steam 安装目录读取。视图内部渲染分辨率为 960 × 540。

资源加载按 CodeWalker 默认配置启动，包括 2 GiB 文件缓存、10 秒缓存寿命及原有的 DLC、Mods 初始设置。移植时适配了 Unity 的资源路径和 Mono 的 XML 枚举读取。文件缓存沿用原实现，修正了首次请求未记录使用时间、达到单轮上限后仍多取出一个请求的问题。

### 后台验收

在项目根目录运行 `./Tools/VerifyStage1.ps1`。脚本用隐藏的 Unity 编辑器进入 Play Mode，检查实际可见 YMAP、已绘制几何和已加载纹理，然后平移并旋转相机，验证两个画面有差异。两个机位的 PNG 放在 `Builds/Verification`，运行数据写入 `Logs/stage1-editor-play.log`。需要 Windows 独立版时，编辑器菜单 **GTA V → Build Windows Viewer** 可单独构建。

源码基于本机 CodeWalker 对应的 `41fbbe748e47a2141886d81ed213fac2e3cbfbab`。项目保留原作者说明和第三方 notice。[CodeWalker 上游](https://github.com/dexyfex/CodeWalker) · [对应版本](https://github.com/crxhvrd/CodeWalkerProjects/tree/41fbbe748e47a2141886d81ed213fac2e3cbfbab)
