# 轻剪 LiteClip 方案设计

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v0.1 |
| 编写日期 | 2026-11-17 |
| 输入依据 | [docs/01-requirements.md](01-requirements.md) v0.1 |
| 状态 | 待确认（确认后进入编码阶段） |
| 设计范围 | 首版 MVP 的技术方案，不含完整业务代码 |

---

## 0. 设计约束与总体原则

| 约束 | 本设计的落实方式 |
| --- | --- |
| .NET 8 + WPF + SQLite | 单一 WPF 应用项目（`net8.0-windows`）+ SQLite（`Microsoft.Data.Sqlite`） |
| 文本入库、图片落盘 | 图片只存 PNG 文件与相对路径、哈希、宽高、字节数，数据库中无图片二进制 |
| 禁止 Base64 | 读、写、绑定、自测均不出现 Base64 转换；界面通过文件路径生成缩略图 |
| 数据不放在源码目录 | 运行时根目录固定为 `%LOCALAPPDATA%\LiteClip`，代码中不提供回退到程序目录的逻辑 |
| 轻量分层 | 不引入 MVVM 框架、DI 容器、ORM、消息总线；仅保留 App 项目内的简单分层 |
| 不削弱文本功能 | 文本与图片共用一个 ingest 流水线与同一张表，文本功能不依赖图片逻辑 |
| 本地、离线 | 无网络请求、无账号、无 AI 调用、无密钥配置 |

**一个有意为之的取舍**：首版只有约 200 条记录，筛选与搜索在内存中完成，不做 SQL 全文检索或分页，避免为小数据量引入复杂度。

---

## 1. 统一记录模型

### 1.1 模型形态

一个 `ClipboardRecord` 表示一条历史记录，文本与图片共用该模型，用 `Kind` 区分：

```csharp
enum RecordKind { Text, Image }

sealed class ClipboardRecord
{
    long Id;                 // 数据库主键
    RecordKind Kind;
    string? TextContent;     // 仅文本
    string ContentHash;      // 文本 UTF-8 原文 或 PNG 字节 的 SHA-256
    string? ImageRelativePath;
    int? ImageWidth;
    int? ImageHeight;
    long? ImageSizeBytes;
    long CreatedAtUtcTicks;
    bool Pinned;
    long? PinnedAtUtcTicks;
}
```

该模型只做数据承载，不含 UI 状态。界面层另外用 `RecordItemViewModel` 包装它，附加缩略图、预览文本、文件缺失标记等展示状态。

### 1.2 共用字段与差异字段

| 字段 | 文本记录 | 图片记录 | 说明 |
| --- | --- | --- | --- |
| `Id` | 使用 | 使用 | 自增，同时作为同时间戳的排序兜底 |
| `Kind` | `text` | `image` | 唯一类型判别字段 |
| `TextContent` | 完整原文 | `NULL` | 预览文本不入库，由界面生成 |
| `ContentHash` | 原文 UTF-8 的 SHA-256 | PNG 字节的 SHA-256 | 共用字段，语义按 `Kind` 解释 |
| `ImageRelativePath` | `NULL` | 相对数据根目录的路径 | 正斜杠 |
| `ImageWidth` / `ImageHeight` | `NULL` | 原始像素宽高 | 界面展示，写回不依赖它 |
| `ImageSizeBytes` | `NULL` | PNG 文件字节数 | 用于 20 MB 判断与展示 |
| `CreatedAtUtcTicks` | 使用 | 使用 | UTC ticks，界面转本地时间 |
| `Pinned` / `PinnedAtUtcTicks` | 使用 | 使用 | 置顶状态 |

### 1.3 模型归属

- 图片文件的实际读写、缩略图生成不在模型内，由 `ImageFileStore` 与 `ThumbnailService` 负责。
- 图片解码后的 `BitmapSource` 只存在于 ingest 的瞬时流程与缩略图加载流程中，不进入模型、不进入数据库。

---

## 2. SQLite 表结构

### 2.1 建表语句（首版 schema v1）

```sql
CREATE TABLE IF NOT EXISTS ClipboardRecords (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    Kind              TEXT    NOT NULL CHECK (Kind IN ('text', 'image')),
    TextContent       TEXT    NULL,
    ContentHash       TEXT    NOT NULL CHECK (length(ContentHash) = 64),
    ImageRelativePath TEXT    NULL,
    ImageWidth        INTEGER NULL CHECK (ImageWidth  IS NULL OR ImageWidth  > 0),
    ImageHeight       INTEGER NULL CHECK (ImageHeight IS NULL OR ImageHeight > 0),
    ImageSizeBytes    INTEGER NULL CHECK (ImageSizeBytes IS NULL OR ImageSizeBytes > 0),
    CreatedAtUtc      INTEGER NOT NULL,
    Pinned            INTEGER NOT NULL DEFAULT 0 CHECK (Pinned IN (0, 1)),
    PinnedAtUtc       INTEGER NULL,
    CHECK (
        (Kind = 'text'
            AND TextContent IS NOT NULL
            AND ImageRelativePath IS NULL
            AND ImageWidth IS NULL AND ImageHeight IS NULL AND ImageSizeBytes IS NULL)
        OR
        (Kind = 'image'
            AND TextContent IS NULL
            AND ImageRelativePath IS NOT NULL
            AND ImageWidth IS NOT NULL AND ImageHeight IS NOT NULL AND ImageSizeBytes IS NOT NULL)
    ),
    CHECK (
        (Pinned = 0 AND PinnedAtUtc IS NULL) OR
        (Pinned = 1 AND PinnedAtUtc IS NOT NULL)
    )
);

CREATE INDEX IF NOT EXISTS IX_Records_Pinned_Created
    ON ClipboardRecords (Pinned DESC, CreatedAtUtc DESC, Id DESC);

CREATE INDEX IF NOT EXISTS IX_Records_Kind_Created
    ON ClipboardRecords (Kind, CreatedAtUtc DESC);

CREATE INDEX IF NOT EXISTS IX_Records_ContentHash
    ON ClipboardRecords (ContentHash);
```

