# 问题 003：容量裁剪参数类型不匹配

- **问题编号**：003
- **当时目标**：实现“未置顶记录超过上限时删除最旧记录”的存储逻辑。
- **完整 AI 指令及截图编号**：初始实现阶段“实现……容量清理所需的基础存储方法”；截图编号：无。
- **实际未达成表现**：构建报 `CS1503`，`long` 无法转换为 `int`。
- **与目标的差距**：容量清理代码无法编译。
- **报错、失败测试或其他证据**：`CS1503 long → int`（历史输出）。
- **已确认事实**：超出条数 `excess` 为 `long`，而 `SelectOldestUnpinned` 参数为 `int`。
- **原因推测**：SQLite `COUNT(*)` 返回 `long`，方法签名未统一。
- **处理措施及理由**：把 `SelectOldestUnpinned` 的 `limit` 参数改为 `long`，避免不必要的强制转换。
- **修改后的复测方法**：构建 + 容量清理相关测试。
- **实际复测结果**：构建通过；`Insert_TrimsUnpinnedRecordsAndDeletesOldestImageFile`、`Insert_TrimsOldestUnpinnedAcrossTextAndImageKinds` 等通过。
- **最终状态**：已解决。
