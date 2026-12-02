using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MyWorkTodos;

/// <summary>从 RTF 文本中提取内嵌图片（PNG / JPEG），用于列表缩略图和图片计数。</summary>
public static partial class RtfImages
{
    // \pngblip 或 \jpegblip，后面跟若干控制字（\picw.. \pich.. 等），再是十六进制图片数据，直到 }
    [GeneratedRegex(@"\\(?:pngblip|jpegblip)(?:\\[a-zA-Z]+-?\d*)*\s+(?<hex>[0-9a-fA-F\s]+)\}")]
    private static partial Regex BlipRegex();

    public static int Count(string? rtf)
    {
        if (string.IsNullOrEmpty(rtf) || !rtf.Contains("blip", StringComparison.Ordinal)) return 0;
        return BlipRegex().Count(rtf);
    }

    public static byte[]? FirstImageBytes(string? rtf)
    {
        if (string.IsNullOrEmpty(rtf)) return null;
        var m = BlipRegex().Match(rtf);
        if (!m.Success) return null;

        try
        {
            var hex = string.Concat(m.Groups["hex"].Value.Where(c => !char.IsWhiteSpace(c)));
            if (hex.Length % 2 == 1) hex = hex[..^1];
            return Convert.FromHexString(hex);
        }
        catch
        {
            return null;
        }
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
}
