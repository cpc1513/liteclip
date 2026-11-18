# 轻剪 LiteClip 测试计划与记录

> 本文记录真实执行过的测试。未执行的项标记“待实测”，未实现项标记“不可执行”。历史会话中运行过但未保留截图的手动项标记“已实测（证据待补）”。

## 1. 测试环境与命令

| 项目 | 内容 |
| --- | --- |
| 日期 | 2026-11-17 |
| 系统 | Windows 11 x64 |
| SDK | .NET SDK 10.0.300，目标框架 `net8.0-windows` |
| 测试框架 | xUnit 2.9.2 |
| 测试目录 | `tests/LiteClip.Tests` |
| 测试数据 | `Path.GetTempPath()` 随机目录，程序生成 PNG，不读用户图片 |

实际执行命令：

```powershell
dotnet clean LiteClip.slnx -c Debug
dotnet build LiteClip.slnx -c Debug
dotnet test LiteClip.slnx -c Debug --no-build
```

实际结果：

- 清理：成功。
- 构建：`0 个警告，0 个错误`。
- 测试：`失败: 0，通过: 22，已跳过: 0，总计: 22`。

收尾过程中曾出现一次真实构建失败：

```
MainWindow.xaml(1,1): error MC3000: "Data at the root level is invalid. Line 1, position 1." XML 无效。
```

原因：文件头存在重复 UTF-8 BOM。处理：去除重复 BOM 后重新构建，0 错误；随后测试 22/22 通过。详见 `docs/issues/004-source-encoding.md`。

## 2. 自动化测试明细

| 编号 | 测试方法 | 覆盖内容 | 对应验收 | 实际结果 |
| --- | --- | --- | --- | --- |
| AT-01 | `StorageTests.Initialize_CreatesDatabaseSchemaAndImagesDirectory` | 建库、建目录、`user_version=1`、重复初始化 | AC-38 | 通过 |
| AT-02 | `StorageTests.InsertText_OrdersByNewestAndSupportsKindFilterAndSearchOnly` | 文本插入、排序、类型筛选、搜索仅文本 | AC-01/04/16/17 | 通过 |
| AT-03 | `StorageTests.GetLastHash_IgnoresRecordsOfTheOtherKind` | 最近同类型记录哈希 | AC-03/11 基础 | 通过 |
| AT-04 | `StorageTests.SameText_ProducesSameHashForConsecutiveDeduplication` | 相同文本哈希稳定 | AC-03 数据基础 | 通过 |
| AT-05 | `StorageTests.Query_WithKeyword_ExcludesImageRecords` | 关键字不命中图片 | AC-17/20 | 通过 |
| AT-06 | `StorageTests.Delete_RemovesTextRecord` | 删除文本记录 | AC-28 | 通过 |
| AT-07 | `StorageTests.InsertImage_StoresRelativePathAndKeepsFile` | 图片路径、宽高、字节数、哈希回读 | AC-09/10 | 通过 |
| AT-08 | `StorageTests.SetPinned_MovesPinnedRecordToTop` | 置顶/取消置顶与排序 | AC-26/27 | 通过 |
| AT-09 | `StorageTests.Delete_RemovesRecordAndImageFile` | 删除图片记录并删除 PNG | AC-29 | 通过 |
| AT-10 | `StorageTests.Insert_TrimsUnpinnedRecordsAndDeletesOldestImageFile` | 容量清理、最旧图片文件删除 | AC-30/33 | 通过 |
| AT-11 | `StorageTests.TrimUnpinned_DoesNotDeletePinnedRecords` | 置顶文本不参与清理 | AC-32 | 通过 |
| AT-12 | `StorageTests.Delete_ReturnsFileCleanupFailureInsteadOfIgnoringIt` | 文件只读时返回清理失败 | AC-34 | 通过 |
| AT-13 | `StorageTests.AppPaths_RejectsImagePathsOutsideDataDirectory` | 路径越界拒绝 | 安全边界 | 通过 |
| AT-14 | `StorageTests.Insert_TrimsOldestUnpinnedAcrossTextAndImageKinds` | 文本+图片混合清理最旧 | AC-31 | 通过 |
| AT-15 | `StorageTests.Insert_ReportsTrimFileCleanupFailureAndDoesNotRetryIt` | 清理失败被报告且不重复重试 | AC-34 | 通过 |
| AT-16 | `StorageTests.Delete_KeepsSharedPngFileUntilLastReferencingRecordIsRemoved` | 共享 PNG 保留到最后一条引用 | AC-29 | 通过 |
| AT-17 | `ImageTests.SameImageBytes_ProduceSameHashAndReuseOnePngFile` | 相同图片哈希稳定、复用单一文件 | AC-11 | 通过 |
| AT-18 | `ImageTests.DifferentImages_ProduceDifferentHashesAndSeparateRecords` | 不同图片独立记录 | AC-08 | 通过 |
| AT-19 | `ImageTests.ImageRecord_RoundTripsKindPathDimensionsAndHash` | 图片元数据完整回读 | AC-09/10 | 通过 |
| AT-20 | `ImageTests.CapacityTrim_KeepsPinnedImageAndDeletesUnpinnedPng` | 清理保留置顶图片、删除未置顶 PNG | AC-32/33 | 通过 |
| AT-21 | `ImageTests.Delete_RemovesImageRecordAndItsPngFile` | 删除图片记录同步删文件 | AC-29 | 通过 |
| AT-22 | `ImageTests.MissingImageFile_DoesNotBreakDatabaseOrOtherRecords` | 图片缺失时数据库与其他记录可用 | AC-14 | 通过 |

