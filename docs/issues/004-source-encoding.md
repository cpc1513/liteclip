# 问题 004：源文件编码损坏与重复 BOM

- **问题编号**：004
- **当时目标**：正常构建 WPF 项目并保证中文文档/注释可读。
- **完整 AI 指令及截图编号**：无单独指令；发生在多个实现阶段与最终收尾。截图编号：无。
- **实际未达成表现**：
  1. 工具写入的部分 `.cs` / `.xaml` 为 GBK 字节，Grep 报 “stream did not contain valid UTF-8”，中文变乱码。
  2. 收尾清理构建时出现 `MainWindow.xaml(1,1): error MC3000: “Data at the root level is invalid. Line 1, position 1.” XML 无效`。
  3. 项目文件曾出现 `Invalid character in the given encoding. Line 13, position 14`。
  4. 安装脚本 `LiteClip.iss` 再次出现重复 BOM，ISCC 报 `Undeclared identifier: MyAppName`（第 7 行）。
- **与目标的差距**：无法编译或中文内容不可读。
- **报错、失败测试或其他证据**：上述 MSBuild 错误；`MainWindow.xaml` 文件头为 `EF BB BF EF BB BF`（重复 BOM）。
- **已确认事实**：项目文件必须为有效 UTF-8；XML/XAML 根节点前不能有多余 BOM。
- **原因推测**：编辑工具与编码转换脚本反复写入 BOM，导致重复。
- **处理措施及理由**：对所有 `*.cs`、`*.xaml`、`*.csproj` 做编码归一：GBK 转 UTF-8，并去除重复 BOM；`.iss` 去除重复 BOM 后只保留一个 UTF-8 BOM。
- **修改后的复测方法**：`dotnet clean` → `dotnet build` → `dotnet test`；ISCC 重新编译安装包。
- **实际复测结果**：构建 0 警告 0 错误；22/22 测试通过；安装包重新编译成功（约 23.5 秒）。
- **最终状态**：已解决（构建与安装包编译通过；文档编码需在后续编辑后复查）。
