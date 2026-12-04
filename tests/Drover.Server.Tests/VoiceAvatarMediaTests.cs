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

    #endregion
}
