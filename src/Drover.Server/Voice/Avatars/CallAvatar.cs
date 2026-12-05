namespace Drover.Server.Voice.Avatars;

/// <summary>Feeds only the bot's speech into the avatar, independently of the call's voice and transcript.</summary>
internal sealed class CallAvatar(
    Func<Func<ILiveAvatar, CancellationToken, Task>, CancellationToken, Task> open,
    ILogger logger)
{
    #region Private Fields

    private readonly Channel<ReadOnlyMemory<byte>> sound = Channel.CreateBounded<ReadOnlyMemory<byte>>(
        new BoundedChannelOptions(100) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    private bool streamingAudio;

    #endregion

    #region Public Methods

    public void Speak(ReadOnlyMemory<byte> pcm)
    {
        if (!pcm.IsEmpty && Volatile.Read(ref streamingAudio))
        {
            Add(pcm);
        }
    }

    public void Interrupt()
    {
        if (Volatile.Read(ref streamingAudio))
        {
            Add(ReadOnlyMemory<byte>.Empty);
        }
    }

    public async Task Run(Action<byte[]> show, Action unavailable, CancellationToken cancellationToken)
    {
        try
        {
            await open((avatar, stopped) => Stream(avatar, show, stopped), cancellationToken);
        }
        catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug("The call ended its avatar session ({Reason})", stopped.GetType().Name);
        }
        catch (Exception problem)
        {
            // Provider exceptions can carry credentials and response bodies. Only log the exception type.
            logger.LogWarning("The live avatar stopped ({Reason})", problem.GetType().Name);
        }
        finally
        {
            sound.Writer.TryComplete();
            if (!cancellationToken.IsCancellationRequested)
            {
                unavailable();
            }
        }
    }

    #endregion

    #region Private Methods

    private void Add(ReadOnlyMemory<byte> pcm)
    {
        if (!sound.Writer.TryWrite(pcm))
        {
            // An avatar that falls behind would show the wrong words. Let this avatar drain and close.
            sound.Writer.TryComplete();
        }
    }

    private async Task Stream(ILiveAvatar avatar, Action<byte[]> show, CancellationToken cancellationToken)
    {
        using var streaming = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Audio already sent to the caller while video was opening cannot be synchronized afterward.
        Volatile.Write(ref streamingAudio, true);
        var speech = SendSpeech(avatar, streaming.Token);
        var video = ReadVideo(avatar, show, streaming.Token);
        try
        {
            await await Task.WhenAny(speech, video);
        }
        finally
        {
            Volatile.Write(ref streamingAudio, false);
            await streaming.CancelAsync();
            try
            {
                await Task.WhenAll(speech, video);
            }
            catch (OperationCanceledException stopped) when (streaming.IsCancellationRequested)
            {
                logger.LogDebug("The avatar stream has stopped ({Reason})", stopped.GetType().Name);
            }
        }
    }

    private async Task SendSpeech(ILiveAvatar avatar, CancellationToken cancellationToken)
    {
        var resample = new AvatarPcm();
        // A short silence lets the service show a face before the first answer.
        await avatar.Speak(new byte[3200], cancellationToken);
        await foreach (var pcm in sound.Reader.ReadAllAsync(cancellationToken))
        {
            if (pcm.IsEmpty)
            {
                resample.Reset();
                await avatar.Interrupt(cancellationToken);

                continue;
            }

            if (resample.FromCall(pcm.Span) is { Length: > 0 } input)
            {
                await avatar.Speak(input, cancellationToken);
            }
        }
    }

    private static async Task ReadVideo(
        ILiveAvatar avatar,
        Action<byte[]> show,
        CancellationToken cancellationToken)
    {
        using var firstFrame = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        firstFrame.CancelAfter(TimeSpan.FromSeconds(15));
        await foreach (var frame in avatar.Video(firstFrame.Token))
        {
            firstFrame.CancelAfter(Timeout.InfiniteTimeSpan);
            show(frame);
        }
    }

    #endregion
}
