using LiteClip.App.Infrastructure;
using LiteClip.App.Models;

namespace LiteClip.App.Services;

/// <summary>
/// 自身写回剪贴板时的统一去重入口。后续实现“重新复制”时，先 Arm 指纹并在写入后
/// MarkSelfWrite，本类会同时用剪贴板序列号和一次性指纹令牌拦截自身写入。
/// </summary>
public sealed class ClipboardWriteGuard
{
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(1);

    private readonly object _sync = new();
    private long? _selfSequenceNumber;
    private RecordKind? _armedKind;
    private string? _armedHash;
    private long _expiresAtUtcTicks;

    public void Arm(RecordKind kind, string contentHash, TimeSpan? lifetime = null)
    {
        if (!ContentHasher.IsSha256Hex(contentHash))
        {
            throw new ArgumentException("SHA-256 必须是 64 位十六进制字符串。", nameof(contentHash));
        }

        var effectiveLifetime = lifetime ?? DefaultLifetime;
        if (effectiveLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "抑制窗口必须大于 0。");
        }

        lock (_sync)
        {
            _armedKind = kind;
            _armedHash = contentHash.ToLowerInvariant();
            _expiresAtUtcTicks = DateTime.UtcNow.Add(effectiveLifetime).Ticks;
        }
    }

    public void MarkSelfWrite(uint sequenceNumber)
    {
        lock (_sync)
        {
            _selfSequenceNumber = sequenceNumber;
        }
    }

    public bool IsSelfWrite(uint sequenceNumber)
    {
        lock (_sync)
        {
            return _selfSequenceNumber == sequenceNumber;
        }
    }

    public bool ShouldIgnore(uint sequenceNumber, RecordKind kind, string contentHash)
    {
        lock (_sync)
        {
            if (_selfSequenceNumber == sequenceNumber)
            {
                return true;
            }

            if (_armedKind is null)
            {
                return false;
            }

            if (DateTime.UtcNow.Ticks > _expiresAtUtcTicks)
            {
                ClearArmedCore();
                return false;
            }

            if (_armedKind == kind
                && string.Equals(_armedHash, contentHash, StringComparison.OrdinalIgnoreCase))
            {
                ClearArmedCore();
                return true;
            }

            return false;
        }
    }

    private void ClearArmedCore()
    {
        _armedKind = null;
        _armedHash = null;
        _expiresAtUtcTicks = 0;
    }
}
