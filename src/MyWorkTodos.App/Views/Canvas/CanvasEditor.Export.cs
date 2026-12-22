using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;
using GdiColor = System.Drawing.Color;
using GdiFont = System.Drawing.Font;
using GdiFontStyle = System.Drawing.FontStyle;
using GdiPen = System.Drawing.Pen;
using GdiPointF = System.Drawing.PointF;
using GdiRectF = System.Drawing.RectangleF;
using GdiSolidBrush = System.Drawing.SolidBrush;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private async void ExportImageClick(object sender, RoutedEventArgs e)
    {
        if (_editing || _pointer != null) return;
        var nodes = OrderedNodes();
        if (nodes.Count == 0 || App.MainWindow is null) return;

        _editing = true;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = SanitizeFileName(TitleLabel.Text)
            };
            picker.FileTypeChoices.Add("PNG 图片", [".png"]);
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));

            var file = await picker.PickSaveFileAsync();
            if (file == null) return;

            RenderCanvasToPng(nodes, file.Path);
            _ = FlashStatusAsync("已导出图片");
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "导出失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
        finally
        {
            _editing = false;
            Focus(FocusState.Programmatic);
        }
    }

    private async void ExportHtmlClick(object sender, RoutedEventArgs e)
    {
        if (_editing || _pointer != null) return;
        var nodes = OrderedNodes();
        if (nodes.Count == 0 || App.MainWindow is null) return;

        _editing = true;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = SanitizeFileName(TitleLabel.Text)
            };
            picker.FileTypeChoices.Add("HTML 动态网页", [".html"]);
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));

            var file = await picker.PickSaveFileAsync();
            if (file == null) return;

            var html = BuildAnimatedHtml(nodes, TitleLabel.Text);
            await File.WriteAllTextAsync(file.Path, html, Encoding.UTF8);
            _ = FlashStatusAsync("已导出网页");
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "导出失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
        finally
        {
            _editing = false;
            Focus(FocusState.Programmatic);
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "无限画布" : clean;
    }

    private static GdiColor ToGdiColor(Windows.UI.Color c) => GdiColor.FromArgb(c.A, c.R, c.G, c.B);

    private static GdiColor HexToGdi(string hex, GdiColor fallback) =>
        ToGdiColor(ParseHex(hex, Windows.UI.Color.FromArgb(fallback.A, fallback.R, fallback.G, fallback.B)));

    private void RenderCanvasToPng(List<CanvasElement> nodes, string outputPath)
    {
        const double pad = 48;
        double minX = nodes.Min(n => n.X) - pad;
        double minY = nodes.Min(n => n.Y) - pad;
        double maxX = nodes.Max(n => n.X + n.Width) + pad;
        double maxY = nodes.Max(n => n.Y + n.Height) + pad;
        double worldW = Math.Max(100, maxX - minX);
        double worldH = Math.Max(100, maxY - minY);

        // 默认 2 倍超采样保证高清锐利，超大画布自动限制在 8192px 内避免内存溢出
        float scale = 2.0f;
        if (worldW * scale > 8192) scale = (float)(8192 / worldW);
        if (worldH * scale > 8192) scale = Math.Min(scale, (float)(8192 / worldH));
        scale = Math.Max(0.5f, scale);

        int pixelW = Math.Max(1, (int)Math.Ceiling(worldW * scale));
        int pixelH = Math.Max(1, (int)Math.Ceiling(worldH * scale));

        using var bitmap = new Bitmap(pixelW, pixelH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(GdiColor.FromArgb(0xFC, 0xFC, 0xFE));

        g.ScaleTransform(scale, scale);
        g.TranslateTransform((float)-minX, (float)-minY);

        // 背景点阵
        using (var dotBrush = new GdiSolidBrush(GdiColor.FromArgb(0xDA, 0xDA, 0xE6)))
        {
            double startX = Math.Floor(minX / 24) * 24;
            double startY = Math.Floor(minY / 24) * 24;
            for (double x = startX; x <= maxX; x += 24)
                for (double y = startY; y <= maxY; y += 24)
                    g.FillEllipse(dotBrush, (float)x - 1f, (float)y - 1f, 2f, 2f);
        }

        // 先画连线，再按 ZIndex 顺序画节点
        foreach (var item in _items.Values)
            if (item.Kind == ElementKind.Arrow) ExportDrawLink(g, item);

        foreach (var item in nodes)
            ExportDrawNode(g, item);

        bitmap.Save(outputPath, ImageFormat.Png);
    }

    private void ExportDrawLink(Graphics g, CanvasElement link)
    {
        if (link.From == null || link.To == null ||
            !_items.TryGetValue(link.From, out var a) || !_items.TryGetValue(link.To, out var b)) return;
        var dx = b.X - a.X + (b.Width - a.Width) / 2;
        var dy = b.Y - a.Y + (b.Height - a.Height) / 2;
        if (Math.Abs(dx) <= (a.Width + b.Width) / 2 && Math.Abs(dy) <= (a.Height + b.Height) / 2) return;

        var start = Edge(a, dx, dy);
        var end = Edge(b, -dx, -dy);
        float px = (float)start.X, py = (float)start.Y;
        float qx = (float)end.X, qy = (float)end.Y;

        bool hasReverse = _items.Values.Any(o => o.Kind == ElementKind.Arrow && o.From == link.To && o.To == link.From);
        if (hasReverse)
        {
            var len = double.Hypot(qx - px, qy - py);
            if (len > 1)
            {
                float ox = (float)(-(qy - py) / len * 9);
                float oy = (float)((qx - px) / len * 9);
                px += ox; py += oy;
                qx += ox; qy += oy;
            }
        }

        var color = HexToGdi(EffectiveArrowHex(link), GdiColor.FromArgb(0x81, 0x86, 0x9B));
        float strokeWidth = (float)(link.StrokeWidth ?? 2);
        using var pen = new GdiPen(color, strokeWidth);
        if (link.Dashed) pen.DashPattern = [6f / strokeWidth, 4f / strokeWidth];
        g.DrawLine(pen, px, py, qx, qy);

        using var brush = new GdiSolidBrush(color);
        var angle = Math.Atan2(qy - py, qx - px);
        var wingLen = 10 + strokeWidth;

        void DrawHead(float tx, float ty, double dir)
        {
            var p1 = new GdiPointF(tx, ty);
            var p2 = new GdiPointF((float)(tx - wingLen * Math.Cos(dir - 0.45)), (float)(ty - wingLen * Math.Sin(dir - 0.45)));
            var p3 = new GdiPointF((float)(tx - wingLen * Math.Cos(dir + 0.45)), (float)(ty - wingLen * Math.Sin(dir + 0.45)));
            g.FillPolygon(brush, [p1, p2, p3]);
        }

        DrawHead(qx, qy, angle);
        if (link.Bidirectional) DrawHead(px, py, angle + Math.PI);

        if (!string.IsNullOrWhiteSpace(link.Text))
        {
            using var font = new GdiFont("Microsoft YaHei UI", 12f, GdiFontStyle.Regular, GraphicsUnit.Pixel);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            var measured = g.MeasureString(link.Text, font, 180, fmt);
            float bw = measured.Width + 14;
            float bh = measured.Height + 6;
            float mx = (px + qx) / 2f - bw / 2f;
            float my = (py + qy) / 2f - bh / 2f;
            var rect = new GdiRectF(mx, my, bw, bh);
            using var pillPath = RoundedRectPath(rect, 6f);
            using var bg = new GdiSolidBrush(GdiColor.FromArgb(0xFC, 0xFC, 0xFE));
            using var border = new GdiPen(GdiColor.FromArgb(0xE2, 0xE4, 0xEC), 1f);
            g.FillPath(bg, pillPath);
            g.DrawPath(border, pillPath);
            g.DrawString(link.Text, font, brush, rect, fmt);
        }
    }

    private void ExportDrawNode(Graphics g, CanvasElement item)
    {
        var rect = new GdiRectF((float)item.X, (float)item.Y, (float)item.Width, (float)item.Height);
        var fillHex = EffectiveFillHex(item);
        bool shape = IsShape(item.Kind);
        var shapeDef = shape ? CanvasShapes.Resolve(item) : null;
        bool hasFill = item.Kind != ElementKind.Text &&
            !(shapeDef?.IsOpenStroke ?? false) &&
            !string.Equals(fillHex, TransparentHex, StringComparison.OrdinalIgnoreCase);

        var borderHex = EffectiveBorderHex(item);
        bool hasBorder = !string.Equals(borderHex, TransparentHex, StringComparison.OrdinalIgnoreCase);

        GdiSolidBrush? fillBrush = hasFill ? new GdiSolidBrush(HexToGdi(fillHex, GdiColor.White)) : null;
        GdiPen? borderPen = hasBorder
            ? new GdiPen(HexToGdi(borderHex, GdiColor.FromArgb(0x5A, 0x60, 0x75)),
                (float)EffectiveNodeStrokeWidth(item))
            : null;
        try
        {
            if (item.Kind == ElementKind.Image)
            {
                var imgPath = ResolveCanvasImagePath(item.ImagePath);
                using var path = RoundedRectPath(rect, 8f);
                if (imgPath != null)
                {
                    using var img = System.Drawing.Image.FromFile(imgPath);
                    var state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    g.DrawImage(img, rect);
                    g.Restore(state);
                }
                if (borderPen != null) g.DrawPath(borderPen, path);
                return;
            }
            if (item.Kind == ElementKind.Todo)
            {
                ExportDrawTodoCard(g, item, rect, fillBrush, borderPen);
                return;
            }
            if (item.Kind == ElementKind.Container)
            {
                ExportDrawContainer(g, item, rect, fillBrush, borderPen);
                return;
            }
            if (item.Kind == ElementKind.Ddd)
            {
                ExportDrawDddCard(g, item, rect, fillBrush, borderPen);
                return;
            }
            if (shape)
            {
                using var path = CanvasShapes.BuildGdiPath(shapeDef!.Key, item.X, item.Y, item.Width, item.Height);
                if (fillBrush != null) g.FillPath(fillBrush, path);
                if (borderPen != null) g.DrawPath(borderPen, path);
            }
            else if (item.Kind == ElementKind.Note)
            {
                using var path = RoundedRectPath(rect, 10f);
                if (fillBrush != null) g.FillPath(fillBrush, path);
                if (borderPen != null) g.DrawPath(borderPen, path);
            }
        }
        finally
        {
            fillBrush?.Dispose();
            borderPen?.Dispose();
        }

        if (string.IsNullOrEmpty(item.Text)) return;

        var pad = shape
            ? CanvasShapes.TextPadding(shapeDef!.Key, item.Width, item.Height)
            : new Thickness(item.Kind == ElementKind.Text ? 6 : 12);
        var textRect = new GdiRectF(
            rect.X + (float)pad.Left,
            rect.Y + (float)pad.Top,
            Math.Max(1, rect.Width - (float)(pad.Left + pad.Right)),
            Math.Max(1, rect.Height - (float)(pad.Top + pad.Bottom)));

        var family = string.IsNullOrWhiteSpace(item.FontFamily) ? "Microsoft YaHei UI" : item.FontFamily;
        var fontSize = (float)EffectiveFontSize(item);
        using var font = new GdiFont(family, fontSize, item.Bold ? GdiFontStyle.Bold : GdiFontStyle.Regular, GraphicsUnit.Pixel);
        using var textBrush = new GdiSolidBrush(HexToGdi(EffectiveTextHex(item), GdiColor.FromArgb(0x25, 0x26, 0x34)));
        using var format = new StringFormat
        {
            Alignment = EffectiveTextAlign(item) switch
            {
                TextAlignment.Center => StringAlignment.Center,
                TextAlignment.Right => StringAlignment.Far,
                _ => StringAlignment.Near
            },
            LineAlignment = EffectiveVerticalAlign(item) switch
            {
                VerticalAlignment.Center => StringAlignment.Center,
                VerticalAlignment.Bottom => StringAlignment.Far,
                _ => StringAlignment.Near
            },
            Trimming = StringTrimming.EllipsisCharacter
        };
        g.DrawString(item.Text, font, textBrush, textRect, format);
    }

    private static GraphicsPath RoundedRectPath(GdiRectF rect, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void ExportDrawDddCard(Graphics g, CanvasElement item, GdiRectF rect, GdiSolidBrush? fillBrush, GdiPen? borderPen)
    {
        var def = ResolveDdd(item);
        var (title, bodyLines) = ParseDddText(item.Text, def.Label);
        var family = string.IsNullOrWhiteSpace(item.FontFamily) ? "Microsoft YaHei UI" : item.FontFamily;
        var baseSize = (float)EffectiveFontSize(item);

        if (def.IsArray)
        {
            var stackRect = new GdiRectF(rect.X + 5f, rect.Y + 5f, rect.Width, rect.Height);
            using var stackPath = RoundedRectPath(stackRect, 10f);
            using var stackFill = new GdiSolidBrush(HexToGdi(def.HeaderBgHex, GdiColor.WhiteSmoke));
            using var stackPen = new GdiPen(HexToGdi(def.BorderHex, GdiColor.Teal), 1f);
            g.FillPath(stackFill, stackPath);
            g.DrawPath(stackPen, stackPath);
        }

        float cx = rect.X + 12f;
        float cw = Math.Max(20f, rect.Width - 24f);
        using var titleFont = new GdiFont(family, Math.Max(13f, baseSize + 1f), GdiFontStyle.Bold, GraphicsUnit.Pixel);
        var titleMeasured = g.MeasureString(title, titleFont, (int)cw);
        float titleH = Math.Min(titleMeasured.Height, (baseSize + 1f) * 2.6f);
        float headerH = 8f + 20f + 5f + titleH + 8f;

        using var cardPath = RoundedRectPath(rect, 10f);
        var state = g.Save();
        g.SetClip(cardPath, CombineMode.Intersect);
        if (fillBrush != null) g.FillPath(fillBrush, cardPath);
        using (var hdrBrush = new GdiSolidBrush(HexToGdi(def.HeaderBgHex, GdiColor.Lavender)))
            g.FillRectangle(hdrBrush, rect.X, rect.Y, rect.Width, headerH);
        using (var divPen = new GdiPen(HexToGdi(def.DividerHex, GdiColor.LightGray), 1f))
            g.DrawLine(divPen, rect.X, rect.Y + headerH, rect.Right, rect.Y + headerH);
        g.Restore(state);
        if (borderPen != null) g.DrawPath(borderPen, cardPath);

        float cy = rect.Y + 8f;
        using var badgeFont = new GdiFont(family, 11f, GdiFontStyle.Bold, GraphicsUnit.Pixel);
        string badgeLabel = $"{def.BadgeGlyph}  {def.BadgeText}";
        var bSize = g.MeasureString(badgeLabel, badgeFont);
        var bRect = new GdiRectF(cx, cy, Math.Min(cw, bSize.Width + 10f), 20f);
        using (var bp = RoundedRectPath(bRect, 6f))
        using (var bb = new GdiSolidBrush(HexToGdi(def.BadgeBgHex, GdiColor.Lavender)))
        using (var bf = new GdiSolidBrush(HexToGdi(def.AccentHex, GdiColor.MediumPurple)))
        using (var bfmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.FillPath(bb, bp);
            g.DrawString(badgeLabel, badgeFont, bf, bRect, bfmt);
        }

        cy += 25f;
        using var titleBrush = new GdiSolidBrush(GdiColor.FromArgb(0x18, 0x18, 0x1B));
        using var titleFmt = new StringFormat
        {
            Alignment = EffectiveTextAlign(item) switch
            {
                TextAlignment.Center => StringAlignment.Center,
                TextAlignment.Right => StringAlignment.Far,
                _ => StringAlignment.Near
            },
            Trimming = StringTrimming.EllipsisCharacter
        };
        g.DrawString(title, titleFont, titleBrush, new GdiRectF(cx, cy, cw, titleH), titleFmt);

        cy = rect.Y + headerH + 8f;
        float bodySize = Math.Max(11f, baseSize - 1.5f);
        using var bodyFont = new GdiFont(family, bodySize, item.Bold ? GdiFontStyle.Bold : GdiFontStyle.Regular, GraphicsUnit.Pixel);
        using var bodyBrush = new GdiSolidBrush(HexToGdi(EffectiveTextHex(item), GdiColor.FromArgb(0x25, 0x26, 0x34)));
        using var sepPen = new GdiPen(GdiColor.FromArgb(0xEC, 0xEE, 0xF5), 1f);
        foreach (var rawLine in bodyLines)
        {
            if (cy >= rect.Bottom - 8f) break;
            var trimmed = rawLine.Trim();
            if (trimmed is "---" or "———")
            {
                cy += 4f;
                g.DrawLine(sepPen, cx, cy, rect.Right - 12f, cy);
                cy += 5f;
            }
            else if (trimmed.Length > 0)
            {
                var lineSize = g.MeasureString(rawLine, bodyFont, (int)cw);
                float availH = Math.Max(1f, rect.Bottom - 8f - cy);
                float drawH = Math.Min(lineSize.Height, availH);
                g.DrawString(rawLine, bodyFont, bodyBrush, new GdiRectF(cx, cy, cw, drawH), titleFmt);
                cy += drawH + 2f;
            }
        }
    }

    private void ExportDrawTodoCard(Graphics g, CanvasElement item, GdiRectF rect, GdiSolidBrush? fillBrush, GdiPen? borderPen)
    {
        var statusLabel = string.IsNullOrWhiteSpace(item.TodoStatusLabel) ? "待处理" : item.TodoStatusLabel;
        var priorityLabel = string.IsNullOrWhiteSpace(item.TodoPriorityLabel) ? "普通" : item.TodoPriorityLabel;
        var (accentHex, softHex, dot) = TodoStatusColors(statusLabel);
        var (prioFg, prioBg) = TodoPriorityColors(priorityLabel);

        using var cardPath = RoundedRectPath(rect, 12f);
        var state = g.Save();
        g.SetClip(cardPath, CombineMode.Intersect);
        if (fillBrush != null) g.FillPath(fillBrush, cardPath);
        using (var stripBrush = new GdiSolidBrush(HexToGdi(accentHex, GdiColor.MediumPurple)))
            g.FillRectangle(stripBrush, rect.X, rect.Y, 4f, rect.Height);
        g.Restore(state);
        if (borderPen != null) g.DrawPath(borderPen, cardPath);

        float cx = rect.X + 18f;
        float cy = rect.Y + 11f;
        float cw = Math.Max(20f, rect.Width - 32f);
        var family = string.IsNullOrWhiteSpace(item.FontFamily) ? "Microsoft YaHei UI" : item.FontFamily;

        using var badgeFont = new GdiFont(family, 11f, GdiFontStyle.Bold, GraphicsUnit.Pixel);
        string statusText = $"{dot} {statusLabel}";
        var sSize = g.MeasureString(statusText, badgeFont);
        var sRect = new GdiRectF(cx, cy, sSize.Width + 10f, 20f);
        using (var sp = RoundedRectPath(sRect, 6f))
        using (var sb = new GdiSolidBrush(HexToGdi(softHex, GdiColor.Lavender)))
        using (var sf = new GdiSolidBrush(HexToGdi(accentHex, GdiColor.MediumPurple)))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.FillPath(sb, sp);
            g.DrawString(statusText, badgeFont, sf, sRect, fmt);
        }

        var pSize = g.MeasureString(priorityLabel, badgeFont);
        var pRect = new GdiRectF(sRect.Right + 6f, cy, pSize.Width + 10f, 20f);
        using (var pp = RoundedRectPath(pRect, 6f))
        using (var pb = new GdiSolidBrush(HexToGdi(prioBg, GdiColor.WhiteSmoke)))
        using (var pf = new GdiSolidBrush(HexToGdi(prioFg, GdiColor.DimGray)))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.FillPath(pb, pp);
            g.DrawString(priorityLabel, badgeFont, pf, pRect, fmt);
        }

        cy += 27f;
        var baseSize = (float)EffectiveFontSize(item);
        using var titleFont = new GdiFont(family, Math.Max(13f, baseSize + 2f), GdiFontStyle.Bold, GraphicsUnit.Pixel);
        using var titleBrush = new GdiSolidBrush(GdiColor.FromArgb(0x18, 0x18, 0x1B));
        string title = string.IsNullOrWhiteSpace(item.TodoTitle) ? "（无标题待办）" : item.TodoTitle;
        var titleMeasured = g.MeasureString(title, titleFont, (int)cw);
        float titleH = Math.Min(titleMeasured.Height, (baseSize + 2f) * 2.9f);
        using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter })
            g.DrawString(title, titleFont, titleBrush, new GdiRectF(cx, cy, cw, titleH), fmt);

        if (!string.IsNullOrWhiteSpace(item.Text))
        {
            cy += titleH + 6f;
            using (var divPen = new GdiPen(GdiColor.FromArgb(0xEF, 0xEF, 0xF5), 1f))
                g.DrawLine(divPen, cx, cy, cx + cw, cy);
            cy += 7f;
            float remainH = rect.Bottom - 11f - cy;
            if (remainH > 10f)
            {
                using var bodyFont = new GdiFont(family, baseSize, item.Bold ? GdiFontStyle.Bold : GdiFontStyle.Regular, GraphicsUnit.Pixel);
                using var bodyBrush = new GdiSolidBrush(HexToGdi(EffectiveTextHex(item), GdiColor.FromArgb(0x52, 0x52, 0x5B)));
                using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
                g.DrawString(item.Text, bodyFont, bodyBrush, new GdiRectF(cx, cy, cw, remainH), fmt);
            }
        }
    }

    private void ExportDrawContainer(Graphics g, CanvasElement item, GdiRectF rect, GdiSolidBrush? fillBrush, GdiPen? borderPen)
    {
        var def = ResolveContainer(item);
        const float radius = 0f;
        var family = string.IsNullOrWhiteSpace(item.FontFamily) ? "Microsoft YaHei UI" : item.FontFamily;
        var title = string.IsNullOrWhiteSpace(item.Text) ? def.DefaultTitle : item.Text;
        var fontSize = Math.Min((float)EffectiveFontSize(item), 14f);
        bool isCork = def.Key == "corkboard";

        using var titleFont = new GdiFont(family, fontSize, GdiFontStyle.Bold, GraphicsUnit.Pixel);
        using var smallFont = new GdiFont(family, 11.5f, GdiFontStyle.Regular, GraphicsUnit.Pixel);
        using var linePen = new GdiPen(GdiColor.FromArgb(0xE4, 0xE6, 0xF0), 1f);

        // 容器外侧左上角悬浮标题胶囊
        var sz = g.MeasureString(title, titleFont);
        var pillRect = new GdiRectF(rect.X, rect.Y - 30f, sz.Width + 24f, 24f);
        using (var pp = RoundedRectPath(pillRect, 7f))
        using (var pb = new GdiSolidBrush(isCork ? GdiColor.FromArgb(0xF7, 0xEC, 0xD8) : GdiColor.FromArgb(0xF2, 0xEF, 0xFD)))
        using (var ppen = new GdiPen(isCork ? GdiColor.FromArgb(0xE5, 0xCE, 0xA6) : GdiColor.FromArgb(0xDD, 0xD6, 0xF7), 1f))
        using (var dotB = new GdiSolidBrush(isCork ? GdiColor.FromArgb(0xC9, 0x96, 0x4C) : GdiColor.FromArgb(0x7B, 0x5F, 0xE7)))
        using (var pf = new GdiSolidBrush(isCork ? GdiColor.FromArgb(0x6E, 0x4E, 0x1F) : GdiColor.FromArgb(0x5B, 0x3F, 0xD6)))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
        {
            g.FillPath(pb, pp);
            g.DrawPath(ppen, pp);
            g.FillEllipse(dotB, pillRect.X + 8f, pillRect.Y + 9f, 6f, 6f);
            g.DrawString(title, titleFont, pf, new GdiRectF(pillRect.X + 18f, pillRect.Y, pillRect.Width - 20f, pillRect.Height), fmt);
        }

        using var cardPath = RoundedRectPath(rect, radius);
        var state = g.Save();
        g.SetClip(cardPath, CombineMode.Intersect);
        if (fillBrush != null) g.FillPath(fillBrush, cardPath);

        switch (def.Key)
        {
            case "proto_web":
            {
                using var barBg = new GdiSolidBrush(GdiColor.FromArgb(0xF3, 0xF4, 0xF9));
                g.FillRectangle(barBg, rect.X, rect.Y, rect.Width, 36f);
                g.DrawLine(linePen, rect.X, rect.Y + 36f, rect.Right, rect.Y + 36f);
                GdiColor[] dots = [GdiColor.FromArgb(0xF8, 0x71, 0x71), GdiColor.FromArgb(0xFB, 0xBF, 0x24), GdiColor.FromArgb(0x34, 0xD3, 0x99)];
                for (int i = 0; i < 3; i++)
                {
                    using var db = new GdiSolidBrush(dots[i]);
                    g.FillEllipse(db, rect.X + 14 + i * 15, rect.Y + 13.5f, 9f, 9f);
                }
                break;
            }
            case "swimlane_h":
            {
                using var lBg = new GdiSolidBrush(GdiColor.FromArgb(0xFA, 0xF9, 0xFD));
                using var lFg = new GdiSolidBrush(GdiColor.FromArgb(0x5A, 0x60, 0x75));
                float bodyH = rect.Height / 3f;
                g.FillRectangle(lBg, rect.X, rect.Y, 56f, rect.Height);
                g.DrawLine(linePen, rect.X + 56f, rect.Y, rect.X + 56f, rect.Bottom);
                using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                for (int r = 0; r < 3; r++)
                {
                    float y = rect.Y + r * bodyH;
                    if (r > 0) g.DrawLine(linePen, rect.X, y, rect.Right, y);
                    g.DrawString($"泳道 {r + 1}", smallFont, lFg, new GdiRectF(rect.X, y, 56f, bodyH), fmt);
                }
                break;
            }
            case "swimlane_v":
            {
                using var lBg = new GdiSolidBrush(GdiColor.FromArgb(0xFA, 0xF9, 0xFD));
                using var lFg = new GdiSolidBrush(GdiColor.FromArgb(0x5A, 0x60, 0x75));
                g.FillRectangle(lBg, rect.X, rect.Y, rect.Width, 32f);
                g.DrawLine(linePen, rect.X, rect.Y + 32f, rect.Right, rect.Y + 32f);
                float colW = rect.Width / 3f;
                using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                for (int c = 0; c < 3; c++)
                {
                    float x = rect.X + c * colW;
                    if (c > 0) g.DrawLine(linePen, x, rect.Y, x, rect.Bottom);
                    g.DrawString($"泳道 {c + 1}", smallFont, lFg, new GdiRectF(x, rect.Y, colW, 32f), fmt);
                }
                break;
            }
            case "quadrant":
            {
                using var axisPen = new GdiPen(GdiColor.FromArgb(0xC7, 0xBD, 0xF4), 1.5f);
                float bx = rect.X + 16, by = rect.Y + 14, bw = rect.Width - 32, bh = rect.Height - 28;
                g.DrawLine(axisPen, bx + bw / 2, by, bx + bw / 2, by + bh);
                g.DrawLine(axisPen, bx, by + bh / 2, bx + bw, by + bh / 2);
                break;
            }
            case "matrix_2x2":
            {
                float bx = rect.X + 12, by = rect.Y + 12, cw = (rect.Width - 32) / 2f, ch = (rect.Height - 32) / 2f;
                string[] bgs = ["#F2EFFD", "#EDF6FF", "#EAF9F1", "#FFF6E5"];
                using var lf = new GdiSolidBrush(GdiColor.FromArgb(0x5A, 0x60, 0x75));
                for (int i = 0; i < 4; i++)
                {
                    var cr = new GdiRectF(bx + (i % 2) * (cw + 8), by + (i / 2) * (ch + 8), cw, ch);
                    using var cp = RoundedRectPath(cr, 8f);
                    using var cb = new GdiSolidBrush(HexToGdi(bgs[i], GdiColor.WhiteSmoke));
                    g.FillPath(cb, cp);
                    g.DrawString($"象限 {i + 1}", smallFont, lf, cr.X + 10, cr.Y + 7);
                }
                break;
            }
        }
        g.Restore(state);
        if (borderPen != null) g.DrawPath(borderPen, cardPath);
    }

    private string BuildAnimatedHtml(List<CanvasElement> nodes, string title)
    {
        static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        static string Esc(string s) => WebUtility.HtmlEncode(s);

        const double pad = 64;
        double minX = nodes.Min(n => n.X) - pad;
        double minY = nodes.Min(n => n.Y) - pad;
        double maxX = nodes.Max(n => n.X + n.Width) + pad;
        double maxY = nodes.Max(n => n.Y + n.Height) + pad;
        double worldW = Math.Max(200, maxX - minX);
        double worldH = Math.Max(200, maxY - minY);

        var defs = new StringBuilder();
        var linksSvg = new StringBuilder();
        var nodesSvg = new StringBuilder();

        int linkIdx = 0;
        foreach (var link in _items.Values)
        {
            if (link.Kind != ElementKind.Arrow) continue;
            if (link.From == null || link.To == null ||
                !_items.TryGetValue(link.From, out var a) || !_items.TryGetValue(link.To, out var b)) continue;
            var dx = b.X - a.X + (b.Width - a.Width) / 2;
            var dy = b.Y - a.Y + (b.Height - a.Height) / 2;
            if (Math.Abs(dx) <= (a.Width + b.Width) / 2 && Math.Abs(dy) <= (a.Height + b.Height) / 2) continue;

            var start = Edge(a, dx, dy);
            var end = Edge(b, -dx, -dy);
            double px = start.X - minX, py = start.Y - minY;
            double qx = end.X - minX, qy = end.Y - minY;

            bool hasReverse = _items.Values.Any(o => o.Kind == ElementKind.Arrow && o.From == link.To && o.To == link.From);
            if (hasReverse)
            {
                var rlen = double.Hypot(qx - px, qy - py);
                if (rlen > 1)
                {
                    double ox = -(qy - py) / rlen * 9;
                    double oy = (qx - px) / rlen * 9;
                    px += ox; py += oy;
                    qx += ox; qy += oy;
                }
            }

            var color = EffectiveArrowHex(link);
            double sw = link.StrokeWidth ?? 2;
            var angle = Math.Atan2(qy - py, qx - px);
            double wingLen = 10 + sw;
            double len = double.Hypot(qx - px, qy - py);
            int id = ++linkIdx;

            if (link.Animated)
            {
                if (!link.Dashed)
                {
                    linksSvg.AppendLine($"<line x1=\"{F(px)}\" y1=\"{F(py)}\" x2=\"{F(qx)}\" y2=\"{F(qy)}\" stroke=\"{color}\" stroke-width=\"{F(sw)}\" opacity=\"0.22\" />");
                }
                linksSvg.AppendLine($"<line x1=\"{F(px)}\" y1=\"{F(py)}\" x2=\"{F(qx)}\" y2=\"{F(qy)}\" stroke=\"{color}\" stroke-width=\"{F(sw)}\" opacity=\"0.55\" stroke-dasharray=\"6 6\" stroke-linecap=\"round\" class=\"flow-dash\" />");

                if (len >= 24)
                {
                    string glowId = $"glow-{id}";
                    defs.AppendLine($"""
                        <radialGradient id="{glowId}">
                          <stop offset="0%" stop-color="{color}" stop-opacity="0.72" />
                          <stop offset="100%" stop-color="{color}" stop-opacity="0" />
                        </radialGradient>
                        """);

                    string fwdPath = $"M{F(px)},{F(py)} L{F(qx)},{F(qy)}";
                    string revPath = $"M{F(qx)},{F(qy)} L{F(px)},{F(py)}";
                    int count = Math.Clamp((int)(len / 140), 1, 3);
                    double dur = Math.Clamp(len / 155, 1.1, 3.2);
                    double haloR = (sw * 5 + 8) / 2;
                    double coreR = (sw * 1.6 + 4) / 2;

                    for (int i = 0; i < count; i++)
                    {
                        bool rev = link.Bidirectional && i % 2 == 1;
                        string motionPath = rev ? revPath : fwdPath;
                        double begin = -(dur * i / count);
                        linksSvg.AppendLine($"""
                            <g opacity="0">
                              <circle r="{F(haloR)}" fill="url(#{glowId})" />
                              <circle r="{F(coreR)}" fill="#FFFFFF" stroke="{color}" stroke-width="1.5" />
                              <animateMotion dur="{F(dur)}s" begin="{F(begin)}s" repeatCount="indefinite" path="{motionPath}" />
                              <animate attributeName="opacity" values="0;1;1;0" keyTimes="0;0.12;0.88;1" dur="{F(dur)}s" begin="{F(begin)}s" repeatCount="indefinite" />
                            </g>
                            """);
                    }
                }
            }
            else
            {
                string dash = link.Dashed ? " stroke-dasharray=\"6 4\"" : "";
                linksSvg.AppendLine($"<line x1=\"{F(px)}\" y1=\"{F(py)}\" x2=\"{F(qx)}\" y2=\"{F(qy)}\" stroke=\"{color}\" stroke-width=\"{F(sw)}\"{dash} />");
            }

            string ArrowHead(double tx, double ty, double dir)
            {
                double x2 = tx - wingLen * Math.Cos(dir - 0.45), y2 = ty - wingLen * Math.Sin(dir - 0.45);
                double x3 = tx - wingLen * Math.Cos(dir + 0.45), y3 = ty - wingLen * Math.Sin(dir + 0.45);
                return $"<polygon points=\"{F(tx)},{F(ty)} {F(x2)},{F(y2)} {F(x3)},{F(y3)}\" fill=\"{color}\" />";
            }

            linksSvg.AppendLine(ArrowHead(qx, qy, angle));
            if (link.Bidirectional) linksSvg.AppendLine(ArrowHead(px, py, angle + Math.PI));

            if (!string.IsNullOrWhiteSpace(link.Text))
            {
                double mx = (px + qx) / 2;
                double my = (py + qy) / 2;
                linksSvg.AppendLine($"""
                    <foreignObject x="{F(mx - 95)}" y="{F(my - 22)}" width="190" height="44" style="overflow:visible">
                      <div xmlns="http://www.w3.org/1999/xhtml" style="width:100%;height:100%;display:flex;align-items:center;justify-content:center;pointer-events:none;">
                        <span style="background:#FCFCFE;border:1px solid #E2E4EC;border-radius:6px;padding:2px 8px;font-size:12px;color:{color};white-space:pre-wrap;text-align:center;line-height:1.35;">{Esc(link.Text)}</span>
                      </div>
                    </foreignObject>
                    """);
            }
        }

        foreach (var item in nodes)
        {
            double nx = item.X - minX, ny = item.Y - minY, nw = item.Width, nh = item.Height;
            bool shape = IsShape(item.Kind);
            var shapeDef = shape ? CanvasShapes.Resolve(item) : null;
            var fillHex = EffectiveFillHex(item);
            bool hasFill = item.Kind != ElementKind.Text &&
                !(shapeDef?.IsOpenStroke ?? false) &&
                !string.Equals(fillHex, TransparentHex, StringComparison.OrdinalIgnoreCase);
            var borderHex = EffectiveBorderHex(item);
            bool hasBorder = !string.Equals(borderHex, TransparentHex, StringComparison.OrdinalIgnoreCase);
            string fillAttr = hasFill ? fillHex : "none";
            string strokeAttr = hasBorder ? borderHex : "none";
            string strokeW = F(EffectiveNodeStrokeWidth(item));

            if (item.Kind == ElementKind.Image)
            {
                var imgPath = ResolveCanvasImagePath(item.ImagePath);
                if (imgPath != null)
                {
                    var b64 = Convert.ToBase64String(File.ReadAllBytes(imgPath));
                    var clipId = $"img-clip-{item.Id}";
                    defs.AppendLine($"<clipPath id=\"{clipId}\"><rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"8\" ry=\"8\" /></clipPath>");
                    nodesSvg.AppendLine($"<image href=\"data:image/png;base64,{b64}\" x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" preserveAspectRatio=\"none\" clip-path=\"url(#{clipId})\" />");
                }
                if (hasBorder)
                    nodesSvg.AppendLine($"<rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"8\" ry=\"8\" fill=\"none\" stroke=\"{strokeAttr}\" stroke-width=\"{strokeW}\" />");
                continue;
            }
            if (item.Kind == ElementKind.Todo)
            {
                var statusLabel = string.IsNullOrWhiteSpace(item.TodoStatusLabel) ? "待处理" : item.TodoStatusLabel;
                var priorityLabel = string.IsNullOrWhiteSpace(item.TodoPriorityLabel) ? "普通" : item.TodoPriorityLabel;
                var (accentHex, softHex, dot) = TodoStatusColors(statusLabel);
                var (prioFg, prioBg) = TodoPriorityColors(priorityLabel);
                var titleText = Esc(string.IsNullOrWhiteSpace(item.TodoTitle) ? "（无标题待办）" : item.TodoTitle);
                var bodyHtml = string.IsNullOrWhiteSpace(item.Text)
                    ? ""
                    : $"<div style=\"height:1px;background:#EFEFF5;margin:6px 0;\"></div><div style=\"font-size:{F(EffectiveFontSize(item))}px;color:{EffectiveTextHex(item)};line-height:1.5;white-space:pre-wrap;word-break:break-word;overflow:hidden;\">{Esc(item.Text)}</div>";
                var bgCss = hasFill ? fillHex : "transparent";
                var bdCss = hasBorder ? $"{strokeW}px solid {borderHex}" : "none";
                nodesSvg.AppendLine($"""
                    <foreignObject x="{F(nx)}" y="{F(ny)}" width="{F(nw)}" height="{F(nh)}">
                      <div xmlns="http://www.w3.org/1999/xhtml" style="box-sizing:border-box;width:100%;height:100%;background:{bgCss};border:{bdCss};border-radius:12px;overflow:hidden;display:flex;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;">
                        <div style="width:4px;flex-shrink:0;background:{accentHex};"></div>
                        <div style="flex:1;padding:11px 14px;display:flex;flex-direction:column;overflow:hidden;">
                          <div style="display:flex;gap:6px;margin-bottom:6px;">
                            <span style="background:{softHex};color:{accentHex};font-size:11px;font-weight:600;padding:2px 7px;border-radius:6px;">{dot} {Esc(statusLabel)}</span>
                            <span style="background:{prioBg};color:{prioFg};font-size:11px;font-weight:500;padding:2px 7px;border-radius:6px;">{Esc(priorityLabel)}</span>
                          </div>
                          <div style="font-size:{F(Math.Max(13, EffectiveFontSize(item) + 2))}px;font-weight:600;color:#18181B;line-height:1.35;word-break:break-word;">{titleText}</div>
                          {bodyHtml}
                        </div>
                      </div>
                    </foreignObject>
                    """);
                continue;
            }
            if (item.Kind == ElementKind.Container)
            {
                var def = ResolveContainer(item);
                const double rad = 0;
                var titleText = Esc(string.IsNullOrWhiteSpace(item.Text) ? def.DefaultTitle : item.Text);
                var bgCss = hasFill ? fillHex : "transparent";
                var bdCss = hasBorder ? $"{strokeW}px solid {borderHex}" : "none";
                string? ratioBadge = def.Key switch
                {
                    "ratio_16_9" => "16:9",
                    "ratio_4_3" => "4:3",
                    "ratio_1_1" => "1:1",
                    "ratio_a4" => "A4",
                    _ => null
                };
                bool isCork = def.Key == "corkboard";
                string badgeHtml = ratioBadge == null
                    ? ""
                    : $"<span style=\"background:#FFFFFF;color:#7B5FE7;font-size:10px;font-weight:600;padding:0 5px 1px;border-radius:4px;\">{ratioBadge}</span>";
                string innerHtml = def.Key switch
                {
                    "proto_web" => $"<div style=\"height:36px;background:#F3F4F9;border-bottom:1px solid #E4E6F0;display:flex;align-items:center;padding:0 14px;gap:6px;\"><span style=\"width:9px;height:9px;border-radius:50%;background:#F87171;\"></span><span style=\"width:9px;height:9px;border-radius:50%;background:#FBBF24;\"></span><span style=\"width:9px;height:9px;border-radius:50%;background:#34D399;\"></span><span style=\"margin:0 48px 0 16px;height:20px;background:#fff;border:1px solid #E4E6F0;border-radius:7px;flex:1;\"></span></div>",
                    "swimlane_h" => $"<div style=\"display:flex;flex-direction:column;height:100%;\"><div style=\"flex:1;display:flex;border-bottom:1px solid #E4E6F0;\"><div style=\"width:56px;background:#FAF9FD;border-right:1px solid #E4E6F0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#5A6075;\">泳道 1</div></div><div style=\"flex:1;display:flex;border-bottom:1px solid #E4E6F0;\"><div style=\"width:56px;background:#FAF9FD;border-right:1px solid #E4E6F0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#5A6075;\">泳道 2</div></div><div style=\"flex:1;display:flex;\"><div style=\"width:56px;background:#FAF9FD;border-right:1px solid #E4E6F0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#5A6075;\">泳道 3</div></div></div>",
                    "swimlane_v" => $"<div style=\"display:flex;height:100%;\"><div style=\"flex:1;border-right:1px solid #E4E6F0;\"><div style=\"height:32px;background:#FAF9FD;border-bottom:1px solid #E4E6F0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#5A6075;\">泳道 1</div></div><div style=\"flex:1;border-right:1px solid #E4E6F0;\"><div style=\"height:32px;background:#FAF9FD;border-bottom:1px solid #E4E6F0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#5A6075;\">泳道 2</div></div><div style=\"flex:1;\"><div style=\"height:32px;background:#FAF9FD;border-bottom:1px solid #E4E6F0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#5A6075;\">泳道 3</div></div></div>",
                    "quadrant" => $"<div style=\"height:100%;padding:14px 16px;display:grid;grid-template-columns:1fr 1fr;grid-template-rows:1fr 1fr;box-sizing:border-box;\"><div style=\"padding:6px;font-size:11px;color:#8B92A6;\">重要且紧急</div><div style=\"padding:6px;border-left:1.5px solid #C7BDF4;font-size:11px;color:#8B92A6;text-align:right;\">重要不紧急</div><div style=\"padding:6px;border-top:1.5px solid #C7BDF4;font-size:11px;color:#8B92A6;display:flex;align-items:flex-end;\">不重要但紧急</div><div style=\"padding:6px;border-left:1.5px solid #C7BDF4;border-top:1.5px solid #C7BDF4;font-size:11px;color:#8B92A6;display:flex;align-items:flex-end;justify-content:flex-end;\">不重要不紧急</div></div>",
                    "matrix_2x2" => $"<div style=\"height:100%;padding:12px;display:grid;grid-template-columns:1fr 1fr;grid-template-rows:1fr 1fr;gap:8px;box-sizing:border-box;\"><div style=\"background:#F2EFFD;border-radius:8px;padding:7px 10px;font-size:12px;font-weight:600;color:#5A6075;\">象限 1</div><div style=\"background:#EDF6FF;border-radius:8px;padding:7px 10px;font-size:12px;font-weight:600;color:#5A6075;\">象限 2</div><div style=\"background:#EAF9F1;border-radius:8px;padding:7px 10px;font-size:12px;font-weight:600;color:#5A6075;\">象限 3</div><div style=\"background:#FFF6E5;border-radius:8px;padding:7px 10px;font-size:12px;font-weight:600;color:#5A6075;\">象限 4</div></div>",
                    "proto_phone" => $"<div style=\"height:100%;display:flex;flex-direction:column;align-items:center;justify-content:space-between;padding:10px 0;\"><div style=\"width:72px;height:6px;border-radius:3px;background:#D8DCE8;\"></div><div style=\"width:88px;height:4px;border-radius:2px;background:#D8DCE8;\"></div></div>",
                    "proto_pad" => $"<div style=\"height:100%;display:flex;flex-direction:column;align-items:center;justify-content:space-between;padding:10px 0;\"><div style=\"width:7px;height:7px;border-radius:50%;background:#D2D7E5;\"></div><div style=\"width:104px;height:4px;border-radius:2px;background:#D8DCE8;\"></div></div>",
                    _ => ""
                };
                nodesSvg.AppendLine($"""
                    <foreignObject x="{F(nx)}" y="{F(ny - 34)}" width="{F(nw)}" height="32" style="overflow:visible">
                      <div xmlns="http://www.w3.org/1999/xhtml" style="display:flex;align-items:center;height:100%;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;">
                        <span style="display:inline-flex;align-items:center;gap:6px;background:{(isCork ? "#F7ECD8" : "#F2EFFD")};border:1px solid {(isCork ? "#E5CEA6" : "#DDD6F7")};color:{(isCork ? "#6E4E1F" : "#5B3FD6")};font-size:{F(Math.Min(EffectiveFontSize(item), 14))}px;font-weight:600;padding:3px 9px 4px;border-radius:7px;">
                          <span style="width:6px;height:6px;border-radius:50%;background:{(isCork ? "#C9964C" : "#7B5FE7")};"></span>{titleText}{badgeHtml}
                        </span>
                      </div>
                    </foreignObject>
                    <foreignObject x="{F(nx)}" y="{F(ny)}" width="{F(nw)}" height="{F(nh)}">
                      <div xmlns="http://www.w3.org/1999/xhtml" style="box-sizing:border-box;width:100%;height:100%;background:{bgCss};border:{bdCss};border-radius:{F(rad)}px;overflow:hidden;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;">{innerHtml}</div>
                    </foreignObject>
                    """);
                continue;
            }
            if (item.Kind == ElementKind.Ddd)
            {
                var def = ResolveDdd(item);
                var (dddTitle, bodyLines) = ParseDddText(item.Text, def.Label);
                var bgCss = hasFill ? fillHex : "transparent";
                var bdCss = hasBorder ? $"{strokeW}px solid {borderHex}" : "none";
                var family = string.IsNullOrWhiteSpace(item.FontFamily)
                    ? "'Microsoft YaHei UI','Segoe UI',sans-serif"
                    : $"'{Esc(item.FontFamily)}','Microsoft YaHei UI',sans-serif";
                var baseSize = EffectiveFontSize(item);
                var bodySize = Math.Max(11, baseSize - 1.5);
                var bodyWeight = item.Bold ? "700" : "400";
                var textColor = EffectiveTextHex(item);
                var hAlign = EffectiveTextAlign(item) switch
                {
                    TextAlignment.Center => "center",
                    TextAlignment.Right => "right",
                    _ => "left"
                };
                var bodySb = new StringBuilder();
                foreach (var rawLine in bodyLines)
                {
                    var trimmed = rawLine.Trim();
                    if (trimmed is "---" or "———")
                        bodySb.Append("<div style=\"height:1px;background:#ECEEF5;margin:4px 0;\"></div>");
                    else if (trimmed.Length > 0)
                    {
                        int cIdx = rawLine.IndexOf("//", StringComparison.Ordinal);
                        string lineHtml = cIdx >= 0
                            ? $"{Esc(rawLine[..cIdx].TrimEnd())}<span style=\"color:#7A8196;font-weight:400;\">&nbsp;&nbsp;{Esc(rawLine[cIdx..])}</span>"
                            : Esc(rawLine);
                        bodySb.Append($"<div style=\"font-size:{F(bodySize)}px;font-weight:{bodyWeight};color:{textColor};line-height:1.45;text-align:{hAlign};white-space:pre-wrap;word-break:break-word;\">{lineHtml}</div>");
                    }
                }
                if (def.IsArray)
                {
                    nodesSvg.AppendLine($"<rect x=\"{F(nx + 5)}\" y=\"{F(ny + 5)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"10\" ry=\"10\" fill=\"{def.HeaderBgHex}\" stroke=\"{def.BorderHex}\" stroke-width=\"1\" opacity=\"0.72\" />");
                }
                nodesSvg.AppendLine($"""
                    <foreignObject x="{F(nx)}" y="{F(ny)}" width="{F(nw)}" height="{F(nh)}">
                      <div xmlns="http://www.w3.org/1999/xhtml" style="box-sizing:border-box;width:100%;height:100%;background:{bgCss};border:{bdCss};border-radius:10px;overflow:hidden;display:flex;flex-direction:column;font-family:{family};">
                        <div style="background:{def.HeaderBgHex};border-bottom:1px solid {def.DividerHex};padding:8px 12px;display:flex;flex-direction:column;gap:5px;">
                          <div><span style="display:inline-block;background:{def.BadgeBgHex};color:{def.AccentHex};font-size:11px;font-weight:600;padding:2px 7px;border-radius:6px;">{Esc(def.BadgeGlyph)}&nbsp;&nbsp;{Esc(def.BadgeText)}</span></div>
                          <div style="font-size:{F(Math.Max(13, baseSize + 1))}px;font-weight:600;color:#18181B;text-align:{hAlign};word-break:break-word;">{Esc(dddTitle)}</div>
                        </div>
                        <div style="flex:1;padding:8px 12px 10px;display:flex;flex-direction:column;gap:3px;overflow:hidden;">
                          {bodySb}
                        </div>
                      </div>
                    </foreignObject>
                    """);
                continue;
            }
            if (shape)
            {
                var d = CanvasShapes.BuildSvgPath(shapeDef!.Key, nx, ny, nw, nh);
                nodesSvg.AppendLine($"<path d=\"{d}\" fill=\"{fillAttr}\" stroke=\"{strokeAttr}\" stroke-width=\"{strokeW}\" stroke-linejoin=\"round\" stroke-linecap=\"round\" />");
            }
            else if (item.Kind == ElementKind.Note)
            {
                nodesSvg.AppendLine($"<rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"10\" ry=\"10\" fill=\"{fillAttr}\" stroke=\"{strokeAttr}\" stroke-width=\"{strokeW}\" />");
            }

            if (!string.IsNullOrEmpty(item.Text))
            {
                var p = shape
                    ? CanvasShapes.TextPadding(shapeDef!.Key, nw, nh)
                    : new Thickness(item.Kind == ElementKind.Text ? 6 : 12);
                var family = string.IsNullOrWhiteSpace(item.FontFamily)
                    ? "'Microsoft YaHei UI', 'Segoe UI', sans-serif"
                    : $"'{Esc(item.FontFamily)}', 'Microsoft YaHei UI', sans-serif";
                var textColor = EffectiveTextHex(item);
                var fontSize = EffectiveFontSize(item);
                var fontWeight = item.Bold ? "700" : "400";
                var hAlign = EffectiveTextAlign(item) switch
                {
                    TextAlignment.Center => "center",
                    TextAlignment.Right => "right",
                    _ => "left"
                };
                var vAlign = EffectiveVerticalAlign(item) switch
                {
                    VerticalAlignment.Center => "center",
                    VerticalAlignment.Bottom => "flex-end",
                    _ => "flex-start"
                };

                nodesSvg.AppendLine($"""
                    <foreignObject x="{F(nx)}" y="{F(ny)}" width="{F(nw)}" height="{F(nh)}">
                      <div xmlns="http://www.w3.org/1999/xhtml" style="box-sizing:border-box;width:100%;height:100%;padding:{F(p.Top)}px {F(p.Right)}px {F(p.Bottom)}px {F(p.Left)}px;display:flex;flex-direction:column;justify-content:{vAlign};overflow:hidden;font-family:{family};font-size:{F(fontSize)}px;font-weight:{fontWeight};color:{textColor};text-align:{hAlign};line-height:1.4;white-space:pre-wrap;word-break:break-word;">{Esc(item.Text)}</div>
                    </foreignObject>
                    """);
            }
        }

        var safeTitle = Esc(string.IsNullOrWhiteSpace(title) ? "无限画布" : title);
        return $$"""
            <!DOCTYPE html>
            <html lang="zh-CN">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <title>{{safeTitle}} - MyWorkTodos</title>
              <style>
                * { box-sizing: border-box; margin: 0; padding: 0; }
                html, body { width: 100%; height: 100%; overflow: hidden; background: #FCFCFE; font-family: 'Microsoft YaHei UI', 'Segoe UI', sans-serif; }
                #stage { width: 100%; height: 100%; cursor: grab; display: block; }
                #stage.dragging { cursor: grabbing; }
                .flow-dash { animation: flowDash 0.85s linear infinite; }
                @keyframes flowDash { from { stroke-dashoffset: 12; } to { stroke-dashoffset: 0; } }
                .toolbar {
                  position: fixed; right: 18px; bottom: 18px; display: flex; align-items: center; gap: 4px;
                  background: rgba(255,255,255,0.95); border: 1px solid #E5E7F0; border-radius: 12px;
                  padding: 4px; box-shadow: 0 4px 16px rgba(24,28,48,0.08); user-select: none;
                }
                .toolbar button {
                  border: none; background: transparent; color: #252634; font-size: 14px;
                  height: 32px; min-width: 34px; padding: 0 8px; border-radius: 8px; cursor: pointer;
                }
                .toolbar button:hover { background: #F2F0FC; color: #7959E4; }
              </style>
            </head>
            <body>
              <svg id="stage" xmlns="http://www.w3.org/2000/svg">
                <defs>
                  <pattern id="dotGrid" width="24" height="24" patternUnits="userSpaceOnUse">
                    <circle cx="12" cy="12" r="1" fill="#DADAE6" />
                  </pattern>
                  {{defs}}
                </defs>
                <g id="viewport">
                  <rect x="-10000" y="-10000" width="20000" height="20000" fill="url(#dotGrid)" />
                  {{linksSvg}}
                  {{nodesSvg}}
                </g>
              </svg>
              <div class="toolbar">
                <button id="zoomOut" title="缩小">−</button>
                <button id="zoomPct" title="恢复 100%">100%</button>
                <button id="zoomIn" title="放大">+</button>
                <button id="zoomFit" title="适应窗口">适应</button>
              </div>
              <script>
                const stage = document.getElementById('stage');
                const vp = document.getElementById('viewport');
                const pct = document.getElementById('zoomPct');
                const contentW = {{F(worldW)}}, contentH = {{F(worldH)}};
                let tx = 0, ty = 0, zoom = 1, dragging = false, sx = 0, sy = 0, stx = 0, sty = 0;

                function apply() {
                  vp.setAttribute('transform', `translate(${tx},${ty}) scale(${zoom})`);
                  pct.textContent = Math.round(zoom * 100) + '%';
                }
                function fit() {
                  const w = window.innerWidth, h = window.innerHeight;
                  zoom = Math.min(2, Math.max(0.15, Math.min((w - 48) / contentW, (h - 48) / contentH)));
                  tx = (w - contentW * zoom) / 2;
                  ty = (h - contentH * zoom) / 2;
                  apply();
                }
                function zoomAt(cx, cy, next) {
                  next = Math.min(4, Math.max(0.15, next));
                  const wx = (cx - tx) / zoom, wy = (cy - ty) / zoom;
                  zoom = next;
                  tx = cx - wx * zoom;
                  ty = cy - wy * zoom;
                  apply();
                }
                stage.addEventListener('wheel', e => {
                  e.preventDefault();
                  zoomAt(e.clientX, e.clientY, zoom * (e.deltaY < 0 ? 1.12 : 1 / 1.12));
                }, { passive: false });
                stage.addEventListener('pointerdown', e => {
                  if (e.button !== 0 && e.button !== 1) return;
                  dragging = true; sx = e.clientX; sy = e.clientY; stx = tx; sty = ty;
                  stage.classList.add('dragging');
                  stage.setPointerCapture(e.pointerId);
                });
                stage.addEventListener('pointermove', e => {
                  if (!dragging) return;
                  tx = stx + (e.clientX - sx);
                  ty = sty + (e.clientY - sy);
                  apply();
                });
                stage.addEventListener('pointerup', () => { dragging = false; stage.classList.remove('dragging'); });
                stage.addEventListener('pointercancel', () => { dragging = false; stage.classList.remove('dragging'); });
                document.getElementById('zoomIn').onclick = () => zoomAt(window.innerWidth / 2, window.innerHeight / 2, zoom * 1.2);
                document.getElementById('zoomOut').onclick = () => zoomAt(window.innerWidth / 2, window.innerHeight / 2, zoom / 1.2);
                document.getElementById('zoomPct').onclick = () => zoomAt(window.innerWidth / 2, window.innerHeight / 2, 1);
                document.getElementById('zoomFit').onclick = fit;
                window.addEventListener('resize', fit);
                fit();
              </script>
            </body>
            </html>
            """;
    }
}