### 2.2 表结构版本与连接参数

| 项目 | 约定 |
| --- | --- |
| 结构版本 | `PRAGMA user_version`，首版为 `1`；为 0 时建表并置 1 |
| 文件位置 | `%LOCALAPPDATA%\LiteClip\cliphistory.db` |
| 日志模式 | `PRAGMA journal_mode = WAL` |
| 同步级别 | `PRAGMA synchronous = NORMAL` |
| 忙等待 | `PRAGMA busy_timeout = 3000` |
| 访问方式 | 每次操作打开连接（依赖 `Microsoft.Data.Sqlite` 连接池），手写 SQL，不使用 ORM |
| 事务 | 写操作使用 `BEGIN IMMEDIATE`，插入与容量清理在同一事务内提交 |

### 2.3 读取与排序 SQL

```sql
-- 启动时一次性加载（首版最多约 200 条 + 置顶）
SELECT Id, Kind, TextContent, ContentHash, ImageRelativePath,
       ImageWidth, ImageHeight, ImageSizeBytes,
       CreatedAtUtc, Pinned, PinnedAtUtc
FROM ClipboardRecords
ORDER BY Pinned DESC, CreatedAtUtc DESC, Id DESC;
```

筛选与搜索不进入 SQL：所有记录加载到内存后，由视图模型用 `Kind` 与 `TextContent.Contains(keyword, StringComparison.OrdinalIgnoreCase)` 过滤，保证顺序稳定、特殊字符无需转义。200 条规模下开销可忽略。

### 2.4 数据访问职责

`RecordRepository` 仅提供首版需要的方法：

- `GetAll()`
- `Insert(ClipboardRecord record, int maxUnpinned) → InsertResult`（插入 + 必要时清理，返回被清理的图片相对路径与新增 Id）
- `SetPinned(long id, bool pinned)`
- `Delete(long id) → 被删除记录的图片相对路径（可能为 null）`
- `GetLastHash(RecordKind kind)`

不建立仓储接口与多实现，直接使用具体类。

---

## 3. 图片 PNG 文件方案

### 3.1 目录与命名

| 项目 | 约定 |
| --- | --- |
| 根目录 | `%LOCALAPPDATA%\LiteClip` |
| 图片根目录 | `<根目录>\images` |
| 相对路径格式 | `images/yyyy/MM/<哈希前2位>/<完整64位小写哈希>.png` |
| 示例 | `images/2026/11/3a/3a7f...c9.png` |
| 年月来源 | 写入时的本地时间（与用户浏览文件的直觉一致） |
| 文件名 | 完整 SHA-256，天然唯一，便于人工排查重复文件 |

### 3.2 写入、复用与删除

- 写入采用“先编码到内存 → 计算哈希 → 确定路径 → 写临时文件 → 原子改名”的顺序：
  1. 目标文件已存在（同哈希的孤儿文件或历史文件）时直接复用，不重复写。
  2. 目标目录按需创建。
  3. 先写 `<hash>.png.tmp`，再用 `File.Move(tmp, final, overwrite: false)`；失败时清理临时文件。
- 数据库只保存相对路径，运行时由 `ImageFileStore.ResolveAbsolute(relative)` 拼接。
- 拼接后必须校验完整路径仍位于图片根目录之内（防止数据库中的异常路径跳出数据目录），不通过则视为文件缺失。
- 删除：`File.Delete`，`FileNotFoundException` / `DirectoryNotFoundException` 视为成功；其他异常记录日志后忽略（结果只可能是孤儿文件）。
- 不主动扫描图片目录清理孤儿文件（与需求 4.7 一致）。

### 3.3 PNG 生成

- 剪贴板得到的 `BitmapSource` 先规范化为 `Bgra32`（若原始像素格式不被 PNG 编码器接受），再交给 `PngBitmapEncoder`。
- 仅取静态帧；GIF 等动图进入剪贴板时 Windows 通常已提供静态位图，因此首版保存的是首帧静态图。
- 编码后的字节数组同时用于：大小校验（≤ 20 MB）、SHA-256 计算、落盘。

---

## 4. 剪贴板监听与类型判断顺序

### 4.1 监听方式

- 使用 Win32 `AddClipboardFormatListener` + `WM_CLIPBOARDUPDATE (0x031D)`，事件驱动，不轮询。
- `ClipboardMonitor` 创建一个消息专用窗口（`HWND_MESSAGE`）接收通知，投递到 WPF UI 线程处理；不占用主窗口的 WndProc。
- 程序启动时注册监听，退出时 `RemoveClipboardFormatListener`。
- 收到通知后不立即读取，而是做一次约 120 ms 的合并延迟（同一内容的多条通知只处理一次），随后再读取剪贴板。

### 4.2 读取顺序

`ClipboardService.TryRead()` 严格按需求 4.1 的顺序：

