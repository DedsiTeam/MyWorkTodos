using System.Security.Cryptography;

namespace MyWorkTodos;

/// <summary>
/// ULID 生成器（26 位 Crockford Base32：10 位毫秒时间戳 + 16 位随机数）。
/// 可按字符串字典序排序即等于按创建时间排序；同一毫秒内生成的 ID 严格递增。
/// </summary>
public static class Ulid
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly object Gate = new();
    private static long _lastMs;
    private static readonly byte[] LastRandom = new byte[10];

    /// <summary>以当前时间生成一个新的 ULID（单调递增）。</summary>
    public static string NewUlid()
    {
        lock (Gate)
        {
            var ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            if (ms <= _lastMs)
            {
                // 同一毫秒（或时钟回拨）：沿用上次时间戳，随机部分 +1 保证递增
                ms = _lastMs;
                if (!Increment(LastRandom))
                {
                    ms = ++_lastMs;
                    RandomNumberGenerator.Fill(LastRandom);
                }
            }
            else
            {
                _lastMs = ms;
                RandomNumberGenerator.Fill(LastRandom);
            }

            return Encode(ms, LastRandom);
        }
    }

    /// <summary>以指定时间生成 ULID（用于迁移旧数据，保留创建时间顺序）。</summary>
    public static string NewUlid(DateTime localTime)
    {
        var ms = new DateTimeOffset(localTime).ToUnixTimeMilliseconds();
        var rnd = new byte[10];
        RandomNumberGenerator.Fill(rnd);
        return Encode(Math.Max(ms, 0), rnd);
    }

    /// <summary>是否为合法的 ULID 字符串（不区分大小写）。</summary>
    public static bool IsValid(string? value)
    {
        if (value is null || value.Length != 26) return false;
        foreach (var c in value)
            if (Alphabet.IndexOf(char.ToUpperInvariant(c)) < 0) return false;
        return value[0] <= '7'; // 128 位上限
    }

    /// <summary>从 ULID 中解析出创建时间（本地时间）。</summary>
    public static DateTime? ToDateTime(string? ulid)
    {
        if (!IsValid(ulid)) return null;
        long ms = 0;
        for (int i = 0; i < 10; i++)
            ms = (ms << 5) | (long)Alphabet.IndexOf(char.ToUpperInvariant(ulid![i]));
        return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    }

    private static bool Increment(byte[] bytes)
    {
        for (int i = bytes.Length - 1; i >= 0; i--)
        {
            if (++bytes[i] != 0) return true;
        }
        return false; // 溢出
    }

    private static string Encode(long timestampMs, byte[] random)
    {
        UInt128 value = ((UInt128)(ulong)timestampMs << 80);
        for (int i = 0; i < 10; i++)
            value |= (UInt128)random[i] << (8 * (9 - i));

        var chars = new char[26];
        for (int i = 25; i >= 0; i--)
        {
            chars[i] = Alphabet[(int)(value & 31)];
            value >>= 5;
        }
        return new string(chars);
    }
}
