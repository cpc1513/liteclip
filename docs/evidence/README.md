# 轻剪 LiteClip 证据索引

> 本目录用于存放报告与验收所需的真实证据。截图尚未归档的项标记“待补充”，不得用占位图冒充。
> 已存在的文本证据为本次实际命令输出。

## 1. 已归档的真实文本证据

| 编号 | 文件 | 内容 | 实际结果 |
| --- | --- | --- | --- |
| EV-T01 | [build-output.txt](build-output.txt) | `dotnet build LiteClip.slnx -c Debug` 输出 | 0 警告 0 错误 |
| EV-T02 | [automated-test-output.txt](automated-test-output.txt) | `dotnet test LiteClip.slnx -c Debug --no-build` 输出 | 22/22 通过 |
| EV-T03 | [environment.txt](environment.txt) | 系统、架构、.NET SDK 版本 | Windows 11 / AMD64 / SDK 10.0.300 |
| EV-T04 | [E-11-capacity.txt](E-11-capacity.txt) | 容量测试后数据库计数 | TOTAL=201、UNPINNED=200、PINNED=1、IMAGES=1 |

## 2. 建议截图清单

| 编号 | 所属阶段 | 对应指令 / 问题 | 应展示内容 | 报告插入位置 | 状态 |
| --- | --- | --- | --- | --- | --- |
| E-01 | 开发环境 | 项目启动 | TRAE 工作区、项目目录、解决方案 | 报告第三节 | 已归档：E-01-trae-workspace.png |
| E-02 | DeepSeek API | API 配置说明 | AI 模型使用记录（无独立 API Key） | 报告第三节 | 已归档：E-02-model-usage.png（TRAE 内置 DeepSeek-V4.1 积分用量，已裁去账号信息） |
| E-03 | 需求/设计 | “需求分析”“方案设计”阶段 | 需求文档与设计文档界面 | 报告第一、四节 | 已归档：E-01-trae-workspace.png（中间为 02-design.md 预览） |
| E-04 | 初始实现 | 初始实现阶段 | 首次启动、空列表、数据目录 | 报告第四节 | 待补充 |
| E-05 | 文本功能 | “普通文本”验收 | 文本记录、长文本预览 | 报告第六节 | 已归档：E-06-main.png、E-05-longtext.png |
| E-06 | 图片功能 | 截图/浏览器图片复制 | 图片卡片、缩略图、宽高、图片目录 | 报告第六节 | 已归档：E-06-main.png |
| E-07 | 重新复制 | 文本复制到记事本、图片复制到画图/Word | 粘贴结果与原图尺寸 | 报告第六节 | 已归档：E-07-notepad.png、E-07-paint.png、E-07-word.png |
| E-08 | 筛选与搜索 | 类型/时间筛选、关键字搜索 | 不同筛选结果与无结果状态 | 报告第六节 | 已归档：E-08-search.png、E-08-filter-type.png、E-08-filter-time.png |
| E-09 | 异常 | 超大图片、缺图、删除 | 状态栏提示、缺图占位、PNG 删除 | 报告第五节、第六节 | 已归档：E-09-oversized.png、E-09-missing.png、E-09-delete.png |
| E-10 | 持久化 | 关闭重启 | 文本、图片、置顶状态恢复 | 报告第六节 | 已归档：E-10-restart.png |
| E-11 | 容量清理 | 260 条文本 + 置顶图片 | 200 条上限、最旧记录与 PNG 被清理、置顶保留 | 报告第六节 | 已归档：E-11-capacity.png、E-11-capacity.txt（TOTAL=201、UNPINNED=200、PINNED=1） |
| E-12 | 托盘 | 托盘与关闭行为 | 右下角托盘图标、关闭后隐藏、双击恢复 | 报告第六节 | 已归档：E-12-tray.png、E-12-tray-restore.png |
| E-13 | 安装包 | “打包成可安装exe” | 安装向导、安装目录、开始菜单、卸载 | 报告第六节 | 已归档：E-13-installer.png、E-13-install-dir.png、E-13-uninstall.png |
| E-14 | 真实失败 | 收尾构建 | `MC3000` 错误与修复后 0 错误对比 | 报告第五节 / 问题 004 | 文本证据见 03/issue 004；截图待补 |
| E-15 | 版本管理 | Git/Gitee 交付 | 分支、提交编号、标签、Gitee 页面 | 报告第八节 | 已归档：E-15-gitee.png |

## 3. 截图与隐私要求

- 截图必须来自真实运行，不得使用设计稿或占位图替代。
- 涉及账号、密钥、个人路径、真实剪贴板内容时，必须遮挡或使用测试数据。
- 每张截图建议在文件名中带编号，例如 `E-05-text-list.png`，与本表编号对应。
- 未执行、未实现的功能（如全局热键）不得补造截图。

## 4. 当前缺失情况

| 项目 | 状态 |
| --- | --- |
| 运行界面截图 | 已归档主界面、长文本、搜索、类型/时间筛选、删除、缺图、超大图、重启、容量、托盘恢复、记事本、画图、Word、安装向导、安装目录、卸载 |
| TRAE 工作区 | 已归档 E-01-trae-workspace.png |
| 模型使用记录 | 已归档 E-02-model-usage.png（TRAE 内置 DeepSeek-V4.1 用量） |
| 粘贴到画图 | 已归档 E-07-paint.png |
| 粘贴到 Word | 已归档 E-07-word.png |
| DeepSeek API 调用 | 无独立 API Key，未直接调用接口；模型用量见 E-02 |
| TRAE 提示词原文导出 | 未导出 |
| Git / Gitee 记录 | 已归档 E-15-gitee.png（截图时最新提交 860311e；最终以 v1.0.3 标签为准） |
