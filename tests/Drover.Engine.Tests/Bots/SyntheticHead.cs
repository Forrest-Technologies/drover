namespace Drover.Engine.Tests.Bots;

/// <summary>
/// A made-up head and shoulders on a background, drawn for tests and for looking at a sheet: an ellipse head with
/// hair, eyes and a mouth, a neck, and a shirt that runs off the bottom of the picture as a portrait does.
/// </summary>
internal static class SyntheticHead
{
    #region Constants

    public const int Size = 256;

    #endregion

    #region Public Methods

    public static byte[] OnFlat(SKColor background, SKColor? shirt = null, int noise = 0, int seed = 7) =>
        Encode(background, (canvas, _) => canvas.Clear(background), shirt, noise, seed);

    /// <summary>A background that fades from <paramref name="top"/> to <paramref name="bottom"/> down the picture.</summary>
    public static byte[] OnGradient(SKColor top, SKColor bottom, int noise = 0, int seed = 7) =>
        Encode(
            top,
            (canvas, size) =>
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(0, size),
                    [top, bottom],
                    SKShaderTileMode.Clamp);
                using var paint = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, size, size, paint);
            },
            null,
            noise,
            seed);

    /// <summary>A background that is light in the middle and darker toward the corners.</summary>
    public static byte[] OnVignette(SKColor center, SKColor edge, int noise = 0, int seed = 7) =>
        Encode(
            center,
            (canvas, size) =>
            {
                using var shader = SKShader.CreateRadialGradient(
                    new SKPoint(size / 2f, size / 2f),
                    size * 0.75f,
                    [center, edge],
                    SKShaderTileMode.Clamp);
                using var paint = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, size, size, paint);
            },
            null,
            noise,
            seed);

    public static byte[] OnTransparent() =>
        Encode(SKColors.Transparent, (canvas, _) => canvas.Clear(SKColors.Transparent), null, 0, 0);

    /// <summary>A dark head on a white wall, or a light head on a dark one, for the edge colour tests.</summary>
    public static byte[] WithHeadColour(SKColor background, SKColor head)
    {
        using var bitmap = new SKBitmap(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(background);
            using var paint = new SKPaint { Color = head, IsAntialias = true };
            canvas.DrawOval(new SKRect(70, 40, 186, 190), paint);
            canvas.DrawRect(new SKRect(112, 180, 144, 230), paint);
            canvas.DrawOval(new SKRect(30, 210, 226, 380), paint);
            canvas.Flush();
        }

        return Png(bitmap);
    }

    /// <summary>Four different colours, one in each corner, so the border is not one background.</summary>
    public static byte[] FourCorners()
    {
        using var bitmap = new SKBitmap(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            SKColor[] colours = [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow];
            for (var index = 0; index < colours.Length; index++)
            {
                using var paint = new SKPaint { Color = colours[index] };
                canvas.DrawRect((index % 2) * 32, (index / 2) * 32, 32, 32, paint);
            }

            canvas.Flush();
        }

        return Png(bitmap);
    }

    public static SKBitmap Decode(byte[] png) => SKBitmap.Decode(png);

    public static byte[] Png(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    #endregion

    #region Drawing

    private static byte[] Encode(
        SKColor background,
        Action<SKCanvas, int> paintBackground,
        SKColor? shirt,
        int noise,
        int seed)
    {
        using var bitmap = new SKBitmap(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            paintBackground(canvas, Size);
            DrawPerson(canvas, shirt ?? new SKColor(70, 110, 170));
            canvas.Flush();
        }

        if (noise > 0)
        {
            AddNoise(bitmap, noise, seed);
        }

        _ = background;
        return Png(bitmap);
    }

    private static void DrawPerson(SKCanvas canvas, SKColor shirt)
    {
        var skin = new SKColor(224, 172, 140);
        using var shirtPaint = new SKPaint { Color = shirt, IsAntialias = true };
        using var skinPaint = new SKPaint { Color = skin, IsAntialias = true };
        using var hairPaint = new SKPaint { Color = new SKColor(60, 40, 30), IsAntialias = true };
        using var featurePaint = new SKPaint { Color = new SKColor(40, 30, 30), IsAntialias = true };
        using var mouthPaint = new SKPaint
        {
            Color = new SKColor(150, 60, 60),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4,
            StrokeCap = SKStrokeCap.Round,
        };

        canvas.DrawOval(new SKRect(30, 200, 226, 380), shirtPaint);
        canvas.DrawRect(new SKRect(110, 160, 146, 215), skinPaint);
        canvas.DrawOval(new SKRect(76, 30, 180, 175), skinPaint);
        canvas.DrawArc(new SKRect(72, 22, 184, 130), 180, 180, true, hairPaint);
        canvas.DrawOval(new SKRect(104, 92, 116, 104), featurePaint);
        canvas.DrawOval(new SKRect(140, 92, 152, 104), featurePaint);
        canvas.DrawArc(new SKRect(108, 118, 148, 150), 20, 140, false, mouthPaint);
    }

    private static void AddNoise(SKBitmap bitmap, int amount, int seed)
    {
        var random = new Random(seed);
        var pixels = bitmap.GetPixelSpan();
        for (var index = 0; index < pixels.Length; index += 4)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var shift = (int)Math.Round(Gaussian(random) * amount);
                pixels[index + channel] = (byte)Math.Clamp(pixels[index + channel] + shift, 0, 255);
            }
        }
    }

    private static double Gaussian(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    #endregion
}
