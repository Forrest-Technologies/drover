namespace Drover.Adapters.Tests.Voice;

public sealed class AvatarVideoTests
{
    #region Public Methods

    [Fact]
    public void An_Annex_B_avatar_frame_becomes_a_JPEG_any_head_can_draw()
    {
        // An original 32 × 32 red test frame, encoded as a baseline H.264 keyframe.
        var accessUnit = Convert.FromBase64String(
            "AAAAAWdCwArZCWwEQAAAAwBAAAAHo8SJkgAAAAFoy4PLIAAAAWWIhAS8RigACovHAAEo2OAAL60nXXg=");
        var avatar = new AvatarVideo();

        var bytes = avatar.Decode(new EncodedVideoFrame(VideoCodec.H264, 1, 0, 1, 1, true, accessUnit));

        bytes.Should().NotBeNull();
        using var jpeg = SKBitmap.Decode(bytes);
        (jpeg.Width, jpeg.Height).Should().Be((32, 32));
        var color = jpeg.GetPixel(16, 16);
        color.Red.Should().BeGreaterThan(220);
        color.Green.Should().BeLessThan(25);
        color.Blue.Should().BeLessThan(25);
    }

    #endregion
}