1. `DataFormats.Bitmap` / 位图数据存在 → `Clipboard.GetImage()` → **图片**。
2. `DataFormats.UnicodeText` → `Clipboard.GetText(UnicodeText)` → **文本**。
3. `DataFormats.Text`（ANSI 回退）→ `Clipboard.GetText(Text)` → **文本**。
4. 以上都没有：文件列表（`FileDrop`）、音频、私有格式等 → 返回“无支持内容”，忽略，不建记录、不提示。

补充约定：

- 剪贴板 API 要求 STA，读取在 UI 线程执行；读取失败按 `RetryHelper` 最多 5 次、每次间隔 50 ms，仍失败则放弃本次变化并写日志。
- 拿到 `BitmapSource` 后立即 `Freeze()`，再把编码、哈希、写盘、写库放到后台线程，避免阻塞 UI。
- 文本直接是 `string`，后续处理也在后台线程完成。

### 4.3 防重复处理

- 记录 `GetClipboardSequenceNumber()`：同一序列号的通知只处理一次，避免部分程序对一次复制触发多条 `WM_CLIPBOARDUPDATE`。
- 序列号变化才视为新的剪贴板内容。

---

## 5. 文本与图片同时存在时的优先级实现位置

**唯一决策点**：`ClipboardIngestService.ProcessAsync()` 的入口分支，任何其他位置（读取器、仓储、界面）都不再判断“优先图片”。

```
ProcessAsync(payload):
    if payload.Image != null:        // 同时含文本与图片时，只走这里
        await SaveImageAsync(payload.Image)
        return
    if payload.Text != null:
        await SaveTextAsync(payload.Text)
        return
    // 无支持内容：直接返回
```

- `ClipboardService` 只负责“尽力读出文本和图片”，不排序、不决定保存谁。
- 优先级只写在 `ClipboardIngestService`，保证新增入口（未来若有）不会出现两套规则。
- 图片分支不读取、也不保存同一剪贴板中的文本，因此不会产生成对的文本记录。

---

## 6. 去重方案

### 6.1 文本去重

1. 计算原文 UTF-8 字节的 SHA-256，得到 `ContentHash`。
2. 查询最近一条文本记录：
   ```sql
   SELECT ContentHash FROM ClipboardRecords
   WHERE Kind = 'text'
   ORDER BY CreatedAtUtc DESC, Id DESC
   LIMIT 1;
   ```
3. 哈希相同 → 不插入、不更新任何字段、不提示。
4. 哈希不同 → 正常插入。
5. 使用哈希比较而非直接比较长字符串，避免大文本比较开销；哈希在文本保存前已计算，可同时用于自身写回抑制。

中间插入的图片记录不影响比较对象（查询条件限定 `Kind = 'text'`），与需求 A1 的默认处理一致。

### 6.2 图片哈希去重

1. 对 PNG 字节计算 SHA-256。
2. 查询最近一条图片记录（同样限定 `Kind = 'image'` 并按时间倒序取 1 条）。
3. 哈希相同 → 不写文件、不建记录。
4. 哈希不同 → 落盘 + 插入。
5. 首版仅与最近一条图片比较，不做全历史去重（需求 A2）。
6. 理论边界：同一画面若被不同程序以不同像素格式提供，编码后的 PNG 可能不同，从而产生两条记录；这属于“内容相同但字节不同”，首版接受该行为并在风险中记录。

### 6.3 去重与清理的顺序

插入与容量清理在同一事务中完成；去重判断在写文件之前完成，保证被去重的图片不会产生新文件。

---

## 7. 自身写回抑制方案

目标：从历史列表复制文本或图片时，不产生新记录、不扰动排序；同时不影响用户随后从其他程序复制相同内容。

### 7.1 机制

`ClipboardWriteGuard` 保存一个一次性抑制令牌：

```csharp
sealed class SelfWriteToken
{
    RecordKind Kind;
    string ContentHash;
    long ExpiresAtUtcTicks;   // 写入时刻 + 1 秒
    bool Consumed;
}
```

**写回流程**

1. 计算本次要写入内容的指纹：
   - 文本：完整原文的 SHA-256。
   - 图片：把原图文件解码为 `BitmapSource`、规范化为 `Bgra32` 并冻结，再用与 ingest 完全相同的 PNG 编码路径重新编码，对编码字节计算 SHA-256。这样指纹与“写回后回读再编码”的结果一致，避免直接使用文件字节哈希导致必然不匹配。
2. `ClipboardWriteGuard.Arm(kind, hash)`。
3. 通过 `ClipboardService.SetText/SetImage` 写回；成功后再记录 `GetClipboardSequenceNumber()` 作为“自身序列号”。
4. 写回失败则 `Disarm()` 并提示，不影响记录。

**接收流程**

1. 若通知的序列号等于自身序列号 → 直接忽略（覆盖“一次写入触发多条通知”的情况）。
2. 若令牌未过期、未被消费，且 `Kind` 与指纹均匹配 → 消费令牌并忽略本次变化。
3. 若令牌未过期、未被消费，但指纹不匹配 → 说明是用户的新复制，正常处理，并清除令牌。
4. 令牌过期自动失效。

### 7.2 为什么需要“序列号 + 令牌 + 去重”三层

| 层 | 解决的问题 |
| --- | --- |
| 序列号 | 同一剪贴板变化的重复通知 |
| 一次性令牌 | 自身写回被当成新复制；一次性消费避免吞掉用户紧接着的真实复制（AC-21） |
| 去重 | 前两层失效时，文本仍不会重复入库；图片在哈希一致时同样不会重复 |

