namespace Drover.Engine.Tests.Bots;

public sealed class AnimatedLookImageTests
{
    #region Public Methods

    [Fact]
    public void Corner_background_is_removed_only_when_the_corners_agree()
    {
        var agreed = AnimatedFrameImage.Clean(Picture(canvas =>
        {
            canvas.Clear(SKColors.Red);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(new SKRect(20, 20, 44, 44), paint);
        }), 1024 * 1024, 64);

        agreed.KeptBackground.Should().BeFalse();
        using (var bitmap = SKBitmap.Decode(agreed.Bytes!))
        {
            bitmap.Should().NotBeNull();
            bitmap!.GetPixel(0, 0).Alpha.Should().Be(0, "the uniform corner colour is removed");
            bitmap.GetPixel(32, 32).Alpha.Should().Be(255, "the character keeps its pixels");
        }

        var disagreed = AnimatedFrameImage.Clean(Picture(canvas =>
        {
            canvas.Clear(SKColors.White);
            using var red = new SKPaint { Color = SKColors.Red };
            using var green = new SKPaint { Color = SKColors.Green };
            using var blue = new SKPaint { Color = SKColors.Blue };
            using var yellow = new SKPaint { Color = SKColors.Yellow };
            canvas.DrawRect(new SKRect(0, 0, 32, 32), red);
            canvas.DrawRect(new SKRect(32, 0, 64, 32), green);
            canvas.DrawRect(new SKRect(0, 32, 32, 64), blue);
            canvas.DrawRect(new SKRect(32, 32, 64, 64), yellow);
        }), 1024 * 1024, 64);

        disagreed.KeptBackground.Should().BeTrue("the frame is kept opaque when its corners do not agree");
        using (var bitmap = SKBitmap.Decode(disagreed.Bytes!))
        {
            bitmap.Should().NotBeNull();
            bitmap!.GetPixel(0, 0).Alpha.Should().Be(255);
            bitmap.GetPixel(32, 32).Alpha.Should().Be(255);
        }
    }

    #endregion

    #region Private Methods

    private static byte[] Picture(Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            draw(canvas);
            canvas.Flush();
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    #endregion
}
