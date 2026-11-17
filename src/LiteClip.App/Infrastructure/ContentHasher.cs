using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LiteClip.App.Infrastructure;

/// <summary>文本与图片文件共用的 SHA-256 计算入口。</summary>
public static class ContentHasher
{
    public const int Sha256HexLength = 64;

    public static string ComputeSha256(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ComputeSha256(Encoding.UTF8.GetBytes(text));
    }

    public static string ComputeSha256(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ComputeSha256(data.AsSpan());
    }

    public static string ComputeSha256(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static string ComputeSha256(ReadOnlySpan<byte> data)
    {
        return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    public static bool IsSha256Hex(string? value)
    {
        if (value is null || value.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