图片侧补充：即使剪贴板回读改变了像素格式、导致重新编码的字节与预期指纹仍不一致，序列号层也能保证该次自身写入不被保存；指纹匹配用于覆盖“写回后序列号已变化”的边界情况，两层不互相依赖。

**已知取舍**：令牌窗口 1 秒内、用户从其他程序复制与自身写回完全相同的内容，可能被当作自身写入而跳过。这是需求 4.8 已承认的行为窗口，重叠概率低。

---

## 8. WPF 缩略图加载、释放与卡顿控制

### 8.1 原则

- 列表只绑定缩略图，不绑定原图；原图仅在写回时读取。
- 缩略图不缓存到磁盘、不入库，按需从 PNG 解码，最长边 240 px，不放大。
- 解码结果 `Freeze()` 后跨线程使用，文件流用 `BitmapCacheOption.OnLoad` 关闭，避免锁文件。

### 8.2 加载流程

> 交付实现使用 `ThumbnailMessage` / `HasThumbnail` / `ShowThumbnailMessage` 表示“加载中 / 文件缺失 / 加载失败”，下表为早期设计描述，实际字段以代码为准。

```
RecordItemViewModel.EnsureThumbnailAsync():
    if (Thumbnail != null || IsLoading) return
    IsLoading = true
    Task.Run:
        校验路径在数据根目录内
        File.Exists? 否 → 标记 IsFileMissing，返回占位图
        打开 FileStream (FileShare.ReadWrite)
        BitmapImage:
            CacheOption = OnLoad
            StreamSource = stream
            按宽高决定 DecodePixelWidth 或 DecodePixelHeight = 240
            EndInit(); Freeze()
    回到 UI 线程:
        设置 Thumbnail / IsFileMissing，IsLoading = false
```

- 触发时机：列表项容器被虚拟化实例化时（DataTemplate 的 `Loaded` 事件调用一次 `EnsureThumbnailAsync`），不为全部 200 条预加载。
- 并发限制：`SemaphoreSlim(3)` 控制同时解码数量，避免一次性大量 I/O 与解码抢占 UI。
- 已加载的缩略图保存在对应 `RecordItemViewModel` 上；记录被删除时置空并随视图模型一起释放。
- 不使用全局图片缓存，避免额外生命周期管理。

### 8.3 防止界面卡顿

| 措施 | 说明 |
| --- | --- |
| 列表虚拟化 | `ListBox` 默认 `VirtualizingStackPanel`，`VirtualizationMode=Recycling`，`ScrollViewer.CanContentScroll=True` |
| 固定条目布局 | 文本预览固定 3 行高度，图片缩略图固定展示框，减少滚动时的布局重算 |
| 解码尺寸受限 | 只解码到 240 px，单张内存约 240×240×4 ≈ 225 KB |
| 后台 I/O | 数据库读写、PNG 编码、哈希、文件写入全部在 `Task.Run` 中执行 |
| 批量更新 | 一次剪贴板变化只触发一次列表增量更新（新增 1 条、移除被清理项） |
| 增量维护 | 新增插入到已排序位置，置顶/取消置顶移动条目位置，避免整表重载导致缩略图闪烁 |
| 失败占位 | 文件缺失或解码失败使用静态占位图，不阻塞后续条目 |

---

## 9. 删除、容量清理与文件清理的执行顺序

### 9.1 新增记录（含容量清理）

```
1. 文本：哈希去重 → BEGIN IMMEDIATE → INSERT → 统计未置顶数 → 超出则 SELECT 最旧 N 条并 DELETE → COMMIT
2. 图片：编码 → 大小校验 → 哈希去重 → 写 PNG → 上述同一事务写入 → COMMIT
3. 事务提交后： 删除被清理的图片文件
   - 删除前查询数据库是否仍有其他记录引用同一相对路径；有则保留文件
   - 删除失败返回 FileCleanupResult，界面状态栏红色提示，不显示完整成功
4. 事务失败： 回滚；若本次新建了 PNG 文件则删除它（复用的已有文件不删）
5. 成功后： 通知界面新增记录与已移除 Id
```

- 清理候选集仅 `Pinned = 0`，按 `CreatedAtUtc ASC, Id ASC` 取超出条数，不区分文本/图片。
- 先查出候选（含图片相对路径），再按 Id 删除，避免删除后拿不到文件路径。
- 插入与删除同事务，保证 200 条上限不会因异常出现部分写入。
- 记录删除后，失败的文件成为孤儿文件；数据库已无引用，后续插入不会再次选中并尝试删除它。

### 9.2 手动删除

```
1. 点击“删除”（当前版本无确认对话框）
2. BEGIN IMMEDIATE → 读取记录 → DELETE → COMMIT
3. 若是图片：查询是否仍有其他记录引用该 PNG
   - 有引用：保留文件
   - 无引用：删除文件；不存在视为成功
   - 删除失败：返回 FileCleanupFailure，界面红色提示
4. 界面移除条目并显示“记录已删除。”
```

- 数据库删除失败：回滚、提示错误、界面保留记录。
- 文件删除失败：记录已删，文件残留，界面明确提示，不伪装成功。

### 9.3 失败处理矩阵

