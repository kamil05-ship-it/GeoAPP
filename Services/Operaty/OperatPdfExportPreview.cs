using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Podgląd wyniku eksportu PDF operatu — ten sam układ co <see cref="GeoAPP.Services.ProtocolDocumentExporter"/>
/// (A4, Courier ~9 pt, margines 40, max 70 linii/strona). Nie jest edytorem dokumentu.
/// </summary>
public static class OperatPdfExportPreview
{
    public const float PageWidth = 595f;
    public const float PageHeight = 842f;
    public const float MarginLeft = 40f;
    public const float MarginTop = 42f;
    public const float FontSize = 9f;
    public const float LineHeight = 11f;
    public const int MaxLinesPerPage = 70;
    public const int MaxCharsPerLine = 110;

    public sealed class Page
    {
        public required int PageIndex { get; init; }
        public required IReadOnlyList<string> Lines { get; init; }
        public required byte[] PngBytes { get; init; }
    }

    public static IReadOnlyList<string> PaginateExportLines(string plainText)
    {
        string[] raw = (plainText ?? "").Replace("\r\n", "\n").Split('\n');
        var lines = new List<string>(raw.Length);
        foreach (string line in raw)
            lines.Add(Truncate(line, MaxCharsPerLine));
        return lines;
    }

    public static IReadOnlyList<Page> RenderExportPages(string plainText, int maxPages = 20)
    {
        var all = PaginateExportLines(plainText);
        if (all.Count == 0)
            all = new[] { "(pusty operat)" };

        int pageCount = Math.Min(maxPages, Math.Max(1, (all.Count + MaxLinesPerPage - 1) / MaxLinesPerPage));
        var pages = new List<Page>(pageCount);
        for (int p = 0; p < pageCount; p++)
        {
            int start = p * MaxLinesPerPage;
            var slice = all.Skip(start).Take(MaxLinesPerPage).ToList();
            bool truncatedTail = p == pageCount - 1 && start + slice.Count < all.Count;
            if (truncatedTail && slice.Count > 0)
                slice[^1] = "…";
            else if (truncatedTail)
                slice.Add("…");

            pages.Add(new Page
            {
                PageIndex = p,
                Lines = slice,
                PngBytes = RenderPagePng(slice, p + 1, pageCount)
            });
        }
        return pages;
    }

    public static byte[] RenderPagePng(IReadOnlyList<string> lines, int pageNumber, int pageCount)
    {
        using var bmp = new SKBitmap((int)PageWidth, (int)PageHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.White);

        using var border = new SKPaint
        {
            Color = new SKColor(220, 220, 220),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1
        };
        canvas.DrawRect(0.5f, 0.5f, PageWidth - 1f, PageHeight - 1f, border);

        using var typeface = SKTypeface.FromFamilyName("Courier New", SKFontStyle.Normal)
                             ?? SKTypeface.Default;
        using var font = new SKFont(typeface, FontSize);
        using var footerFont = new SKFont(typeface, 8);
        using var textPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var footerPaint = new SKPaint { Color = new SKColor(120, 120, 120), IsAntialias = true };

        float y = MarginTop;
        foreach (string line in lines)
        {
            canvas.DrawText(
                SanitizeForPreview(line), MarginLeft, y,
                SKTextAlign.Left, font, textPaint);
            y += LineHeight;
        }

        canvas.DrawText(
            $"Podgląd eksportu PDF · strona {pageNumber}/{pageCount}",
            MarginLeft,
            PageHeight - 18,
            SKTextAlign.Left, footerFont, footerPaint);

        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90)
            ?? throw new InvalidOperationException("PNG encode failed");
        return data.ToArray();
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max];

    private static string SanitizeForPreview(string s)
    {
        // Podgląd UI — zachowaj czytelność PL; PDF eksport nadal ASCII-escapes.
        return s.Replace('\t', ' ');
    }
}
