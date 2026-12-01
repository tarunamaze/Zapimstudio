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

    public static byte[] Compose(byte[]? artwork, byte[]? logo, string brandName, string brandColor, string website, string headline, string kicker, string phone = "", string email = "")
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
        DrawFooter(canvas, string.IsNullOrWhiteSpace(website) ? brandName : website, phone, email, onDark: true);

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    // Text layouts for AI-designed posts, picked per post so the feed does not repeat one design. Each tells the AI which
    // area to keep calm (LayoutBrief) and where Studio sets the text (ComposeClean).
    public static readonly string[] Layouts = ["left", "right", "top", "card", "bottom"];
    public static string PickLayout() => Layouts[Random.Shared.Next(Layouts.Length)];
    public static string LayoutBrief(string layout) => layout switch
    {
        "right" => "Keep the right 45% of the image calm, soft and uncluttered (gentle background only); put the main visual on the left half.",
        "top" => "Keep the top 40% of the image calm, soft and uncluttered (gentle background only); put the main visual in the lower 60%, large and centred or slightly right.",
        "bottom" => "Keep the bottom 45% of the image calm, soft and uncluttered (gentle background only); put the main visual in the upper half.",
        "card" => "A full, rich scene across the whole image with the main subject on the right half; the left half may hold softly blurred background, because a frosted glass card with text will sit there.",
        _ => "Keep the left 45% of the image calm, soft and uncluttered (gentle background only); put the main visual on the right half.",
    } + " Keep the top-left corner and the bottom 10% plain for the logo and contact line.";

    // A designed post: the AI's design fills the square; Studio sets one logo, a tight heavy headline (last line in a purple
    // gradient with a curved underline), a gradient pill button with the eyebrow, and a dark footer with phone, website and
    // email, in one of the Layouts. The text area gets a soft lavender tint over the art, not a white panel.
    public static byte[] ComposeClean(byte[]? artwork, byte[]? logo, string brandName, string brandColor, string website, string headline, string kicker, string phone = "", string email = "", string layout = "left", int accent = -1, int emphasis = -1)
    {
        var (display, label, body) = Fonts.Value;
        if (!Layouts.Contains(layout)) layout = "left";
        var brand = SKColor.TryParse(brandColor, out var c) ? c : new SKColor(0x6F, 0x4D, 0xC3);
        var g1 = brand; var g2 = Mix(brand, new SKColor(0xC0, 0x4B, 0xE0), 0.75f);
        var ink = new SKColor(0x0B, 0x0E, 0x1A);
        var tint = new SKColor(0xF4, 0xEF, 0xFF);
        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xF4, 0xEF, 0xFF));
        using var art = artwork is null ? null : SKBitmap.Decode(artwork);
        if (art is not null)
        {
            var k = Math.Max((float)Size / art.Width, (float)Size / art.Height) * 1.04f;
            float w = art.Width * k, h = art.Height * k;
            var shiftX = layout == "left" ? 20 : layout == "right" ? -20 : 0;
            var shiftY = layout == "top" ? 20 : layout == "bottom" ? -20 : 0;
            using var paint = new SKPaint { IsAntialias = true };
            using var image = SKImage.FromBitmap(art);
            canvas.DrawImage(image, new SKRect((Size - w) / 2 + shiftX, (Size - h) / 2 + shiftY, (Size + w) / 2 + shiftX, (Size + h) / 2 + shiftY), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }

        // Soft lavender tint over the text area (the art still shows through), the logo corner and the footer.
        switch (layout)
        {
            case "left": Fill(canvas, new SKPoint(0, 0), new SKPoint(Size, 0), [tint.WithAlpha(215), tint.WithAlpha(190), tint.WithAlpha(90), tint.WithAlpha(0)], [0, 0.46f, 0.6f, 0.74f]); break;
            case "right": Fill(canvas, new SKPoint(Size, 0), new SKPoint(0, 0), [tint.WithAlpha(215), tint.WithAlpha(190), tint.WithAlpha(90), tint.WithAlpha(0)], [0, 0.46f, 0.6f, 0.74f]); break;
            case "top": Fill(canvas, new SKPoint(0, 0), new SKPoint(0, Size), [tint.WithAlpha(220), tint.WithAlpha(195), tint.WithAlpha(80), tint.WithAlpha(0)], [0, 0.4f, 0.52f, 0.64f]); break;
            case "bottom": Fill(canvas, new SKPoint(0, Size), new SKPoint(0, 0), [tint.WithAlpha(225), tint.WithAlpha(195), tint.WithAlpha(80), tint.WithAlpha(0)], [0, 0.48f, 0.6f, 0.72f]); break;
        }
        using (var corner = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(Margin + 110, 100), 430, [tint.WithAlpha(235), tint.WithAlpha(200), tint.WithAlpha(0)], [0, 0.45f, 1], SKShaderTileMode.Clamp) })
            canvas.DrawRect(new SKRect(0, 0, Size, Size), corner);
        FillRect(canvas, new SKRect(0, 900, Size, Size), new SKPoint(0, 900), new SKPoint(0, 955), [new SKColor(0xFB, 0xF9, 0xFF, 0), new SKColor(0xFB, 0xF9, 0xFF, 240)], null);

        // One logo, top-left; the brand name when no logo is uploaded.
        using var logoBitmap = logo is null ? null : SKBitmap.Decode(logo);
        if (logoBitmap is not null)
        {
            float h = 58, w = Math.Min(280, h * logoBitmap.Width / logoBitmap.Height);
            using var image = SKImage.FromBitmap(logoBitmap);
            canvas.DrawImage(image, new SKRect(Margin, 70, Margin + w, 70 + h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        else
        {
            using var nameFont = new SKFont(display, 36);
            using var namePaint = new SKPaint { IsAntialias = true, Color = ink };
            canvas.DrawText(brandName.ToUpperInvariant(), Margin, 118, SKTextAlign.Left, nameFont, namePaint);
        }

        // Where the text block goes in this layout: left edge, column width, and the vertical band it is centred in
        // (top-anchored for "top", bottom-anchored for "bottom").
        const float cardPad = 40;
        var (x0, columnWidth, bandTop, bandBottom, maxLines, maxSize) = layout switch
        {
            "right" => (Size * 0.5f, Size * 0.5f - Margin, 205f, 880f, 4, 80f),
            "top" => ((float)Margin, Size - Margin * 2f, 175f, 520f, 3, 84f),
            "bottom" => ((float)Margin, Size * 0.66f, 470f, 900f, 3, 78f),
            "card" => (Margin + cardPad, Size * 0.43f, 230f, 860f, 4, 70f),
            _ => ((float)Margin, Size * 0.47f, 205f, 880f, 4, 84f),
        };

        // Headline: heavy, tightly tracked and tightly leaded, largest size that fits the column.
        var text = string.IsNullOrWhiteSpace(headline) ? brandName : headline.Trim();
        float size = maxSize; List<string> lines;
        using var headFont = new SKFont(display, size) { Subpixel = true };
        while (true)
        {
            headFont.Size = size;
            lines = WrapTracked(text, headFont, columnWidth, -0.03f * size);
            if ((lines.Count <= maxLines && lines.All(l => Tracked(l, headFont, -0.03f * size) <= columnWidth + 2)) || size <= 42) break;
            size -= 2;
        }
        if (lines.Count > maxLines + 1) { lines = lines.Take(maxLines + 1).ToList(); lines[^1] = lines[^1].TrimEnd('.', ',') + "…"; }
        var tracking = -0.03f * size;
        var lineHeight = size * 1.04f;

        var cta = TitleCase((string.IsNullOrWhiteSpace(kicker) ? brandName : kicker).Trim());
        if (cta.Length > 32) cta = cta[..32].TrimEnd() + "…";
        using var ctaFont = new SKFont(label, 25) { Subpixel = true };
        float pillH = 58, pillW = ctaFont.MeasureText(cta) + 48 + 46;
        // Accent with the headline, varied per post: 0 gradient button, 1 small label above the headline, 2 headline only.
        if (accent is < 0 or > 2) accent = Random.Shared.Next(3);
        bool button = accent == 0, eyebrow = accent == 1;
        var label2 = cta.ToUpperInvariant();
        using var eyebrowFont = new SKFont(label, 24) { Subpixel = true };
        float eyebrowH = eyebrow ? 52 : 0;
        float eyebrowW = eyebrow ? Tracked(label2, eyebrowFont, 3.2f) : 0;

        var blockHeight = eyebrowH + lineHeight * lines.Count + (button ? 72 + pillH : 34);
        var top = layout switch
        {
            "top" => bandTop,
            "bottom" => bandBottom - blockHeight,
            _ => Math.Clamp((bandTop + bandBottom) / 2 - blockHeight / 2, bandTop, bandBottom - blockHeight),
        };

        // "card": a frosted glass card behind the text, blurring the art beneath it.
        if (layout == "card")
        {
            var widest = Math.Max(lines.Max(l => Tracked(l, headFont, tracking)), Math.Max(button ? pillW : 0, eyebrowW));
            var card = new SKRoundRect(new SKRect(x0 - cardPad, top - cardPad, x0 + widest + cardPad, top + blockHeight + cardPad - 6), 30);
            using (var shadow = new SKPaint { IsAntialias = true, Color = new SKColor(0x3A, 0x22, 0x80, 40), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 26) })
                canvas.DrawRoundRect(new SKRoundRect(new SKRect(card.Rect.Left + 10, card.Rect.Top + 22, card.Rect.Right - 10, card.Rect.Bottom + 18), 30), shadow);
            using (var snap = surface.Snapshot())
            {
                canvas.Save();
                canvas.ClipRoundRect(card, SKClipOperation.Intersect, true);
                using (var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(26, 26) }) canvas.DrawImage(snap, 0, 0, blur);
                using (var frost = new SKPaint { Color = new SKColor(255, 255, 255, 165) }) canvas.DrawRect(card.Rect, frost);
                canvas.Restore();
            }
            using (var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = new SKColor(255, 255, 255, 210) })
                canvas.DrawRoundRect(card, edge);
        }

        if (eyebrow)
        {
            using var eyePaint = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(x0, 0), new SKPoint(x0 + eyebrowW, 0), [g1, g2], SKShaderTileMode.Clamp) };
            DrawTracked(canvas, label2, x0, top + 24, eyebrowFont, eyePaint, 3.2f);
        }
        var firstBaseline = top + eyebrowH + size * 0.8f;
        // Headline emphasis, varied per post: 0 gradient last line with a curved underline, 1 gradient last line, 2 highlighter
        // stroke behind the last line, 3 last line in white on a gradient box, 4 all dark with a short gradient bar above.
        if (emphasis is < 0 or > 4) emphasis = Random.Shared.Next(5);
        if (lines.Count == 1 && emphasis is 0 or 1) emphasis = 4;
        using var headPaint = new SKPaint { IsAntialias = true, Color = ink };
        var last = lines.Count - 1;
        var lastBaseline = firstBaseline + last * lineHeight;
        if (emphasis == 4 && !eyebrow)
        {
            using var bar = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(x0, 0), new SKPoint(x0 + 96, 0), [g1, g2], SKShaderTileMode.Clamp) };
            var barY = firstBaseline - size * 0.8f - 26;
            canvas.DrawRoundRect(new SKRect(x0, barY, x0 + 96, barY + 8), 4, 4, bar);
        }
        float emWidth = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var y = firstBaseline + i * lineHeight;
            var em = i == last && emphasis < 4;
            if (!em) { DrawTracked(canvas, lines[i], x0 - 2, y, headFont, headPaint, tracking); continue; }
            emWidth = Tracked(lines[i], headFont, tracking);
            using var grad = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(x0, 0), new SKPoint(x0 + emWidth, 0), [g1, g2], SKShaderTileMode.Clamp) };
            switch (emphasis)
            {
                case 2:
                    using (var marker = new SKPaint { IsAntialias = true, Color = g2.WithAlpha(70) })
                        canvas.DrawRoundRect(new SKRect(x0 - 8, y - size * 0.36f, x0 + emWidth + 8, y + size * 0.12f), 8, 8, marker);
                    DrawTracked(canvas, lines[i], x0 - 2, y, headFont, headPaint, tracking);
                    break;
                case 3:
                    using (var box = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(x0 - 16, 0), new SKPoint(x0 + emWidth + 16, 0), [g1, g2], SKShaderTileMode.Clamp) })
                        canvas.DrawRoundRect(new SKRect(x0 - 16, y - size * 0.8f, x0 + emWidth + 16, y + size * 0.24f), 16, 16, box);
                    using (var onBox = new SKPaint { IsAntialias = true, Color = SKColors.White })
                        DrawTracked(canvas, lines[i], x0 - 2, y, headFont, onBox, tracking);
                    break;
                default:
                    DrawTracked(canvas, lines[i], x0 - 2, y, headFont, grad, tracking);
                    break;
            }
        }
        if (emphasis == 0 && emWidth > 0)
        {
            var uw = Math.Min(emWidth * 0.92f, 360);
            using var swoosh = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 7, StrokeCap = SKStrokeCap.Round, Shader = SKShader.CreateLinearGradient(new SKPoint(x0, 0), new SKPoint(x0 + uw, 0), [g1, g2], SKShaderTileMode.Clamp) };
            using var curve = new SKPath();
            curve.MoveTo(x0 + 4, lastBaseline + 26);
            curve.QuadTo(x0 + uw * 0.45f, lastBaseline + 14, x0 + uw, lastBaseline + 22);
            canvas.DrawPath(curve, swoosh);
        }

        // Gradient pill button with the eyebrow and an arrow in a white circle (only when this post uses a button).
        if (button)
        {
            var pillTop = lastBaseline + 66;
            var pillRect = new SKRect(x0, pillTop, x0 + pillW, pillTop + pillH);
            using (var shadow = new SKPaint { IsAntialias = true, Color = g1.WithAlpha(70), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 12) })
                canvas.DrawRoundRect(new SKRect(pillRect.Left + 8, pillRect.Top + 12, pillRect.Right - 8, pillRect.Bottom + 8), pillH / 2, pillH / 2, shadow);
            using (var pill = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(pillRect.Left, 0), new SKPoint(pillRect.Right, 0), [g1, g2], SKShaderTileMode.Clamp) })
                canvas.DrawRoundRect(pillRect, pillH / 2, pillH / 2, pill);
            using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
            canvas.DrawText(cta, x0 + 26, pillTop + pillH / 2 + 9, SKTextAlign.Left, ctaFont, white);
            var cx = pillRect.Right - 32; var cy = pillTop + pillH / 2;
            canvas.DrawCircle(cx, cy, 19, white);
            using (var arrow = new SKPaint { IsAntialias = true, Color = g1, Style = SKPaintStyle.Stroke, StrokeWidth = 3.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
            using (var path = new SKPath())
            {
                path.MoveTo(cx - 8, cy); path.LineTo(cx + 8, cy); path.MoveTo(cx + 2, cy - 6); path.LineTo(cx + 8, cy); path.LineTo(cx + 2, cy + 6);
                canvas.DrawPath(path, arrow);
            }
        }

        DrawFooter(canvas, website, phone, email);

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    // The contact footer every composed post carries: phone, website and email (the brand's master prompt settings),
    // each in a black icon circle with dark text above a hairline; on dark layouts white text and translucent circles.
    private static void DrawFooter(SKCanvas canvas, string website, string phone, string email, bool onDark = false)
    {
        var body = Fonts.Value.Body;
        var site = (website ?? "").Replace("https://", "").Replace("http://", "").TrimEnd('/');
        var items = new List<(char Icon, string Text)>();
        if (!string.IsNullOrWhiteSpace(phone)) items.Add(('p', phone.Trim()));
        if (site.Length > 0) items.Add(('w', site));
        if (!string.IsNullOrWhiteSpace(email)) items.Add(('m', email.Trim()));
        if (items.Count == 0) return;
        using var footFont = new SKFont(body, 24) { Subpixel = true };
        var colW = (Size - Margin * 2f) / items.Count;
        while (items.Any(it => footFont.MeasureText(it.Text) + 54 > colW) && footFont.Size > 17) footFont.Size -= 1;
        using var hair = new SKPaint { IsAntialias = true, Color = onDark ? new SKColor(255, 255, 255, 60) : new SKColor(0x0B, 0x0E, 0x1A, 34) };
        canvas.DrawRect(new SKRect(Margin, 964, Size - Margin, 965.5f), hair);
        using var footPaint = new SKPaint { IsAntialias = true, Color = onDark ? new SKColor(255, 255, 255, 230) : new SKColor(0x1B, 0x1F, 0x2E) };
        using var dot = new SKPaint { IsAntialias = true, Color = onDark ? new SKColor(255, 255, 255, 50) : new SKColor(0x0B, 0x0E, 0x1A) };
        const float fy = 1016;
        for (var i = 0; i < items.Count; i++)
        {
            var (icon, text) = items[i];
            var width = 40 + 14 + footFont.MeasureText(text);
            var fx = items.Count == 1 || i == 0 ? Margin : i == items.Count - 1 ? Size - Margin - width : Margin + colW * i + (colW - width) / 2;
            canvas.DrawCircle(fx + 20, fy, 20, dot);
            DrawIcon(canvas, icon, fx + 20, fy);
            canvas.DrawText(text, fx + 54, fy + footFont.Size * 0.36f, SKTextAlign.Left, footFont, footPaint);
        }
    }

    // A finished design (e.g. a post the AI drew whole) as 1080x1080 with the contact footer on a light band at the bottom.
    public static byte[] WithFooter(byte[] design, string website, string phone, string email)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        using var art = SKBitmap.Decode(design);
        if (art is not null)
        {
            var k = Math.Max((float)Size / art.Width, (float)Size / art.Height);
            float w = art.Width * k, h = art.Height * k;
            using var image = SKImage.FromBitmap(art);
            canvas.DrawImage(image, new SKRect((Size - w) / 2, (Size - h) / 2, (Size + w) / 2, (Size + h) / 2), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        FillRect(canvas, new SKRect(0, 905, Size, Size), new SKPoint(0, 905), new SKPoint(0, 950), [new SKColor(0xFB, 0xF9, 0xFF, 0), new SKColor(0xFB, 0xF9, 0xFF, 246)], null);
        DrawFooter(canvas, website, phone, email);
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    // Text with letter-spacing (Skia has none built in): each character advanced by its width plus the tracking.
    private static float Tracked(string text, SKFont font, float tracking) => text.Length == 0 ? 0 : text.Sum(ch => font.MeasureText(ch.ToString())) + tracking * (text.Length - 1);
    private static void DrawTracked(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint, float tracking)
    {
        foreach (var ch in text) { var t = ch.ToString(); canvas.DrawText(t, x, y, SKTextAlign.Left, font, paint); x += font.MeasureText(t) + tracking; }
    }
    private static List<string> WrapTracked(string text, SKFont font, float width, float tracking)
    {
        var lines = new List<string>(); var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var attempt = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Tracked(attempt, font, tracking) > width) { lines.Add(line); line = word; }
            else line = attempt;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }
    private static SKColor Mix(SKColor a, SKColor b, float t) => new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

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
