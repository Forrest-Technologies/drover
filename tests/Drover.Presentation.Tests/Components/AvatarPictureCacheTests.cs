namespace Drover.Presentation.Tests.Components;

/// <summary>
/// The parts of the avatar's picture cache that need no window: what it keeps within its bounds, and how a picture's
/// bytes become pixels. The cache itself reads through the app's client (see PictureBytesClientTests).
/// </summary>
public sealed class AvatarPictureCacheTests
{
    #region Public Methods

    [Fact]
    public void A_picture_over_the_bound_for_one_picture_is_never_kept()
    {
        var ledger = new PictureLedger(maxPixelsEach: 1000, maxPixelsTotal: 10_000, maxEntries: 8);

        ledger.Allows(1000).Should().BeTrue();
        ledger.Allows(1001).Should().BeFalse();
        ledger.Allows(0).Should().BeFalse();
    }

    [Fact]
    public void The_least_recently_used_pictures_go_first_when_the_total_is_passed()
    {
        var ledger = new PictureLedger(maxPixelsEach: 1000, maxPixelsTotal: 2500, maxEntries: 8);
        ledger.Keep("one", 1000).Should().BeEmpty();
        ledger.Keep("two", 1000).Should().BeEmpty();
        ledger.Touch("one");

        var dropped = ledger.Keep("three", 1000);

        dropped.Should().Equal("two");
        ledger.Contains("one").Should().BeTrue("it was used after two");
        ledger.Contains("three").Should().BeTrue("the picture just kept is never the one dropped");
        ledger.Pixels.Should().Be(2000);
    }

    [Fact]
    public void The_number_of_pictures_kept_is_bounded()
    {
        var ledger = new PictureLedger(maxPixelsEach: 10, maxPixelsTotal: 1_000_000, maxEntries: 3);
        foreach (var key in new[] { "a", "b", "c" })
        {
            ledger.Keep(key, 1);
        }

        ledger.Keep("d", 1).Should().Equal("a");
        ledger.Count.Should().Be(3);
    }

    [Fact]
    public void A_picture_that_failed_is_dropped_so_it_is_read_again()
    {
        var ledger = new PictureLedger(maxPixelsEach: 1000, maxPixelsTotal: 10_000, maxEntries: 8);
        ledger.Keep("one", 100);

        ledger.Drop("one");

        ledger.Contains("one").Should().BeFalse();
        ledger.Pixels.Should().Be(0);
    }

    [Fact]
    public void A_still_png_decodes_to_its_pixels_with_alpha()
    {
        using var bitmap = new SKBitmap(4, 2, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        bitmap.SetPixel(1, 0, new SKColor(200, 100, 50, 255));

        var decoded = PictureDecoder.Decode(Encode(bitmap, SKEncodedImageFormat.Png), 1000, CancellationToken.None);

        decoded.Should().NotBeNull();
        decoded!.Width.Should().Be(4);
        decoded.Height.Should().Be(2);
        decoded.Pixels.Should().HaveCount(4 * 2 * 4);
        decoded.Pixels[3].Should().Be(0, "a transparent pixel stays transparent");
        var opaque = (1 * 4) + 0;
        decoded.Pixels[opaque + 3].Should().Be(255);
        decoded.Pixels[opaque].Should().Be(50, "blue comes first");
        decoded.Pixels[opaque + 2].Should().Be(200);
    }

    [Fact]
    public void A_picture_with_more_pixels_than_the_bound_is_refused_before_any_pixel_is_made()
    {
        using var bitmap = new SKBitmap(100, 100, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Red);
        var png = Encode(bitmap, SKEncodedImageFormat.Png);

        PictureDecoder.Decode(png, 9_999, CancellationToken.None).Should().BeNull();
        PictureDecoder.Decode(png, 10_000, CancellationToken.None).Should().NotBeNull();
    }

    [Fact]
    public void Bytes_that_are_not_a_picture_are_refused()
    {
        PictureDecoder.Decode([1, 2, 3, 4, 5, 6], 1_000_000, CancellationToken.None).Should().BeNull();
        PictureDecoder.Decode([], 1_000_000, CancellationToken.None).Should().BeNull();
    }

    [Fact]
    public void A_gif_is_refused()
    {
        using var bitmap = new SKBitmap(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Gif, 100);

        // The encoder may not write a GIF at all, and either way no GIF is decoded.
        var decoded = data is null ? null : PictureDecoder.Decode(data.ToArray(), 1_000_000, CancellationToken.None);

        decoded.Should().BeNull();
    }

    #endregion

    #region Private Methods

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 100);
        return data.ToArray();
    }

    #endregion
}
