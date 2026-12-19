# 资产、工具与来源说明

## 原创 / 本工程生成

- 经营内核、Unity 表现层、编辑器工具、测试与教程：为本 Demo 编写的 C# 代码。
- `Tools/Blender/build_assets.py`：参数化低模建模、资产组织、FBX 导出与总览场景。
- 五阶段施工模型中的 Stage0—Stage3、泵车、运输车、供应商、队伍办公室、学校、医院和总部：由该脚本生成。
- 地形、道路和格网：Unity C# 运行时生成，不依赖外部场景模型。

## 复用的可编辑设计资产

以下对象来自会话中可访问的平台设计资产库，经 Three.js → GLB → Blender 后保留层级与根变换，再导出 FBX：

| 库内标识 | 对象 | 本工程用途 |
|---|---|---|
| `05-V7-0004` | Tower crane | `SM_TowerCrane` |
| `05-V7-0001` | CAT 323D crawler excavator | `SM_Excavator` |
| `02-G4-0042` | Terracotta-band mid-rise / 低模楼 | `SM_Building_Stage4` |

调整内容：统一以 `SM_*` 根节点组织；成品楼缩放至施工占位模型相近尺度；移除 Node 环境无法解码的纹理引用，Demo 使用低模纯色材质表现；导出 Unity 所需 FBX。

随包 GLB 位于 `Tools/Blender/Imported`，可编辑总场景位于 `Tools/Blender/Output/RealEstateAssets.blend`。资产库结果未附带单独许可证文本；如用于公开发行或商业项目，应另行确认这些复用对象的授权范围。

## 字体

- 文件：`Assets/Resources/Fonts/NotoSansSC.otf`。
- 来源：Noto CJK / Noto Sans CJK Simplified Chinese，上游项目 `googlefonts/noto-cjk`。
- 用途：避免 uGUI 中文方框。
- 许可：SIL Open Font License 1.1；版权与许可文本见 `Docs/Licenses/NotoSansCJK-copyright.txt`。

## 开发工具

- Unity 与 uGUI：遵循用户安装版本对应的 Unity 许可。
- Blender / bpy：用于建模和渲染；不作为 Unity 运行时依赖。
- Three.js `0.180.0`：仅 AssetBridge 转换脚本使用，其许可随 npm 依赖提供；交付包不包含 `node_modules`，可用 `npm ci` 恢复。
- .NET 8：仅核心测试使用。

本文件记录的是已知来源，不把未提供许可证的复用资产擅自标记为 CC0。