| 失败点 | 处理 | 用户可见结果 |
| --- | --- | --- |
| 写 PNG 失败（磁盘满/无权限） | 清理临时文件，不写库 | 状态栏红色提示，历史记录不变 |
| 写库失败（插入） | 回滚；删除本次新建 PNG | 状态栏红色提示，无残留记录 |
| 清理时数据库失败 | 整个事务回滚（包括新增记录） | 状态栏红色提示，无部分写入 |
| 清理后文件删除失败 | 记录已删，文件保留 | 红色提示（含路径与失败原因） |
| 手动删除文件失败 | 记录已删，文件保留 | 红色提示 |
| 勾选共享 PNG | 仍有其他记录引用 | 保留文件，不提示失败 |
| 文件已不存在 | 视为删除成功 | 无异常 |

---

## 10. 图片异常情况处理

| 情况 | 检测位置 | 处理 | 用户提示 |
| --- | --- | --- | --- |
| 无法解码（损坏位图、不支持格式） | `Clipboard.GetImage()` / 编码阶段捕获异常 | 放弃本次保存，不写文件、不写库 | 状态栏“图片读取失败，已跳过” |
| 宽或高为 0 / 无有效像素 | 编码前检查 | 放弃 | 状态栏 |
| PNG 超过 20 MB（20 × 1024 × 1024 字节） | 编码完成后、写文件前 | 放弃，不落盘、不入库 | 状态栏“图片超过 20 MB，已跳过” |
| 写文件失败 | `ImageFileStore.Save` | 清理临时文件，不写库 | 状态栏“图片保存失败” |
| 缩略图加载时文件缺失 | `ThumbnailService` | 显示占位图，`ThumbnailMessage = 图片文件缺失` | 列表中可见占位，不弹窗 |
| 写回时文件缺失 | 复制命令 | 中止写回，记录保留 | 状态栏“图片文件缺失，无法复制” |
| 缩略图解码失败 | `ThumbnailService` | 占位图，标记异常，不重试 | 无弹窗 |
| 数据目录不可写 | 启动或首次写图 | 启动检查目录可写，失败提示并允许浏览已有数据/退出 | 错误对话框 |

补充：不捕获 `StackOverflowException` 等不可恢复异常；对超大图片可能出现的 `OutOfMemoryException` 在编码处捕获并提示，作为最后一道保护，不把它当作正常流程。

---

## 11. 全局热键注册与释放（设计说明；当前交付未实现）

> 交付版本中不存在热键代码，没有 `RegisterHotKey` / `WM_HOTKEY` 处理。
> 本节仅保留原设计，供后续实现参考；验收时不得按本节判定通过。

### 11.1 注册

- 在主窗口 `SourceInitialized` 后取得窗口句柄（`WindowInteropHelper`）。
- 调用 `RegisterHotKey(hwnd, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT, VK_V)`，其中 `HOTKEY_ID` 使用应用内固定常量（例如 `0x4C43`），`VK_V = 0x56`。
- 返回值用 `Marshal.GetLastWin32Error()` 记录，失败时：
  - 不重试、不崩溃；
  - 状态栏显示“全局热键注册失败（Ctrl+Shift+V 已被其他程序占用），隐藏窗口后需重新启动程序恢复”；
  - 其余功能保持可用；仍允许隐藏窗口，但提示文案必须说明隐藏后的恢复方式。
- 使用 `HwndSource.AddHook` 处理 `WM_HOTKEY (0x0312)`，仅响应当前 `HOTKEY_ID`；在 UI 线程切换窗口显示/隐藏：
  - 可见 → `Hide()`；
  - 隐藏/最小化 → `Show()`、`WindowState = Normal`、`Activate()`。

### 11.2 释放

- 主窗口 `Closed` 时调用 `UnregisterHotKey(hwnd, HOTKEY_ID)`，并移除 `HwndSource` 钩子。
- 注册失败时同样保证释放逻辑安全（只释放成功注册的情况或幂等调用）。
- 热键生命周期与主窗口绑定，不做热键配置、不做运行时修改。

### 11.3 与关闭行为的关系（当前实际）

- 当前版本已实现托盘：关闭按钮 / Alt+F4 隐藏到托盘；托盘双击恢复，菜单“退出”结束进程。
- 热键未实现，窗口显示/隐藏不依赖热键。
- 若后续实现热键，注册失败时应保持托盘可用，并在状态栏提示失败原因。

---

## 12. 自动化测试与 Windows 手动测试的边界

### 12.1 已自动化（xUnit，引用 App 项目，使用临时数据目录）

实际测试项目：`tests/LiteClip.Tests`，共 22 个测试，2026-11-17 实际执行 `22/22` 通过。

