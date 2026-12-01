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

    // A designed post on a light layout, in the style of the brand's own event posts: the AI's design fills the square with its
    // left side and footer kept light; Studio sets one logo, a dark headline (emphasis varies: gradient line, brand-colour line
    // or none), a gradient pill button with the eyebrow, and a footer with phone, website and email as real text.
    public static byte[] ComposeClean(byte[]? artwork, byte[]? logo, string brandName, string brandColor, string website, string headline, string kicker, string phone = "", string email = "")
    {
        var (display, label, body) = Fonts.Value;
        var brand = SKColor.TryParse(brandColor, out var c) ? c : new SKColor(0x6F, 0x4D, 0xC3);
        var magenta = new SKColor(0xD6, 0x3A, 0xA8);
        var ink = new SKColor(0x0B, 0x10, 0x1E);
        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xF6, 0xF2, 0xFF));
        using var art = artwork is null ? null : SKBitmap.Decode(artwork);
        if (art is not null)
        {
            var k = Math.Max((float)Size / art.Width, (float)Size / art.Height);
            float w = art.Width * k, h = art.Height * k;
            using var paint = new SKPaint { IsAntialias = true };
            using var image = SKImage.FromBitmap(art);
            canvas.DrawImage(image, new SKRect((Size - w) / 2, (Size - h) / 2, (Size + w) / 2, (Size + h) / 2), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
        // Lavender-white washes: the text column, the logo corner (hides anything the AI drew there) and the footer.
        var wash = new SKColor(0xFB, 0xF9, 0xFF);
        Fill(canvas, new SKPoint(0, 0), new SKPoint(Size, 0), [wash.WithAlpha(240), wash.WithAlpha(214), wash.WithAlpha(0)], [0, 0.42f, 0.66f]);
        using (var corner = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(Margin + 120, 100), 520, [wash.WithAlpha(252), wash.WithAlpha(235), wash.WithAlpha(0)], [0, 0.45f, 1], SKShaderTileMode.Clamp) })
            canvas.DrawRect(new SKRect(0, 0, Size, Size), corner);
        FillRect(canvas, new SKRect(0, 900, Size, Size), new SKPoint(0, 900), new SKPoint(0, 958), [SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(246)], null);

        // One logo, top-left; the brand name when no logo is uploaded.
        using var logoBitmap = logo is null ? null : SKBitmap.Decode(logo);
        if (logoBitmap is not null)
        {
            float h = 66, w = Math.Min(300, h * logoBitmap.Width / logoBitmap.Height);
            using var image = SKImage.FromBitmap(logoBitmap);
            canvas.DrawImage(image, new SKRect(Margin, 66, Margin + w, 66 + h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        else
        {
            using var nameFont = new SKFont(display, 38);
            using var namePaint = new SKPaint { IsAntialias = true, Color = ink };
            canvas.DrawText(brandName.ToUpperInvariant(), Margin, 120, SKTextAlign.Left, nameFont, namePaint);
        }

        // Headline in the left column, largest size that fits in five lines.
        var text = string.IsNullOrWhiteSpace(headline) ? brandName : headline.Trim();
        const float columnWidth = Size * 0.52f;
        float size = 88; List<string> lines;
        using var headFont = new SKFont(display, size);
        while (true)
        {
            headFont.Size = size;
            lines = Wrap(text, headFont, columnWidth);
            if ((lines.Count <= 5 && lines.All(l => headFont.MeasureText(l) <= columnWidth + 4)) || size <= 46) break;
            size -= 4;
        }
        if (lines.Count > 5) { lines = lines.Take(5).ToList(); lines[4] = lines[4].TrimEnd('.', ',') + "…"; }
        var lineHeight = size * 1.1f;

        // Button text: the eyebrow in title case.
        var cta = (string.IsNullOrWhiteSpace(kicker) ? brandName : kicker).Trim();
        cta = TitleCase(cta);
        if (cta.Length > 34) cta = cta[..34].TrimEnd() + "…";
        using var ctaFont = new SKFont(label, 30);
        float pillH = 70, ctaW = ctaFont.MeasureText(cta), pillW = ctaW + 56 + 52;

        var blockHeight = lineHeight * lines.Count + 46 + pillH;
        var top = Math.Max(250f, (240 + 880) / 2f - blockHeight / 2);
        var firstBaseline = top + size * 0.82f;
        var emphasis = lines.Count > 1 ? Random.Shared.Next(3) : 2;   // 0 gradient line, 1 brand-colour line, 2 none
        using var headPaint = new SKPaint { IsAntialias = true, Color = ink };
        for (var i = 0; i < lines.Count; i++)
        {
            var y = firstBaseline + i * lineHeight;
            if (i == lines.Count - 1 && emphasis < 2)
            {
                var lw = headFont.MeasureText(lines[i]);
                using var em = new SKPaint { IsAntialias = true, Color = brand };
                if (emphasis == 0) em.Shader = SKShader.CreateLinearGradient(new SKPoint(Margin, 0), new SKPoint(Margin + lw, 0), [brand, magenta], SKShaderTileMode.Clamp);
                canvas.DrawText(lines[i], Margin - 3, y, SKTextAlign.Left, headFont, em);
            }
            else canvas.DrawText(lines[i], Margin - 3, y, SKTextAlign.Left, headFont, headPaint);
        }

        // Gradient pill button with the eyebrow and an arrow in a white circle.
        var pillTop = firstBaseline + (lines.Count - 1) * lineHeight + 46;
        var pillRect = new SKRect(Margin, pillTop, Margin + pillW, pillTop + pillH);
        using (var shadow = new SKPaint { IsAntialias = true, Color = brand.WithAlpha(60), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14) })
            canvas.DrawRoundRect(new SKRect(pillRect.Left + 6, pillRect.Top + 12, pillRect.Right - 6, pillRect.Bottom + 10), pillH / 2, pillH / 2, shadow);
        using (var pill = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(pillRect.Left, 0), new SKPoint(pillRect.Right, 0), [brand, magenta], SKShaderTileMode.Clamp) })
            canvas.DrawRoundRect(pillRect, pillH / 2, pillH / 2, pill);
        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        canvas.DrawText(cta, Margin + 30, pillTop + pillH / 2 + 10, SKTextAlign.Left, ctaFont, white);
        var cx = pillRect.Right - 36; var cy = pillTop + pillH / 2;
        canvas.DrawCircle(cx, cy, 22, white);
        using (var arrow = new SKPaint { IsAntialias = true, Color = brand, Style = SKPaintStyle.Stroke, StrokeWidth = 3.5f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
        using (var path = new SKPath())
        {
            path.MoveTo(cx - 9, cy); path.LineTo(cx + 9, cy); path.MoveTo(cx + 2, cy - 7); path.LineTo(cx + 9, cy); path.LineTo(cx + 2, cy + 7);
            canvas.DrawPath(path, arrow);
        }

        // Footer: phone, website and email, each with an icon in a gradient circle.
        var site = (string.IsNullOrWhiteSpace(website) ? "" : website).Replace("https://", "").Replace("http://", "").TrimEnd('/');
        var items = new List<(char Icon, string Text)>();
        if (!string.IsNullOrWhiteSpace(phone)) items.Add(('p', phone.Trim()));
        if (site.Length > 0) items.Add(('w', site));
        if (!string.IsNullOrWhiteSpace(email)) items.Add(('m', email.Trim()));
        if (items.Count > 0)
        {
            using var footFont = new SKFont(body, 25);
            var colW = (Size - Margin * 2f) / items.Count;
            while (items.Any(it => footFont.MeasureText(it.Text) + 58 > colW) && footFont.Size > 17) footFont.Size -= 1;
            using var line = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(Margin, 0), new SKPoint(Size - Margin, 0), [brand.WithAlpha(0), brand.WithAlpha(120), magenta.WithAlpha(120), magenta.WithAlpha(0)], [0, 0.2f, 0.8f, 1], SKShaderTileMode.Clamp) };
            canvas.DrawRect(new SKRect(Margin, 962, Size - Margin, 964), line);
            using var footPaint = new SKPaint { IsAntialias = true, Color = new SKColor(0x22, 0x28, 0x3A) };
            const float fy = 1018;
            for (var i = 0; i < items.Count; i++)
            {
                var (icon, label2) = items[i];
                var width = 44 + 14 + footFont.MeasureText(label2);
                var x0 = items.Count == 1 ? Margin : Margin + colW * i + (colW - width) / 2;
                using (var dot = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(x0, fy - 22), new SKPoint(x0 + 44, fy + 22), [brand, magenta], SKShaderTileMode.Clamp) })
                    canvas.DrawCircle(x0 + 22, fy, 22, dot);
                DrawIcon(canvas, icon, x0 + 22, fy);
                canvas.DrawText(label2, x0 + 58, fy + footFont.Size * 0.36f, SKTextAlign.Left, footFont, footPaint);
            }
        }

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    // "VOICE AI POWER" -> "Voice AI Power": small words lower case (except first), known acronyms and names kept as written.
    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ai"] = "AI", ["sms"] = "SMS", ["otp"] = "OTP", ["otps"] = "OTPs", ["rcs"] = "RCS", ["api"] = "API", ["apis"] = "APIs", ["crm"] = "CRM", ["ivr"] = "IVR",
        ["bpo"] = "BPO", ["cpaas"] = "CPaaS", ["whatsapp"] = "WhatsApp", ["b2b"] = "B2B", ["b2c"] = "B2C", ["roi"] = "ROI", ["cx"] = "CX", ["dlt"] = "DLT", ["saas"] = "SaaS"
    };
    private static readonly HashSet<string> Small = new(StringComparer.OrdinalIgnoreCase) { "a", "an", "and", "or", "of", "the", "with", "for", "to", "in", "on", "at", "by", "vs" };
    private static string TitleCase(string text) => string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((w, i) =>
        Words.TryGetValue(w.Trim('.', ',', '!', '?', ':'), out var fixedWord) ? w.Replace(w.Trim('.', ',', '!', '?', ':'), fixedWord)
        : i > 0 && Small.Contains(w) ? w.ToLowerInvariant()
        : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));

    // Small white line icons for the footer: p phone, w globe, m envelope.
    private static void DrawIcon(SKCanvas canvas, char icon, float cx, float cy)
    {
        using var pen = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        switch (icon)
        {
            case 'p':
                canvas.DrawRoundRect(new SKRect(cx - 7, cy - 11, cx + 7, cy + 11), 3, 3, pen);
                canvas.DrawLine(cx - 2, cy + 7, cx + 2, cy + 7, pen);
                break;
            case 'w':
                canvas.DrawCircle(cx, cy, 10, pen);
                canvas.DrawLine(cx - 10, cy, cx + 10, cy, pen);
                canvas.DrawOval(new SKRect(cx - 4.5f, cy - 10, cx + 4.5f, cy + 10), pen);
                break;
            default:
                canvas.DrawRoundRect(new SKRect(cx - 11, cy - 8, cx + 11, cy + 8), 2.5f, 2.5f, pen);
                using (var v = new SKPath()) { v.MoveTo(cx - 10, cy - 6); v.LineTo(cx, cy + 1.5f); v.LineTo(cx + 10, cy - 6); canvas.DrawPath(v, pen); }
                break;
        }
    }
    private static void FillRect(SKCanvas canvas, SKRect rect, SKPoint from, SKPoint to, SKColor[] colors, float[]? stops)
    {
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(from, to, colors, stops, SKShaderTileMode.Clamp) };
        canvas.DrawRect(rect, paint);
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
