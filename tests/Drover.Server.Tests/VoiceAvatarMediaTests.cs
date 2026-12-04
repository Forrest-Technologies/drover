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
    public async Task Speech_during_video_setup_does_not_close_the_avatar_session()
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        ending.CancelAfter(TimeSpan.FromSeconds(10));
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var avatar = new RecordingAvatar();
        var call = new CallAvatar(async (show, stopped) =>
        {
            await connected.Task.WaitAsync(stopped);
            await show(avatar, stopped);
        }, NullLogger.Instance);
        var running = call.Run(_ => { }, () => { }, ending.Token);

        for (var chunk = 0; chunk < 150; chunk++)
        {
            call.Speak(new byte[] { 1, 2, 3, 4, 5, 6 });
        }

        call.Interrupt();
        connected.SetResult();
        (await avatar.Speech.Reader.ReadAsync(ending.Token)).Should().OnlyContain(sample => sample == 0);
        call.Speak(new byte[] { 30, 0, 60, 0, 90, 0 });
        (await avatar.Speech.Reader.ReadAsync(ending.Token)).Should().Equal(40, 0, 80, 0);
        call.Interrupt();
        await avatar.Cleared.Task.WaitAsync(ending.Token);

        await ending.CancelAsync();
        await running;
    }

    #endregion

    #region Nested Types

    private sealed class RecordingAvatar : ILiveAvatar
    {
        #region Properties

        public Channel<byte[]> Speech { get; } = Channel.CreateUnbounded<byte[]>();

        public TaskCompletionSource Cleared { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        #endregion

        #region Interface Implementations

        public Task Speak(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken) =>
            Speech.Writer.WriteAsync(pcm.ToArray(), cancellationToken).AsTask();

        public Task Interrupt(CancellationToken cancellationToken)
        {
            Cleared.TrySetResult();
            return Task.CompletedTask;
        }

        public async IAsyncEnumerable<byte[]> Video([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            yield break;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        #endregion
    }

    #endregion
}
