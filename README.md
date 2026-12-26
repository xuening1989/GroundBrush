# GroundBrush

**把三维点云制成导航栅格图，在原云旁检查、修正，再导出。**

GroundBrush is an offline Windows tool for converting PCD point clouds to PGM/YAML occupancy maps, inspecting ground returns and exporting standalone RGB 3D viewers.

[下载 Windows x64 版](https://github.com/xuening1989/GroundBrush/releases/download/v3.5.0/GroundBrush-Windows-x64.zip) · [使用手册](README.zh_CN.md) · [版本记录](https://github.com/xuening1989/GroundBrush/releases) · [MIT 许可](LICENSE)

![GroundBrush 导出的融合真彩三维页面，画面为合成园区](docs/preview.png)

*图中使用合成点云演示离线 HTML 查看器。安装包不附带场地数据。*

## 快速开始

在 Windows x64 上将 ZIP 解压到可写目录，双击 `GroundBrush.exe`。需要 .NET Framework 4.8 系列，使用时不需要 Python、ROS 或网络连接。

1. 将原云 `park_align.pcd` 放入 `map`。如有同坐标系的降采样定位云，将 `park_align_loc.pcd` 放在同一目录。
2. 点击 **PCD 制图**，核对室内或室外模板、分辨率和切割高度。需要交互式页面时勾选 **同步生成三维展示 HTML**。
3. 点击 **一键生成并优化**。在左右联动视图中核对原云和栅格，使用 **残留检查** 查看疑点。手工修图后重新保存，取同一次导出的配套文件。

| 目录 | 用途 |
| --- | --- |
| `map/` | 输入点云及初版地图 |
| `output/` | 优化后的 PGM 和 YAML，匹配到定位云时同时复制同名 PCD |
| `roi/` | 自动识别和手动修改的范围蒙版 |
| `html/` | 每份原云对应一个可独立打开的三维页面 |

## 只想展示点云

点击 **生成三维展示**，选择带 `rgb` 或 `rgba` 字段的 `*_align.pcd`。用新版 Edge 或 Chrome 打开生成的 HTML，即可旋转、俯视、裁切高度、切换配色或导出截图。室内默认去顶，可切回 **全高度**。

将单个 HTML 放到允许 JavaScript 和 iframe 的网页空间后，用页面右上角的 **嵌入** 生成代码。页面内含可读取的完整点云和已匹配图层，分享前请确认数据范围。

## 使用边界

- 高处投影、地面孤点和窄路均需要结合实景复核。白色区域可能含有扫描盲区。
- **通行检查使用示例车身**，使用前请按实际设备设置尺寸和膨胀参数。静态检查不代表真实车辆一定能通行。
- 自定义参数只影响当前通行检查。室外道路边缘的自动连通性判断仍用示例车身。详见[通行检查](README.zh_CN.md#通行检查)。

## 从源码构建

在 Windows 上安装 PowerShell 7.3 或更高版本、Visual Studio 2022 Build Tools 的 .NET 桌面生成工具及 .NET Framework 4.8 开发工具。在仓库根目录运行以下命令。

```powershell
# 编译到当前目录
.\build.ps1

# 用合成数据验证，测试文件写入临时目录
.\build.ps1 -Test

# 测试通过后生成 dist\GroundBrush-Windows-x64.zip
.\build.ps1 -Test -Package
```

窗口测试需要 Windows 桌面会话。C# 源码在 `src/`，离线查看器在 `src/viewer/`。编译时会把查看器和默认切割模板嵌入 EXE。打包脚本只收集程序、两份预设、手册与许可证，并创建四个空数据目录。

[命令行批量制图与 HTML 导出](README.zh_CN.md#快捷键与批量操作) · [反馈问题](https://github.com/xuening1989/GroundBrush/issues)

## License

[MIT](LICENSE) © 2026 xuening1989
