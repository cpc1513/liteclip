# 问题 001：解决方案文件格式与命令不匹配

- **问题编号**：001
- **当时目标**：创建解决方案并加入 `src/LiteClip.App` 与 `tests/LiteClip.Tests`。
- **完整 AI 指令及截图编号**：初始实现阶段“创建 LiteClip WPF 项目和轻量分层目录”；截图编号：无。
- **实际未达成表现**：执行 `dotnet sln LiteClip.sln add ...` 失败，项目实际生成的是 `LiteClip.slnx`。
- **与目标的差距**：无法用旧式 `.sln` 命令添加项目。
- **报错、失败测试或其他证据**：历史命令输出未保留；当前仓库只存在 `LiteClip.slnx`。
- **已确认事实**：本机 .NET SDK 10 默认生成 `.slnx`。
- **原因推测**：SDK 新版本默认解决方案格式变化。
- **处理措施及理由**：改用 `dotnet sln LiteClip.slnx add ...`，不手工伪造 `.sln`。
- **修改后的复测方法**：`dotnet build LiteClip.slnx -c Debug`。
- **实际复测结果**：多次构建成功，最终收尾构建 0 警告 0 错误。
- **最终状态**：已解决。
