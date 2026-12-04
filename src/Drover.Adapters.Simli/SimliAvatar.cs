namespace Drover.Adapters.Simli;

/// <summary>Connects Simli signaling to tryAGI's provider-independent avatar and WebRTC interfaces.</summary>
internal sealed class SimliAvatar(
    ClientWebSocket wire,
    SimliPeerSocket signaling,
    PeerConnection peer,
    ILogger logger) : IRealtimeAvatarClient
{
    #region Private Fields

    private readonly CancellationTokenSource ended = new();

    private Task listening = Task.CompletedTask;

    #endregion

    #region Properties

    public bool IsConnected => signaling.IsConnected && peer.State is PeerConnectionState.Connected;

    #endregion

    #region Public Methods

    public static async Task<IRealtimeAvatarClient> Connect(
        SimliRestClient api,
        string faceId,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var token = await api.StartAudioToVideoSessionComposeTokenPostAsync(
            faceId,
            handleSilence: true,
            audioInputFormat: "pcm16",
            cancellationToken: cancellationToken);
        if (string.IsNullOrWhiteSpace(token.SessionToken))
        {
            throw new InvalidOperationException("Simli did not issue a session token.");
        }

        using var route = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        await route.ConnectAsync(new IPEndPoint(new IPAddress([1, 1, 1, 1]), 53), cancellationToken);
        var bind = new IPEndPoint(((IPEndPoint)route.LocalEndPoint!).Address, 0);
        var peer = new PeerConnection(new PeerConnectionOptions
        {
            LocalEndPoint = bind,
            DataChannels = false,
            AudioDirection = SdpDirection.ReceiveOnly,
            VideoDirection = SdpDirection.ReceiveOnly,
            VideoCodecs =
            [
                new()
                {
                    Codec = VideoCodec.H264,
                    PayloadType = 102,
                    H264ProfileLevelId = "42e01f",
                    H264PacketizationMode = 1,
                    H264LevelAsymmetryAllowed = true,
                },
            ],
        });
        var wire = new ClientWebSocket();
        var signaling = new SimliPeerSocket(wire);
        var avatar = new SimliAvatar(wire, signaling, peer, logger);

        try
        {
            await signaling.ConnectAsync(token.SessionToken, enableSfu: false, cancellationToken: cancellationToken);
            await signaling.SendOfferAsync(peer.CreateOffer(), cancellationToken);
            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            avatar.listening = avatar.Listen(connected);
            await connected.Task.WaitAsync(cancellationToken);
            return avatar;
        }
        catch
        {
            await avatar.DisposeAsync();
            throw;
        }
    }

    public Task ClearAudio(CancellationToken cancellationToken) => signaling.SendClearBufferAsync(cancellationToken);

    #endregion

    #region Interface Implementations

    public Task SendTextAsync(string text, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Simli uses PCM audio.");

    public Task SendAudioAsync(ReadOnlyMemory<byte> pcm16Audio, CancellationToken cancellationToken = default) =>
        signaling.SendAudioAsync(pcm16Audio, cancellationToken);

    public async IAsyncEnumerable<AvatarVideoFrame> ReceiveVideoFramesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var receiving = CancellationTokenSource.CreateLinkedTokenSource(ended.Token, cancellationToken);
        await foreach (var frame in peer.ReceiveVideoAsync(receiving.Token))
        {
            yield return new AvatarVideoFrame(frame.Payload, frame.Codec.ToString(), frame.Timestamp);
        }
    }

    public async IAsyncEnumerable<AvatarAudioFrame> ReceiveAudioFramesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var receiving = CancellationTokenSource.CreateLinkedTokenSource(ended.Token, cancellationToken);
        await foreach (var frame in peer.ReceiveAudioAsync(receiving.Token))
        {
            yield return new AvatarAudioFrame(frame.Payload, "OPUS", 20);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseSignaling();
        await ended.CancelAsync();
        await listening;
        await using (peer)
        {
            await signaling.DisposeAsync();
        }

        ended.Dispose();
    }

    #endregion

    #region Private Methods

    private async Task CloseSignaling()
    {
        try
        {
            if (wire.State is WebSocketState.Open)
            {
                using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await wire.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, closing.Token);
            }
        }
        catch (Exception closed) when (closed is OperationCanceledException or WebSocketException
            or InvalidOperationException or IOException)
        {
            logger.LogDebug("Avatar signaling could not close cleanly ({Reason})", closed.GetType().Name);
        }
        finally
        {
            // The SDK can otherwise wait indefinitely for a close response from the remote socket.
            wire.Abort();
        }
    }

    private async Task Listen(TaskCompletionSource connected)
    {
        try
        {
            await foreach (var message in signaling.ReceiveEventsAsync(ended.Token))
            {
                if (message.Type is SimliEventType.Answer && message.Sdp is { } answer && !connected.Task.IsCompleted)
                {
                    peer.SetRemoteAnswer(answer);
                    await peer.ConnectAsync(ended.Token);
                    connected.TrySetResult();
                }
                else if (message.IsError || message.Type is SimliEventType.Stop
                    || message.RawText?.StartsWith("STOP ", StringComparison.OrdinalIgnoreCase) is true)
                {
                    break;
                }
            }
        }
        catch (Exception error) when (error is IOException or WebSocketException or OperationCanceledException
            or FormatException or InvalidOperationException or SocketException or ArgumentException
            or NotSupportedException or TimeoutException or CryptographicException)
        {
            logger.LogDebug("Avatar signaling stopped ({Reason})", error.GetType().Name);
            connected.TrySetException(error);
        }
        finally
        {
            connected.TrySetException(new IOException("Simli ended the signaling session."));
            await ended.CancelAsync();
        }
    }

    #endregion
}