| 测试类 | 覆盖内容 | 对应验收 |
| --- | --- | --- |
| `StorageTests` | 建库与 `user_version`、重复初始化 | AC-38 |
| `StorageTests` | 文本插入、排序、类型筛选、关键字仅命中文本 | AC-01/04/16/17/18/19 |
| `StorageTests` | 最近一条同类型记录哈希查询 | AC-03/11 的数据基础 |
| `StorageTests` | 相同文本哈希稳定（连续去重依据） | AC-03 |
| `StorageTests` | 关键字搜索排除图片记录 | AC-17/20 |
| `StorageTests` | 删除文本记录 | AC-28 |
| `StorageTests` | 图片相对路径、宽高、字节数、哈希读写 | AC-09/10 |
| `StorageTests` | 置顶/取消置顶与排序 | AC-26/27 |
| `StorageTests` | 删除图片记录并删除 PNG | AC-29 |
| `StorageTests` | 容量清理删除最旧图片及文件 | AC-30/33 |
| `StorageTests` | 置顶文本不参与清理 | AC-32 |
| `StorageTests` | 文件只读时返回清理失败信息 | AC-34 |
| `StorageTests` | 图片路径越界拒绝 | 安全边界 |
| `StorageTests` | 文本+图片混合清理最旧记录 | AC-31 |
| `StorageTests` | 清理失败被报告且不反复重试 | AC-34 |
| `StorageTests` | 共享 PNG 保留到最后一条引用 | AC-29 |
| `ImageTests` | 相同图片字节 → 相同哈希、复用单一文件 | AC-11 |
| `ImageTests` | 不同图片 → 不同哈希与独立记录 | AC-08 |
| `ImageTests` | 图片记录元数据完整回读 | AC-09/10 |
| `ImageTests` | 容量清理保留置顶图片、删除未置顶 PNG | AC-32/33 |
| `ImageTests` | 删除图片记录同步删文件 | AC-29 |
| `ImageTests` | 图片文件缺失时数据库与其他记录仍可用 | AC-14 |

测试图片由程序在 STA 线程生成，使用 `Path.GetTempPath()` 下的随机目录；不读取用户真实图片或剪贴板历史。剪贴板监听、WPF 渲染、托盘与安装行为不伪装为单元测试。

### 12.2 必须手动验证（Windows 桌面上执行）

| 场景 | 原因 | 验收引用 |
| --- | --- | --- |
| 真实复制文本、截图复制 | 依赖系统剪贴板与截图工具 | AC-01/03/08/11/12 |
| 复制文件/文件夹 | 依赖资源管理器 FileDrop | AC-35 |
| 图片写回后粘贴到画图 / Word | 验证剪贴板位图与原始尺寸 | AC-24 |
| 缩略图显示、滚动、DPI 缩放 | WPF 渲染与显示器环境 | AC-08/15 |
| 时间筛选、类型筛选、搜索组合 | 需要真实界面交互 | AC-16～AC-22 |
| 托盘关闭、双击恢复、菜单退出 | 真实窗口与托盘 | AC-40/43/44/45 |
| 超过 20 MiB 的真实图片 | 需要准备大图 | AC-13 |
| 手工删除 PNG 后重启 | 文件系统一致性 | AC-14 |
| 200 条容量与文件联动 | 需要批量写入真实数据 | AC-30～AC-33 |
| 连续复制大图的内存与卡顿 | 运行时资源观察 | AC-39 |
| 全局热键 | 当前未实现，无法验证 | AC-41/42 |

### 12.3 不可声称的结论

- 未在真实 Windows 桌面执行的手动用例，不写“通过”。
- 自动化测试通过只代表被测存储/图片逻辑正确，不代表剪贴板集成、托盘、安装与界面已通过。
- 全局热键未实现，不能以设计章节代替验收。

---

## 13. 项目结构、数据流、风险与阶段计划

### 13.1 目录结构

```
LiteClip.slnx
src/
  LiteClip.App/
    LiteClip.App.csproj          net8.0-windows, UseWPF, UseWindowsForms 框架引用
    App.xaml / App.xaml.cs       组合根、启动初始化、托盘生命周期、退出释放
    MainWindow.xaml / .cs        列表、筛选、搜索、自绘标题栏、DWM 圆角
    Assets/
      liteclip.ico               应用 / 窗口 / 托盘 / 安装包图标
    Themes/
      Styles.xaml                全局配色、卡片、按钮、搜索框、下拉框
    Models/
      RecordKind.cs
      ClipboardRecord.cs
    Storage/
      AppPaths.cs                数据根目录、数据库与图片路径、越界校验
      DatabaseInitializer.cs     建目录、建表、索引、user_version
      RecordRepository.cs        全部 SQL、事务、容量清理、共享 PNG 引用判断
      StorageResults.cs          插入/删除/裁剪结果与文件清理失败信息
    Images/
      ImageFileStore.cs          PNG 落盘、哈希路径、复用、删除
      ImageConverter.cs          位图 → Bgra32 PNG 字节
      ThumbnailService.cs        240 px 等比缩略图 / 全分辨率解码
    Services/
      ClipboardMonitor.cs        WM_CLIPBOARDUPDATE 消息窗口
      ClipboardService.cs        读取优先级、重试、文件内容忽略
      ClipboardIngestService.cs  防抖、序列号去重、文本/图片保存、状态消息
      ClipboardWriteGuard.cs     自身写回序列号 + 指纹抑制
      ClipboardWriter.cs         文本/全分辨率图片写回
      TrayIconService.cs         托盘图标、菜单、气泡提示
    ViewModels/
      MainViewModel.cs           加载、类型/时间筛选、搜索、命令、状态
      RecordItemViewModel.cs     预览、类型标签、缩略图按需加载与释放
    Infrastructure/
      ContentHasher.cs           SHA-256 文本/字节/流
      NativeMethods.cs           AddClipboardFormatListener / 序列号
      RelayCommand.cs            轻量 ICommand
tests/
  LiteClip.Tests/
    LiteClip.Tests.csproj        net8.0-windows, xUnit
    StorageTests.cs
    ImageTests.cs
installer/
  LiteClip.iss                   Inno Setup 安装脚本
docs/
  01-requirements.md
  02-design.md
  03-test-plan.md
  04-acceptance.md
  05-ai-process.md
  06-report-draft.md
  issues/
  evidence/
```

