# 问题 002：WPF 项目缺少 System.IO 隐式 using

- **问题编号**：002
- **当时目标**：完成存储层（路径、哈希、PNG 文件写入、仓储）并通过构建。
- **完整 AI 指令及截图编号**：初始实现阶段“建立 SQLite 数据表……图片统一保存为 PNG 文件”；截图编号：无。
- **实际未达成表现**：首次构建出现 `CS0246 Stream`、`CS0103 Path/Directory/File`、`CS0246 IOException/InvalidDataException`。
- **与目标的差距**：代码无法编译。
- **报错、失败测试或其他证据**：上述编译错误（历史输出，未保留完整日志）。
- **已确认事实**：`net8.0-windows` + WPF 的隐式 using 不包含 `System.IO`。
- **原因推测**：WindowsDesktop 隐式 using 集合与普通控制台项目不同。
- **处理措施及理由**：在 `ContentHasher`、`AppPaths`、`ImageFileStore`、`RecordRepository` 和测试文件中显式 `using System.IO;`。
- **修改后的复测方法**：重新 `dotnet build LiteClip.slnx -c Debug`。
- **实际复测结果**：构建通过；最终 22 个测试全部通过。
- **最终状态**：已解决。
