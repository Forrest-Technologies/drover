namespace Drover.Engine.Tests.Bots;

/// <summary>
/// A made-up head and shoulders portrait, drawn with Skia for tests and for looking at the animated look. It is a test
/// tool and is never shipped. It stands in for a licensed photograph: shaded skin, ears, a neck and a shirt collar, hair
/// with strands and a sheen, eyes with irises and catchlights, brows, a nose and lips, on a backdrop that fades and
/// carries grain. The picture is then encoded as a JPEG, so what the pipeline reads carries real compression noise.
/// Everything is drawn from a fixed seed, so the same bytes come out every time.
/// </summary>
internal static class PortraitHead
{
    #region Constants

    public const int Width = 768;

    public const int Height = 960;

    public const int JpegQuality = 78;

    public const float MiddleX = Width / 2f;

    private const int Seed = 2026;

    private const double BackdropGrain = 5;

    private const double SensorGrain = 2.2;

    #endregion

    #region Public Methods

    /// <summary>The portrait as a JPEG at quality 78, with the compression noise a real photograph has.</summary>
    public static byte[] Jpeg()
    {
        using var drawn = Draw();
        using var image = SKImage.FromBitmap(drawn);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return encoded.ToArray();
    }

    /// <summary>A paint that fills with one colour, softened by a blur when <paramref name="blur"/> is above zero.</summary>
    public static SKPaint Fill(SKColor colour, float blur = 0) => new()
    {
        Color = colour,
        IsAntialias = true,
        MaskFilter = blur > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur) : null,
    };

    /// <summary>A paint that draws a round-capped line, softened by a blur when <paramref name="blur"/> is above zero.</summary>
    public static SKPaint Line(SKColor colour, float width, float blur = 0) => new()
    {
        Color = colour,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = width,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round,
        MaskFilter = blur > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur) : null,
    };

    public static SKPaint Shaded(SKShader shader) => new() { Shader = shader, IsAntialias = true };

    /// <summary>A soft patch of colour: an ellipse at the given centre, blurred, to shade or light a surface.</summary>
    public static void Glow(SKCanvas canvas, SKPoint centre, SKSize radii, SKColor colour, float blur)
    {
        canvas.Save();
        canvas.Translate(centre.X, centre.Y);
        canvas.Scale(radii.Width, radii.Height);
        using var paint = Fill(colour, blur / Math.Max(radii.Width, radii.Height));
        canvas.DrawCircle(0, 0, 1, paint);
        canvas.Restore();
    }

    /// <summary>The same x on the other side of the face.</summary>
    public static float Across(float x) => (2 * MiddleX) - x;

    #endregion

    #region Composition

    private static SKBitmap Draw()
    {
        var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var random = new Random(Seed);
        using (var canvas = new SKCanvas(bitmap))
        {
            PaintBackdrop(canvas);
            canvas.Flush();
            AddGrain(bitmap, BackdropGrain, random);
            PortraitBody.Paint(canvas);
            PortraitFace.Paint(canvas);
            PortraitHair.Paint(canvas, random);
            canvas.Flush();
        }

        AddGrain(bitmap, SensorGrain, random);
        return bitmap;
    }

    #endregion

    #region Backdrop

    /// <summary>A soft wall that is lighter behind the head and falls away to the corners.</summary>
    private static void PaintBackdrop(SKCanvas canvas)
    {
        using var shader = SKShader.CreateRadialGradient(
            new SKPoint(MiddleX, 360),
            760,
            [new SKColor(178, 186, 198), new SKColor(166, 174, 187), new SKColor(140, 148, 162)],
            [0f, 0.55f, 1f],
            SKShaderTileMode.Clamp);
        using var wall = Shaded(shader);
        canvas.DrawRect(0, 0, Width, Height, wall);
    }

    private static void AddGrain(SKBitmap bitmap, double amount, Random random)
    {
        var pixels = bitmap.GetPixelSpan();
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var shared = Gaussian(random) * amount;
            for (var channel = 0; channel < 3; channel++)
            {
                var shift = (int)Math.Round(shared + (Gaussian(random) * amount * 0.35));
                pixels[index + channel] = (byte)Math.Clamp(pixels[index + channel] + shift, 0, 255);
            }
        }
    }

    private static double Gaussian(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    #endregion
}