- 不建 `Core` 类库、不建接口层、不引 MVVM 框架/DI 容器；App 项目内用文件夹分层即可。
- 视图模型直接持有 `RecordRepository` 等具体对象，由 `App.xaml.cs` 手动组装。
- 运行时数据目录与源码目录完全分离；仓库中不出现 `cliphistory.db`、`images/`。

### 13.2 数据流

```
系统剪贴板
    │ WM_CLIPBOARDUPDATE
    ▼
ClipboardMonitor ──120ms 合并──> ClipboardIngestService
                                    │ 序列号检查 / ClipboardWriteGuard
                                    ▼
                            ClipboardService.Read
                            （FileDrop 忽略 > Bitmap > UnicodeText > ANSI）
                                    │
                  ┌─────────────────┴─────────────────┐
                  ▼                                   ▼
          图片分支                              文本分支
   规范化 → PNG 编码 → 大小校验          长度校验 → UTF-8 → SHA-256
   → SHA-256 → 最近图片哈希比较          → 最近文本哈希比较
                  │                                   │
                  └───────────────┬───────────────────┘
                                  ▼
                    RecordRepository.Insert（插入 + 清理，单事务）
                                  │
                      提交后删除被清理的 PNG 文件
                                  │
                    事件：新增 / 移除 / 状态消息
                                  ▼
                         MainViewModel（UI 线程）
                      增量更新集合 → 列表虚拟化
                                  │
                         记录项可见 → 缩略图按需加载

用户点击“复制”
    ▼
ClipboardWriteGuard.Arm(指纹) → ClipboardWriter.WriteText/WriteImage
    ▼
记录自身序列号 → 后续通知被忽略
```

### 13.3 主要风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| 当前机器只装了 .NET 10 SDK，编译 `net8.0-windows` 需要 8.0 引用包 | 阶段 1 可能无法直接构建 | 阶段 1 先实测；缺失时安装 .NET 8 SDK，或经用户确认调整目标框架，不擅自改需求 |
| 剪贴板被占用 | 漏记一次复制 | 5×50 ms 重试，失败在状态栏提示 |
| 同一次复制触发多条通知 | 重复记录 | 序列号去重 + 内容去重 |
| 图片回读像素格式变化导致哈希不同 | 自身写回产生重复图片 | 序列号层优先拦截；统一规范化为 Bgra32；三层防护 |
| 超大位图编码占内存 | 卡顿或 `OutOfMemoryException` | 后台编码、20 MB 上限、捕获并提示；不新增像素上限以免扩大需求 |
| 缩略图解码锁文件 | 删除图片失败 | `OnLoad` + `Freeze` + 短生命周期流 |
| 清理误删置顶 | 数据丢失 | SQL 限定 `Pinned = 0`，单测覆盖 |
| 数据库损坏 | 启动失败 | 明确报错并提示路径，不自动删库 |
| 文件残留 | 占用磁盘 | 接受孤儿文件，不自动扫描 |
| 热键未实现 | 用户无法用热键唤起 | 托盘双击/菜单可恢复窗口；热键列为未完成项 |
| 双开写库 | 数据竞争 | **未实现单实例**，双开风险仍存在 |
| 日志泄露内容 | 隐私 | 未实现独立日志；异常仅通过状态栏显示 |

### 13.4 分阶段计划

| 阶段 | 内容 | 完成判定（需实际执行） | 对应验收 |
| --- | --- | --- | --- |
| 0. 需求/设计确认 | 本文档与需求确认 | 用户确认 A1–A5 与文档 | — |
| 1. 项目骨架与存储初始化 | 解决方案、WPF 项目、`AppPaths`、建库建表、单实例、`dotnet build` | 构建通过；启动后数据目录出现 `cliphistory.db`，`user_version=1` | AC-36 |
| 2. 文本主流程 | 监听、文本读取、去重、入库、列表展示、复制 | 手动复制文本可入库；`dotnet test` 覆盖文本去重与复制抑制逻辑 | AC-01～06、AC-19、AC-21、AC-24 |
| 3. 图片主流程 | 图片读取、PNG 落盘、哈希去重、缩略图、写回、缺失处理 | 截图可保存与粘贴原图；图片目录结构符合设计 | AC-07～14、AC-20、AC-37 |
| 4. 筛选、搜索、置顶 | 内存筛选与搜索、置顶/取消置顶、增量排序 | 手动验证筛选与搜索；单测覆盖谓词与置顶排序 | AC-15～18、AC-22、AC-23 |
| 5. 容量与文件清理 | 200 条上限、置顶豁免、手动删除图片、删除联动文件 | 单测覆盖 201 条边界；手动验证文件同步删除 | AC-25～29 |
| 6. 稳定性与托盘 | 异常路径收口、托盘、完整手动回归；热键未交付 | 手动执行 12.2 清单并在记录中写明结果 | AC-35～45 |

- 每阶段只实现该阶段内容；阶段间不提前插入后续功能。
- 每阶段结束提供需要用户执行的命令，并在实际运行后汇报结果。
- 若阶段 1 发现目标框架无法用现有 SDK 构建，先报告错误与原因，再按最小改动修复（安装 SDK 或经确认调整 TFM），不跳过构建验证。

---

## 14. 交付版本实现核对（2026-11-17）

### 14.1 实际模块

