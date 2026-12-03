using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MyWorkTodos;

public sealed record RtfImage(byte[] Bytes, string MimeType);

/// <summary>从 RTF 文本中提取内嵌图片（PNG / JPEG / DIB），用于缩略图、图片计数和 MCP 读取。</summary>
public static class RtfImages
{
    public static int Count(string? rtf)
    {
        if (string.IsNullOrEmpty(rtf) || !rtf.Contains("\\pict", StringComparison.Ordinal))
            return 0;

        return ScanPictGroups(rtf, extractBytes: false, maxCount: int.MaxValue).Count;
    }

    public static List<RtfImage> ExtractAll(string? rtf)
    {
        if (string.IsNullOrEmpty(rtf) || !rtf.Contains("\\pict", StringComparison.Ordinal))
            return [];

        return ScanPictGroups(rtf, extractBytes: true, maxCount: int.MaxValue);
    }

    public static byte[]? FirstImageBytes(string? rtf)
    {
        if (string.IsNullOrEmpty(rtf) || !rtf.Contains("\\pict", StringComparison.Ordinal))
            return null;

        var list = ScanPictGroups(rtf, extractBytes: true, maxCount: 1);
        return list.Count > 0 ? list[0].Bytes : null;
    }

    /// <summary>创建缩略图。必须在 UI 线程调用。</summary>
    public static ImageSource? CreateThumbnail(string? rtf, int decodeWidth = 160)
    {
        var bytes = FirstImageBytes(rtf);
        if (bytes is null || bytes.Length == 0) return null;

        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage { DecodePixelWidth = decodeWidth };
            bmp.SetSource(ms.AsRandomAccessStream());
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    // ---------- RTF \pict 组扫描 ----------

    private enum PictFormat
    {
        None,
        Png,
        Jpeg,
        Dib
    }

    private static List<RtfImage> ScanPictGroups(string rtf, bool extractBytes, int maxCount)
    {
        var results = new List<RtfImage>();
        var len = rtf.Length;
        var i = 0;

        while (i < len && results.Count < maxCount)
        {
            var c = rtf[i];
            if (c == '\\')
            {
                // 跳过转义字符，避免 \{ \} \\ 影响括号深度
                i += (i + 1 < len) ? 2 : 1;
                continue;
            }

            if (c != '{')
            {
                i++;
                continue;
            }

            // 检查组开头是否是 \nonshppict 或 \pict
            var next = SkipWhitespace(rtf, i + 1);
            if (StartsWithControlWord(rtf, next, "nonshppict"))
            {
                i = SkipGroup(rtf, i);
                continue;
            }

            if (StartsWithControlWord(rtf, next, "pict"))
            {
                var nextIdx = ParsePictGroup(rtf, i, extractBytes, out var image);
                if (image is not null)
                    results.Add(image);
                i = nextIdx;
                continue;
            }

            i++;
        }

        return results;
    }

    private static int ParsePictGroup(string rtf, int groupStart, bool extractBytes, out RtfImage? image)
    {
        image = null;
        var len = rtf.Length;
        var i = groupStart + 1;
        var depth = 1;
        var format = PictFormat.None;
        StringBuilder? hex = extractBytes ? new StringBuilder() : null;
        var hexChars = 0;

        while (i < len && depth > 0)
        {
            var c = rtf[i];
            if (c == '\\')
            {
                if (i + 1 >= len)
                {
                    i++;
                    break;
                }

                var next = rtf[i + 1];
                if (char.IsAsciiLetter(next))
                {
                    var wordStart = i + 1;
                    var p = wordStart;
                    while (p < len && char.IsAsciiLetter(rtf[p])) p++;
                    var word = rtf.AsSpan(wordStart, p - wordStart);

                    if (p < len && rtf[p] == '-') p++;
                    while (p < len && char.IsAsciiDigit(rtf[p])) p++;
                    if (p < len && rtf[p] == ' ') p++; // RTF 控制字后面的单个空格是分隔符

                    if (depth == 1)
                    {
                        if (word.SequenceEqual("pngblip")) format = PictFormat.Png;
                        else if (word.SequenceEqual("jpegblip")) format = PictFormat.Jpeg;
                        else if (word.SequenceEqual("dibitmap")) format = PictFormat.Dib;
                    }

                    i = p;
                    continue;
                }

                // \'hh 或 \{ \} \\ \* 等
                if (next == '\'' && i + 3 < len) i += 4;
                else i += 2;
                continue;
            }

            if (c == '{')
            {
                depth++;
                i++;
                continue;
            }

            if (c == '}')
            {
                depth--;
                i++;
                continue;
            }

            if (depth == 1 && IsHexDigit(c))
            {
                hexChars++;
                hex?.Append(c);
            }

            i++;
        }

        if (format == PictFormat.None || hexChars < 2)
            return i;

        if (!extractBytes)
        {
            image = new RtfImage([], MimeTypeOf(format));
            return i;
        }

        try
        {
            if (hex!.Length % 2 == 1)
                hex.Length -= 1;

            var raw = Convert.FromHexString(hex.ToString());
            if (raw.Length == 0)
                return i;

            if (format == PictFormat.Dib)
            {
                var png = ConvertDibToPng(raw);
                if (png is { Length: > 0 })
                    image = new RtfImage(png, "image/png");
            }
            else
            {
                image = new RtfImage(raw, MimeTypeOf(format));
            }
        }
        catch
        {
            // 忽略损坏的图片数据，避免影响其他图片和正文读取
            image = null;
        }

        return i;
    }

    private static string MimeTypeOf(PictFormat format) => format switch
    {
        PictFormat.Png => "image/png",
        PictFormat.Jpeg => "image/jpeg",
        PictFormat.Dib => "image/png",
        _ => "application/octet-stream"
    };

    private static byte[]? ConvertDibToPng(byte[] dib)
    {
        if (dib.Length < 12) return null;

        var biSize = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(0, 4));
        uint paletteBytes = 0;
        if (dib.Length >= 40 && biSize >= 40)
        {
            var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14, 2));
            var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16, 4));
            var clrUsed = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(32, 4));
            if (clrUsed > 0)
                paletteBytes = clrUsed * 4;
            else if (bitCount <= 8)
                paletteBytes = (1u << bitCount) * 4;
            else if (compression == 3 && biSize == 40)
                paletteBytes = 12;
        }

        var bmp = new byte[14 + dib.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2, 4), (uint)bmp.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10, 4), 14u + biSize + paletteBytes);
        Buffer.BlockCopy(dib, 0, bmp, 14, dib.Length);

        using var src = new MemoryStream(bmp);
        using var img = Image.FromStream(src);
        using var dst = new MemoryStream();
        img.Save(dst, ImageFormat.Png);
        return dst.ToArray();
    }

    private static int SkipGroup(string rtf, int groupStart)
    {
        var len = rtf.Length;
        var i = groupStart + 1;
        var depth = 1;
        while (i < len && depth > 0)
        {
            var c = rtf[i];
            if (c == '\\')
            {
                i += (i + 1 < len) ? 2 : 1;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}') depth--;
            i++;
        }
        return i;
    }

    private static int SkipWhitespace(string s, int i)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '\r' || s[i] == '\n' || s[i] == '\t'))
            i++;
        return i;
    }

    private static bool StartsWithControlWord(string rtf, int index, string word)
    {
        if (index >= rtf.Length || rtf[index] != '\\') return false;
        var start = index + 1;
        if (start + word.Length > rtf.Length) return false;
        if (!rtf.AsSpan(start, word.Length).SequenceEqual(word)) return false;
        var after = start + word.Length;
        return after >= rtf.Length || !char.IsAsciiLetter(rtf[after]);
    }

    private static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
}
