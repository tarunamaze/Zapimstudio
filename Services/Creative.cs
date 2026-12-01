using SkiaSharp;

namespace Zapim.Marketing;

// Draws a finished 1080×1080 creative on the server: AI artwork (or the brand colour) with the headline, eyebrow, logo
// and website set as real text on top, so words are always spelled correctly. Used by Autopilot and "Premium creative".
public static class Creative
{
    private const int Size = 1080, Margin = 76;
    private static readonly Lazy<(SKTypeface Display, SKTypeface Label, SKTypeface Body)> Fonts = new(() =>
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fonts");
        SKTypeface Load(string file) => SKTypeface.FromFile(Path.Combine(dir, file)) ?? SKTypeface.Default;
        return (Load("PlusJakartaSans-ExtraBold.ttf"), Load("Inter-SemiBold.otf"), Load("Inter-Medium.otf"));
    });

    public static byte[] Compose(byte[]? artwork, byte[]? logo, string brandName, string brandColor, string website, string headline, string kicker)
    {
        var (display, label, body) = Fonts.Value;
        var brand = SKColor.TryParse(brandColor, out var c) ? c : new SKColor(0x00, 0x38, 0xC9);
        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        using var art = artwork is null ? null : SKBitmap.Decode(artwork);
        if (art is not null)
        {
            var k = Math.Max((float)Size / art.Width, (float)Size / art.Height);
            float w = art.Width * k, h = art.Height * k;
            using var paint = new SKPaint { IsAntialias = true };
            using var image = SKImage.FromBitmap(art);
            canvas.DrawImage(image, new SKRect((Size - w) / 2, (Size - h) / 2, (Size + w) / 2, (Size + h) / 2), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            // Keeps text readable on any picture: a light veil at the top for the logo, a deep brand-tinted fade below.
            Fill(canvas, new SKPoint(0, 0), new SKPoint(0, 300), [new SKColor(0, 0, 0, 110), new SKColor(0, 0, 0, 0)]);
            var deep = Darken(brand, 0.55f);
            Fill(canvas, new SKPoint(0, 380), new SKPoint(0, Size), [deep.WithAlpha(0), deep.WithAlpha(185), deep.WithAlpha(240)], [0, 0.45f, 1]);
        }
        else
        {
            canvas.Clear(brand);
            Fill(canvas, new SKPoint(0, 0), new SKPoint(Size, Size), [new SKColor(255, 255, 255, 24), new SKColor(0, 0, 0, 95)]);
            using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = new SKColor(255, 255, 255, 34) };
            for (var r = 170; r < 560; r += 60) canvas.DrawCircle(980, 260, r, ring);
        }

        // Logo on a white chip so any logo colour stays visible; the brand name when no logo is uploaded.
        using var logoBitmap = logo is null ? null : SKBitmap.Decode(logo);
        using var chip = new SKPaint { IsAntialias = true, Color = SKColors.White };
        if (logoBitmap is not null)
        {
            float h = 62, w = Math.Min(260, h * logoBitmap.Width / logoBitmap.Height);
            canvas.DrawRoundRect(new SKRect(Margin - 20, 56, Margin + w + 20, 56 + h + 32), 18, 18, chip);
            using var image = SKImage.FromBitmap(logoBitmap);
            canvas.DrawImage(image, new SKRect(Margin, 72, Margin + w, 72 + h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        else
        {
            using var nameFont = new SKFont(display, 34);
            using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
            canvas.DrawText(brandName.ToUpperInvariant(), Margin, 118, SKTextAlign.Left, nameFont, white);
        }

        // Headline: largest size that fits in four lines, set from the bottom up above the footer.
        var text = string.IsNullOrWhiteSpace(headline) ? brandName : headline.Trim();
        float size = 88; List<string> lines;
        using var headFont = new SKFont(display, size);
        while (true)
        {
            headFont.Size = size;
            lines = Wrap(text, headFont, Size - Margin * 2 - 10);
            if (lines.Count <= 4 || size <= 52) break;
            size -= 4;
        }
        if (lines.Count > 4) { lines = lines.Take(4).ToList(); lines[3] = lines[3].TrimEnd('.', ',') + "…"; }
        var lineHeight = size * 1.12f;
        var footerY = 1000f;
        var barY = footerY - 74;
        var lastBaseline = barY - 46;
        var firstBaseline = lastBaseline - lineHeight * (lines.Count - 1);
        using var headPaint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        for (var i = 0; i < lines.Count; i++) canvas.DrawText(lines[i], Margin - 3, firstBaseline + i * lineHeight, SKTextAlign.Left, headFont, headPaint);

        // Eyebrow as a translucent pill above the headline.
        var eyebrow = (string.IsNullOrWhiteSpace(kicker) ? brandName : kicker).Trim().ToUpperInvariant();
        if (eyebrow.Length > 40) eyebrow = eyebrow[..40];
        using var kickerFont = new SKFont(label, 23);
        var kw = kickerFont.MeasureText(eyebrow) + eyebrow.Length * 1.6f;
        var pillBottom = firstBaseline - size * 0.95f;
        using var pill = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 46) };
        canvas.DrawRoundRect(new SKRect(Margin, pillBottom - 46, Margin + kw + 40, pillBottom), 23, 23, pill);
        using var kickerPaint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        var x = Margin + 20f;
        foreach (var ch in eyebrow) { var s = ch.ToString(); canvas.DrawText(s, x, pillBottom - 15, SKTextAlign.Left, kickerFont, kickerPaint); x += kickerFont.MeasureText(s) + 1.6f; }

        // Violet-to-pink accent bar and the website.
        using var bar = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(Margin, 0), new SKPoint(Margin + 160, 0), [new SKColor(0x5E, 0x34, 0xF1), new SKColor(0xFF, 0x39, 0x64)], SKShaderTileMode.Clamp) };
        canvas.DrawRoundRect(new SKRect(Margin, barY, Margin + 160, barY + 7), 3.5f, 3.5f, bar);
        using var siteFont = new SKFont(body, 26);
        using var sitePaint = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 215) };
        var site = (string.IsNullOrWhiteSpace(website) ? brandName : website).Replace("https://", "").Replace("http://", "").TrimEnd('/');
        canvas.DrawText(site, Margin, footerY, SKTextAlign.Left, siteFont, sitePaint);

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    // A picture as a JPEG no larger than max pixels on its longest side (transparent areas become white), for sending to the AI.
    public static byte[] Shrink(byte[] bytes, int max = 1024)
    {
        using var source = SKBitmap.Decode(bytes);
        if (source is null) return bytes;
        var k = Math.Min(1f, (float)max / Math.Max(source.Width, source.Height));
        int w = Math.Max(1, (int)(source.Width * k)), h = Math.Max(1, (int)(source.Height * k));
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(source);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }

    private static void Fill(SKCanvas canvas, SKPoint from, SKPoint to, SKColor[] colors, float[]? stops = null)
    {
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(from, to, colors, stops, SKShaderTileMode.Clamp) };
        canvas.DrawRect(new SKRect(0, 0, Size, Size), paint);
    }
    private static SKColor Darken(SKColor c, float amount) => new((byte)(c.Red * (1 - amount)), (byte)(c.Green * (1 - amount)), (byte)(c.Blue * (1 - amount)));
    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>(); var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var attempt = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(attempt) > width) { lines.Add(line); line = word; }
            else line = attempt;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }
}