自动化未覆盖：真实剪贴板监听、图片写回后粘贴、缩略图渲染、托盘、时间筛选界面、安装包、热键。

## 3. 手动测试记录

| 编号 | 对应功能 | 前置条件 | 操作步骤 | 预期结果 | 测试类型 | 实际结果 | 证据编号 | 是否通过 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| MT-01 / AC-01 | 普通文本入库 | 空历史 | 复制一段普通文本，观察列表 | 出现 1 条文本记录，显示预览与时间 | 手动 | 已实测（历史会话） | E-05 | 通过（证据待补） |
| MT-02 / AC-02 | 长文本预览 | 有长文本 | 复制超过 3 行文本，查看列表与悬停 | 预览最多 3 行，全文可见 | 手动 | 已实测（本次） | E-05-longtext | 通过 |
| MT-03 / AC-03 | 连续文本去重 | 空历史 | 连续复制两次相同文本 | 只保留 1 条 | 手动 | 已实测（历史会话） | E-06 | 通过（证据待补） |
| MT-04 / AC-04 | 非连续重复文本 | 空历史 | 复制 abc、def、abc | 3 条记录 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-05 / AC-05 | 空白敏感 | 空历史 | 复制 abc 与 “abc ” | 2 条记录 | 手动 | 待实测 | — | 待实测 |
| MT-06 / AC-06 | 文本重启持久化 | 有文本记录 | 关闭并重启程序 | 记录仍存在 | 手动 | 已实测（历史会话） | E-10 | 通过（证据待补） |
| MT-07 / AC-07 | 纯空白文本 | 空历史 | 复制空格/换行 | 不生成记录 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-08 / AC-08 | 截图入库与缩略图 | 空历史 | 截图复制 | 出现图片记录、缩略图、宽高、时间 | 手动 | 已实测（历史会话） | E-06 | 通过（证据待补） |
| MT-09 / AC-09 | 图片文件与尺寸 | 有图片记录 | 查看 images 目录与图片查看器 | PNG 存在且尺寸正确 | 手动 | 已实测（历史会话） | E-06 | 通过（证据待补） |
| MT-10 / AC-10 | 数据库不含图片二进制 | 有图片记录 | 检查数据库字段 | 只有路径/哈希/元数据 | 手动 | 待实测（需数据库工具截图） | — | 待实测 |
| MT-11 / AC-11 | 相同图片去重 | 空历史 | 连续复制同一图片 | 只新增 1 条、1 个 PNG | 手动 | 已实测（历史会话） | E-06 | 通过（证据待补） |
| MT-12 / AC-12 | 图文同时复制 | 空历史 | 复制同时含文本和图片的内容 | 只保存图片 | 手动 | 待实测 | — | 待实测 |
| MT-13 / AC-13 | 超过 20 MiB | 空历史 | 复制 3000×3000 噪声图 | 不新增，状态栏提示超限 | 手动 | 已实测（历史会话） | E-09 | 通过（证据待补） |
| MT-14 / AC-14 | 图片文件缺失 | 有图片记录 | 删除 PNG 后重启 | 显示“图片文件缺失”，不崩溃 | 手动 | 已实测（本次） | E-09-missing | 通过 |
| MT-15 / AC-15 | 图片重启持久化 | 有图片记录 | 重启程序 | 缩略图、宽高、时间恢复 | 手动 | 已实测（历史会话） | E-10 | 通过（证据待补） |
| MT-16 / AC-16 | 类型筛选 | 2 文本 + 1 图片 | 切换全部/文本/图片 | 条数分别为 3/2/1 | 手动 | 已实测（本次：图片筛选后仅剩图片记录） | E-08-filter-type | 通过 |
| MT-17 / AC-17 | 文本搜索 | 多条记录 | 输入关键字 | 只显示命中文本，图片不出现 | 手动 | 已实测（历史会话） | E-08 | 通过（证据待补） |
| MT-18 / AC-18 | 英文大小写 | 有 report 记录 | 搜索 Report | 命中 | 手动 | 已实测（历史会话） | E-08 | 通过（证据待补） |
| MT-19 / AC-19 | 特殊字符搜索 | 有含 % 文本 | 搜索 `%` | 字面匹配 | 手动 | 待实测 | — | 待实测 |
| MT-20 / AC-20 | 图片筛选 + 关键字 | 有图片 | 图片筛选下输入关键字 | 结果为空 | 手动 | 已实测（历史会话） | E-08 | 通过（证据待补） |
| MT-21 / AC-21 | 时间筛选 | 不同日期记录 | 切换今天/7 天/30 天 | 条数符合日期范围 | 手动 | 已实测（本次：今天筛选排除 10/40 天前记录） | E-08-filter-time | 通过 |
| MT-22 / AC-22 | 组合筛选 | 多类型多日期 | 类型+时间+关键字 | 三者同时生效 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-23 / AC-23 | 文本写回记事本 | 有文本记录 | 点击复制，记事本粘贴 | 完整原文；不新增记录 | 手动 | 已实测（本次，31 行 850 字符） | E-07-notepad | 通过 |
| MT-24 / AC-24 | 图片写回画图 | 有图片记录 | 点击复制，画图粘贴 | 原尺寸图片；不新增记录 | 手动 | 已实测（画图，历史会话） | E-07 | 通过（证据待补） |
| MT-25 / AC-24 | 图片写回 Word | 有图片记录 | 点击复制，Word 粘贴 | 可正常粘贴 | 手动 | 已实测（本次，Word 中显示完整 480×270 图片） | E-07-word | 通过 |
| MT-26 / AC-25 | 写回后真实复制相同内容 | 有文本记录 | 复制记录后，从其他程序复制相同文本 | 新记录正常保存 | 手动 | 待实测 | — | 待实测 |
| MT-27 / AC-26 | 置顶与重启 | 有记录 | 置顶后重启 | 置顶保持 | 手动 | 已实测（历史会话） | E-10 | 通过（证据待补） |
| MT-28 / AC-27 | 取消置顶 | 有置顶记录 | 点击取消置顶 | 回到时间位置 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-29 / AC-28 | 删除文本 | 有文本记录 | 点击删除 | 记录消失，重启后不存在 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-30 / AC-29 | 删除图片与共享文件 | 有图片记录 | 删除记录，检查 PNG | 文件同步处理；共享时保留 | 手动 | 已实测（历史会话） | E-09 | 通过（证据待补） |
| MT-31 / AC-30 | 容量 200 条 | 置顶 1 条图片 | 连续复制 260 条文本 | 保留 200 条未置顶 + 置顶记录 | 手动 | 已实测：TOTAL=201、UNPINNED=200、PINNED=1 | E-11-capacity、E-11-capacity.txt | 通过 |
| MT-32 / AC-31 | 混合容量 | 3 图片 + 205 文本 | 置顶 1 图后批量复制 | 共 201 条（200+1 置顶），图片被清理 | 手动 | 已实测（历史会话） | E-11 | 通过（证据待补） |
| MT-33 / AC-32 | 置顶豁免 | 置顶文本/图片 | 超过 200 条 | 置顶记录保留 | 手动 | 已实测（历史会话） | E-11 | 通过（证据待补） |
| MT-34 / AC-33 | 清理删除 PNG | 有将被清理的图片 | 触发清理 | PNG 被删除 | 手动 | 已实测（历史会话） | E-11 | 通过（证据待补） |
| MT-35 / AC-34 | 清理失败提示 | 只读 PNG | 触发清理 | 红色失败提示，文件保留，不重试 | 自动+手动 | 自动部分通过；界面提示待实测 | — | 部分通过 |
| MT-36 / AC-35 | 文件内容忽略 | 空历史 | 资源管理器复制文件 | 不新增记录 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-37 / AC-36 | 超长文本 | 空历史 | 复制超过 1,000,000 字符 | 跳过并提示 | 手动 | 待实测 | — | 待实测 |
| MT-38 / AC-37 | 图片解码失败 | — | 构造损坏图片 | 跳过提示，不崩溃 | 手动 | 待实测 | — | 待实测 |
| MT-39 / AC-38 | 删除数据库后启动 | 关闭程序 | 删除数据库并启动 | 自动重建，空列表 | 自动+手动 | 自动部分通过；手动待实测 | — | 部分通过 |
| MT-40 / AC-39 | 连续大图内存/卡顿 | 程序运行 | 连续复制 2560×1440 图片 10 次 | 无持续增长、界面可响应 | 手动 | 已实测（历史会话，内存约 119→156 MB 后稳定） | — | 通过（证据待补） |
| MT-41 / AC-40 | 关闭到托盘恢复 | 程序运行 | 关闭窗口，双击托盘 | 隐藏后恢复，进程不退出 | 手动 | 已实测（本次：关闭后窗口句柄为 0，双击托盘后恢复） | E-12-tray-restore | 通过 |
| MT-42 / AC-43 | 托盘关闭监听保持 | 程序运行 | 关闭窗口后复制文本，再恢复 | 新文本已入库 | 手动 | 待实测 | — | 待实测 |
| MT-43 / AC-44 | 托盘双击 | 已隐藏 | 双击托盘 | 窗口恢复 | 手动 | 已实测（本次） | E-12-tray-restore | 通过 |
| MT-44 / AC-45 | 托盘退出 | 程序运行 | 托盘菜单退出 | 进程结束、托盘图标消失 | 手动 | 已实测（历史会话） | — | 通过（证据待补） |
| MT-45 / AC-41/42 | 全局热键 | — | 按 Ctrl+Shift+V | 显示/隐藏；冲突提示 | 手动 | **不可执行（未实现）** | — | 未通过 |

## 4. 未执行与不可执行清单

| 项目 | 原因 | 后续动作 |
| --- | --- | --- |
| 特殊字符搜索、空白敏感 | 需要真实界面输入 | 手动补测 |
| 图片解码失败界面提示 | 仅验证过跳过结果，未保留状态栏截图 | 补截图 |
| 清理失败界面提示 | 自动化验证了结果对象，界面提示未截图 | 手动构造只读文件补测 |
| 第二次实例 | 未实现单实例限制 | 不列入通过项 |
| 全局热键 | 未实现 | 标记未通过，后续实现 |
| Windows 10 圆角/兼容 | 未在 Win10 实测 | 待补充环境测试 |

## 5. 证据编号说明

证据文件尚未实际归档，均需本人补截图；编号定义见 `docs/evidence/README.md`。
