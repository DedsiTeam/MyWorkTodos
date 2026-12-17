using System.Drawing.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using GdiImage = System.Drawing.Image;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private static readonly string[] SupportedImageExts = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];
    private static string CanvasImagesDir => Path.Combine(AppDatabase.DataDir, "canvas_images");

    private readonly Dictionary<string, BitmapImage> _imageCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _preferSystemClipboard = true;

    private static string? ResolveCanvasImagePath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var full = Path.Combine(CanvasImagesDir, Path.GetFileName(fileName));
        return File.Exists(full) ? full : null;
    }

    private BitmapImage? CachedBitmapImage(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        if (_imageCache.TryGetValue(fileName, out var cached)) return cached;
        var full = ResolveCanvasImagePath(fileName);
        if (full == null) return null;
        var bmp = new BitmapImage(new Uri(full));
        _imageCache[fileName] = bmp;
        return bmp;
    }

    private (string FileName, double Width, double Height) SaveImageStreamToCanvas(Stream sourceStream)
    {
        Directory.CreateDirectory(CanvasImagesDir);
        using var img = GdiImage.FromStream(sourceStream);
        double w = img.Width;
        double h = img.Height;
        var fileName = $"{Ulid.NewUlid()}.png";
        var destPath = Path.Combine(CanvasImagesDir, fileName);
        img.Save(destPath, ImageFormat.Png);
        return (fileName, w, h);
    }

    private void AddImageElement(string fileName, double pixelW, double pixelH, Point? atWorld = null)
    {
        double w = Math.Max(48, pixelW);
        double h = Math.Max(48, pixelH);
        const double maxInitial = 520;
        if (Math.Max(w, h) > maxInitial)
        {
            double s = maxInitial / Math.Max(w, h);
            w = Math.Round(w * s);
            h = Math.Round(h * s);
        }

        var center = atWorld ?? World(Center);
        var id = Ulid.NewUlid().ToString();
        var element = new CanvasElement(
            id, ElementKind.Image,
            center.X - w / 2d, center.Y - h / 2d, w, h,
            "", 5, ZIndex: NextZIndex(), BorderHex: "#D8DCE8", ImagePath: fileName);
        _selected.Clear();
        _selected.Add(id);
        Commit(new(_items) { [id] = element });
        SetTool("Select");
        _ = FlashStatusAsync("已粘贴图片");
    }

    private async Task<bool> TryPasteClipboardImageAsync(Point? atWorld = null)
    {
        if (_editing || _pointer != null) return false;
        try
        {
            var data = Clipboard.GetContent();
            if (data == null) return false;

            if (data.Contains(StandardDataFormats.Bitmap))
            {
                var streamRef = await data.GetBitmapAsync();
                using var winrtStream = await streamRef.OpenReadAsync();
                using var netStream = winrtStream.AsStreamForRead();
                using var ms = new MemoryStream();
                await netStream.CopyToAsync(ms);
                ms.Position = 0;
                var (fileName, w, h) = SaveImageStreamToCanvas(ms);
                AddImageElement(fileName, w, h, atWorld);
                return true;
            }

            if (data.Contains(StandardDataFormats.StorageItems))
            {
                var items = await data.GetStorageItemsAsync();
                foreach (var item in items)
                {
                    if (item is not StorageFile file) continue;
                    var ext = Path.GetExtension(file.Path);
                    if (!SupportedImageExts.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
                    using var fs = File.OpenRead(file.Path);
                    var (fileName, w, h) = SaveImageStreamToCanvas(fs);
                    AddImageElement(fileName, w, h, atWorld);
                    return true;
                }
            }
        }
        catch
        {
            // 剪贴板不可用或非图片格式时静默回退
        }
        return false;
    }

    private async Task InsertLocalImageAsync(Point? atWorld = null)
    {
        if (_editing || _pointer != null || App.MainWindow is null) return;
        _editing = true;
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail
            };
            foreach (var ext in SupportedImageExts) picker.FileTypeFilter.Add(ext);
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));

            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            using var fs = File.OpenRead(file.Path);
            var (fileName, w, h) = SaveImageStreamToCanvas(fs);
            _editing = false;
            AddImageElement(fileName, w, h, atWorld);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "插入图片失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
        finally
        {
            _editing = false;
            Focus(FocusState.Programmatic);
        }
    }

    private async void PasteCommandAsync(Point? atWorld = null)
    {
        if (_preferSystemClipboard || _clipboard.Count == 0)
        {
            if (await TryPasteClipboardImageAsync(atWorld)) return;
        }
        Paste(atWorld);
    }
}
