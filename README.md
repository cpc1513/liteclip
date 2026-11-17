# 轻剪 LiteClip

轻剪 LiteClip 是一个完全本地运行的 Windows 文本与图片剪贴板历史工具。它监听系统剪贴板，把复制过的文本和图片保存到本机，并提供筛选、搜索、重新复制、置顶和删除等操作。

- 不上传剪贴板内容，不需要账号，不调用任何 AI 接口。
- 文本保存在 SQLite；图片统一转为静态 PNG 文件，数据库只保存相对路径与元数据。
- 数据目录位于 `%LOCALAPPDATA%\LiteClip`，与源码目录分离。

仓库地址：https://gitee.com/cpc1513/lite-clip.git

## 功能

| 功能 | 状态 |
| --- | --- |
| 监听文本与图片剪贴板变化 | 已实现 |
| 同一次变化同时含文本和图片时优先保存图片 | 已实现 |
| 连续相同文本去重、连续相同图片哈希去重 | 已实现 |
| 文本预览、图片等比例缩略图、宽高与时间 | 已实现 |
| 类型筛选：全部 / 文本 / 图片 | 已实现 |
| 时间筛选：全部时间 / 今天 / 最近 7 天 / 最近 30 天 | 已实现 |
| 文本关键字搜索（图片不参与内容搜索） | 已实现 |
| 文本/图片重新复制到剪贴板 | 已实现 |
| 置顶、取消置顶、删除 | 已实现 |
| 文本 + 图片合计最多 200 条未置顶记录，超出清理最旧记录 | 已实现 |
| 删除或清理图片记录时同步处理 PNG 文件 | 已实现 |
| 关闭窗口隐藏到系统托盘，托盘双击恢复、菜单退出 | 已实现 |
| 自绘标题栏、Windows 11 圆角、应用图标 | 已实现 |
| 自包含安装包 | 已实现 |
| 全局热键 Ctrl+Shift+V | **未实现**，当前版本没有注册热键 |

## 已知限制

- 不支持文件 / 文件夹剪贴板历史：复制文件时不会生成记录。
- 不保留 GIF 动画：统一保存为静态 PNG，仅保留首帧。
- 图片不支持内容搜索：关键字搜索只匹配文本内容。
- 单张图片按编码后的 PNG 字节数限制为 20 MiB；超过时跳过保存并提示。
- 单条文本上限为 1,000,000 字符；纯空白文本不保存。
- 只做“连续相同”去重，不回溯全历史去重。
- 卸载程序不会删除 `%LOCALAPPDATA%\LiteClip` 下的剪贴板历史。

## 运行环境

- Windows 10 / Windows 11 x64。
- 开发与构建：.NET SDK 8.0 或更高（本项目使用 SDK 10 构建 `net8.0-windows`），WPF。
- 运行安装版不需要额外安装 .NET：安装包内为自包含发布。
- 数据库：SQLite（`Microsoft.Data.Sqlite`）。

## 构建与运行

```powershell
dotnet clean LiteClip.slnx -c Debug
dotnet build LiteClip.slnx -c Debug
dotnet test LiteClip.slnx -c Debug --no-build
```

启动调试版本：

```powershell
.\src\LiteClip.App\bin\Debug\net8.0-windows\LiteClip.exe
```

## 打包与安装

发布自包含单文件：

```powershell
dotnet publish src\LiteClip.App\LiteClip.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

生成安装包（需要 Inno Setup 6）：

```powershell
& "$env:LOCALAPPDATA\Programs\InnoSetup6\ISCC.exe" installer\LiteClip.iss
```

产物：

- `publish\LiteClip.exe`：免安装单文件版。
- `dist\LiteClip-Setup-1.0.0.exe`：按用户安装的安装包，无需管理员权限。

安装到 `%LOCALAPPDATA%\Programs\LiteClip`，创建开始菜单快捷方式；桌面快捷方式可选。
安装向导界面为英文（Inno Setup 未内置中文语言包），应用名称与快捷方式为中文。

## 使用方法

1. 启动后正常复制文本或图片，内容会自动进入历史列表。
2. 工具栏“类型”和“时间”用于筛选；“搜索”只匹配文本内容。
3. 每条记录右侧提供“复制”“置顶/取消置顶”“删除”按钮。
4. 关闭窗口（或 Alt+F4）会隐藏到右下角托盘，程序继续监听；从托盘菜单选择“退出”才会真正结束进程。
5. 图片复制使用原始 PNG 文件解码，不使用缩略图。

## 数据存储

| 内容 | 位置 |
| --- | --- |
| 数据库 | `%LOCALAPPDATA%\LiteClip\cliphistory.db` |
| 图片 | `%LOCALAPPDATA%\LiteClip\images\yyyy\MM\<哈希前2位>\<SHA-256>.png` |

- 数据库只保存文本、相对路径、SHA-256、宽高、字节数和时间，不保存图片二进制。
- 相同内容的图片复用同一个 PNG 文件；删除记录时只有最后一个引用被删除后才删除文件。
- 手动备份时同时复制 `cliphistory.db` 与 `images` 目录。

## 常见问题

**关闭窗口后程序还在吗？**
在。关闭窗口只是隐藏到托盘，剪贴板监听继续运行。退出请右键托盘图标选择“退出”。

**托盘图标找不到？**
Windows 11 默认可能把新图标放进任务栏右下角的“显示隐藏的图标”里，可将其拖到任务栏常驻。

**Ctrl+Shift+V 没有反应？**
当前交付版本尚未实现全局热键，请从托盘或直接运行程序打开窗口。

**复制的图片没有出现？**
可能超过 20 MiB、无法读取或编码失败，状态栏会显示具体原因；文件复制不会生成记录。

**卸载会删除历史吗？**
不会。需要彻底清理时，卸载后再手动删除 `%LOCALAPPDATA%\LiteClip`。

## 目录结构

```text
LiteClip.slnx
src/LiteClip.App/
  App.xaml(.cs)            应用入口与组合根、托盘生命周期
  MainWindow.xaml(.cs)     主界面与自绘标题栏
  Assets/liteclip.ico      应用/托盘图标
  Themes/Styles.xaml       界面样式
  Models/                  记录模型
  Storage/                 SQLite 初始化、仓储、路径与结果对象
  Images/                  PNG 写入、编码、缩略图
  Services/                剪贴板监听/读写、去重抑制、托盘
  ViewModels/              列表与记录视图模型
tests/LiteClip.Tests/      存储与图片自动化测试（临时目录）
installer/LiteClip.iss     Inno Setup 安装脚本
docs/                      需求、设计、测试、验收、过程与报告草稿
```

## 文档

- [最终 Word 报告](2520-20253362-蔡沛辰-轻剪LiteClip.docx)
- [需求文档](docs/01-requirements.md)
- [方案设计](docs/02-design.md)
- [测试计划](docs/03-test-plan.md)
- [验收记录](docs/04-acceptance.md)
- [AI 开发过程](docs/05-ai-process.md)
- [报告草稿](docs/06-report-draft.md)
- [证据索引](docs/evidence/README.md)
- [问题记录](docs/issues/)
