using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MyWorkTodos;

/// <summary>WinUI 表现层辅助：把 RTF 首张内嵌图片字节转为 BitmapImage（按 RTF 字符串引用缓存）。</summary>
internal static class WinUiRtfThumbnails
{
    private sealed class Box(ImageSource? image)
    {
        public ImageSource? Image { get; } = image;
    }

    private static readonly ConditionalWeakTable<string, Box> Cache = new();

    public static ImageSource? GetOrCreate(string? rtf, int decodeWidth = 160)
    {
        if (string.IsNullOrEmpty(rtf)) return null;
        if (Cache.TryGetValue(rtf, out var cached)) return cached.Image;

        var img = CreateThumbnail(rtf, decodeWidth);
        Cache.AddOrUpdate(rtf, new Box(img));
        return img;
    }

    public static ImageSource? CreateThumbnail(string? rtf, int decodeWidth = 160)
    {
        var bytes = RtfImages.FirstImageBytes(rtf);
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
