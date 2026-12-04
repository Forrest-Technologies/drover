namespace Drover.Server.Tests;

public sealed class VoiceAvatarMediaTests
{
    #region Public Methods

    [Fact]
    public void Pcm_conversion_keeps_its_phase_across_call_frames_and_resets_on_an_interrupt()
    {
        var resample = new AvatarPcm();
        byte[] first = [0, 0, 60, 0];
        byte[] second = [120, 0, 180, 0, 240, 0, 44, 1, 104, 1];

        resample.FromCall(first).Should().BeEmpty();
        resample.FromCall(second).Should().Equal(20, 0, 100, 0, 200, 0, 24, 1);
        resample.Reset();
        resample.FromCall(first).Should().BeEmpty();
        resample.FromCall([120, 0]).Should().Equal(20, 0, 100, 0);
    }

    [Fact]
    public void An_Annex_B_avatar_frame_becomes_a_JPEG_any_head_can_draw()
    {
        // An original 32 × 32 red test frame, encoded as a baseline H.264 keyframe.
        var accessUnit = Convert.FromBase64String(
            "AAAAAWdCwArZCWwEQAAAAwBAAAAHo8SJkgAAAAFoy4PLIAAAAWWIhAS8RigACovHAAEo2OAAL60nXXg=");
        var avatar = new AvatarVideo();

        var bytes = avatar.Decode(new AvatarVideoFrame(accessUnit, "H264", 0));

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