| 目录/文件 | 实际职责 |
| --- | --- |
| `App.xaml.cs` | 组合根、数据库初始化、托盘生命周期、关闭隐藏到托盘、退出释放 |
| `MainWindow.xaml(.cs)` | 主界面、自绘标题栏、DWM 圆角、缩略图加载事件 |
| `Themes/Styles.xaml` | 配色、卡片、按钮、搜索框、下拉框样式 |
| `Assets/liteclip.ico` | exe / 窗口 / 托盘 / 安装包图标 |
| `Models/ClipboardRecord.cs` | 统一记录模型与文本/图片工厂方法 |
| `Storage/AppPaths.cs` | 数据根目录、数据库与图片路径解析、越界拒绝 |
| `Storage/DatabaseInitializer.cs` | 建库、建表、索引、`user_version` |
| `Storage/RecordRepository.cs` | 插入、查询、搜索、置顶、删除、容量清理、共享 PNG 引用判断 |
| `Storage/StorageResults.cs` | 插入/删除/清理结果与文件清理失败信息 |
| `Images/ImageFileStore.cs` | PNG 落盘、哈希路径、复用、删除 |
| `Images/ImageConverter.cs` | 位图转 Bgra32 静态 PNG |
| `Images/ThumbnailService.cs` | 240 px 等比缩略图 / 全分辨率解码 |
| `Services/ClipboardMonitor.cs` | `AddClipboardFormatListener` 消息窗口 |
| `Services/ClipboardService.cs` | 剪贴板读取、重试、文件内容忽略 |
| `Services/ClipboardIngestService.cs` | 防抖、序列号去重、保存、错误提示 |
| `Services/ClipboardWriteGuard.cs` | 自身写回序列号 + 指纹抑制 |
| `Services/ClipboardWriter.cs` | 文本/全分辨率图片写回 |
| `Services/TrayIconService.cs` | 托盘图标、菜单、气泡提示 |
| `ViewModels/MainViewModel.cs` | 类型/时间筛选、搜索、复制/置顶/删除命令、状态消息 |
| `ViewModels/RecordItemViewModel.cs` | 预览、类型标签、缩略图按需加载与释放 |
| `Infrastructure/ContentHasher.cs` | SHA-256 文本/字节/流 |
| `Infrastructure/RelayCommand.cs` | 轻量 ICommand |
| `Infrastructure/NativeMethods.cs` | 剪贴板监听与序列号 Win32 API |

### 14.2 与早期设计的差异

| 项目 | 早期设计 | 交付实现 |
| --- | --- | --- |
| 数据库文件名 | `liteclip.db` | `cliphistory.db`（按用户明确要求） |
| 系统托盘 | 非目标 | 已实现：关闭隐藏、托盘恢复/退出 |
| 全局热键 | 计划实现 | **未实现**，没有相关代码 |
| 时间筛选 | 未涉及 | 已实现快捷时间段 |
| 标题栏 | 系统标题栏 | 无边框自绘 + Windows 11 DWM 圆角 |
| 手动删除 | 有确认对话框 | 直接删除，无确认 |
| 文件清理失败 | 仅日志 | 状态栏红色错误提示 |
| 图片文件复用 | 未考虑多记录共享 | 删除前检查数据库引用，保留共享文件 |
| 单实例 | 计划使用 Mutex | 未实现 |
| 安装包 | 未涉及 | Inno Setup 自包含安装包 |
| 自动化测试 | 计划 11 类 | 实际 22 个测试（存储/图片） |

### 14.3 托盘与关闭数据流

```
用户点击关闭 / Alt+F4
    ▼
Window.Closing：_isExiting == false → e.Cancel = true
    ▼
Window.Hide(); NotifyIcon 保持 Visible；首次显示气泡提示
    ▼
托盘双击 → Show() / WindowState.Normal / Activate()
托盘菜单“退出” → _isExiting = true → Shutdown() → OnExit 释放 NotifyIcon、监听与接收服务
```

### 14.4 时间筛选

- 界面下拉选择时间段后，`MainViewModel.ApplyFilter()` 与类型筛选、关键字叠加。
- 使用记录 `CreatedAtUtc` 转本地时间后比较日期；最近 N 天包含今天。
- 仅影响可见集合，不改变数据库与排序。

### 14.5 交付测试边界

- 自动化：22 个 xUnit 测试，全部使用临时目录与生成图片，实际执行 22/22 通过。
- 手动：剪贴板监听、图片粘贴、托盘、时间筛选、容量 200 条、重启、安装包。
- 未实现：全局热键，相关验收项不可执行。

---

## 附：与需求待确认项的对应

本设计沿用需求文档附录的默认处理，若确认结果不同，需要同步调整的位置如下：

| 事项 | 本设计中的落点 | 若变更需修改 |
| --- | --- | --- |
| A1 连续去重是否受其他类型影响 | 6.1、6.2 的 `Kind` 限定查询 | 去重 SQL、单测、AC-03 |
| A2 图片是否全历史去重 | 6.2 只查最近一条 | 去重 SQL、文件复用逻辑、AC-10 |
| A3 20 MB 口径 | 10 按 PNG 字节判断 | 上限判断位置、AC-12 |
| A4 搜索时图片处理 | 2.3 内存过滤只保留命中文本 | 过滤谓词、AC-16 |
| A5 关闭行为 | 交付实现为关闭隐藏到托盘，托盘恢复/退出；热键未实现 | 窗口关闭事件、托盘服务、AC-40～45 |
