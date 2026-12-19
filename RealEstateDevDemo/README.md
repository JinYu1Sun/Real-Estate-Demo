# 房地产开发模拟器 Demo

基于所提供开发方案制作的 **Blender → Unity → C# 经营闭环** 工程。首版聚焦 P0：随机地图、公开竞价、勘测设计、施工组织、动态建造、70% 预售、回款与结算。

## 最快运行

1. 用 Unity `6000.0.23f1` 打开整个工程目录。
2. 等待 FBX 与字体导入，打开 `Assets/Scenes/Main.unity`。
3. 点击 **房地产 Demo → 检查 Demo 资源**。
4. 点击 Play；场景、地图、镜头和 UI 会自动生成。

只想试玩时无需先安装 Blender。.NET 8 SDK 仅运行核心测试时需要。

## 文档入口

- `Docs/手把手教程.md`：安装、试玩、改配置、Blender 重建、测试、打包、排错与速查表。
- `Docs/代码架构.md`：分层、模块职责、调用顺序、存档与扩展方法。
- `Docs/代码架构图.mmd`：完整 Mermaid 架构源文件；同目录附 SVG / PNG。
- `Docs/核心经营循环.mmd`：阶段与施工状态图。
- `Docs/Blender到Unity资产流水线.mmd`：模型生产与导入图。
- `Docs/验证与边界.md`：已经实测与尚未实测的明确清单。
- `CREDITS.md`：复用资产与字体来源说明。

## 目录

```text
Assets/
  Resources/
    Config/game_config.json   # 可调经营数值
    Fonts/NotoSansSC.otf      # 中文 UI 字体
    Models/SM_*.fbx           # 14 个 Blender 导出模型
  Scenes/Main.unity           # 空主场景，运行时自动组装
  Scripts/Core/               # 不依赖 Unity 的纯 C# 经营内核
  Scripts/Unity/              # 地图、UI、镜头、动画、存档
  Scripts/Editor/             # 资源检查、导入和打包菜单
  Shaders/GridTerrain.shader  # 顶点色地形
Docs/                         # 教程、架构图、验证说明
Tests/                        # .NET 8 核心自动化测试
Tools/Blender/                # bpy 建模、FBX 导出、渲染脚本和 .blend
Tools/AssetBridge/            # 可复用 GLB 转换工具
```

## 核心测试

在工程根目录运行：

```bash
dotnet run --project Tests/CoreSmokeTests.csproj -c Release
```

已通过结果为 `ALL GREEN: 64 assertions`。全量 C# 静态编译也已达到 0 错误、0 警告。

**验证边界**：当前环境没有真实 Unity Editor 运行时，因此没有声称 Unity 内已试玩、Windows 包已构建或 1080P 60 FPS 已验证。请按教程在本机完成最后一轮实机确认。
