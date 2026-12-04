namespace Drover.Adapters.Tests.Voice;

public sealed class TalkingAvatarConformanceTests : LiveAvatarConformance
{
    #region Overrides

    protected override async Task<LiveAvatarUnderTest> Start(CancellationToken cancellationToken)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var connecting = new TcpClient();
        await connecting.ConnectAsync((IPEndPoint)listener.LocalEndpoint, cancellationToken);
        var accepted = await listener.AcceptTcpClientAsync(cancellationToken);

        // The managed WebSockets own these streams once created.
        var client = WebSocket.CreateFromStream(connecting.GetStream(), isServer: false, subProtocol: null,
            keepAliveInterval: Timeout.InfiniteTimeSpan);
        var provider = WebSocket.CreateFromStream(accepted.GetStream(), isServer: true, subProtocol: null,
            keepAliveInterval: Timeout.InfiniteTimeSpan);
        var key = Guid.NewGuid().ToString("N");
        var peer = new PeerConnection(new PeerConnectionOptions
        {
            LocalEndPoint = new IPEndPoint(IPAddress.Loopback, 0),
            DataChannels = false,
            AudioDirection = SdpDirection.SendOnly,
            VideoDirection = SdpDirection.SendOnly,
            VideoCodecs =
            [
                new() { Codec = VideoCodec.H264, PayloadType = 102, H264ProfileLevelId = "42e01f",
                    H264PacketizationMode = 1, H264LevelAsymmetryAllowed = true },
            ],
        });
        var wire = new ProviderWire(provider, peer);
        try
        {
            var opening = TalkingAvatarSession.Start(client, new IPEndPoint(IPAddress.Loopback, 0), key, "ava4",
                IPAddress.IsLoopback, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, cancellationToken);
            await wire.Connect(key, cancellationToken);
            var avatar = await opening;
            return new(avatar, wire, wire.Speech, wire.Interrupted, wire.ProduceFrame);
        }
        catch
        {
            client.Dispose();
            await wire.DisposeAsync();
            throw;
        }
    }

    #endregion

    #region Nested Types

    private sealed class ProviderWire(WebSocket socket, PeerConnection peer) : IAsyncDisposable
    {
        #region Public Methods

        public async Task Connect(string key, CancellationToken cancellationToken)
        {
            var start = await Read(cancellationToken);
            start.GetProperty("type").GetString().Should().Be("start");
            start.GetProperty("apiKey").GetString().Should().Be(key);
            start.GetProperty("avatar").GetString().Should().Be("ava4");
            start.GetProperty("sampleRate").GetInt32().Should().Be(16_000);
            start.GetProperty("output").GetString().Should().Be("direct");
            await Send(new { type = "ready" }, cancellationToken);

            var view = await Read(cancellationToken);
            view.GetProperty("type").GetString().Should().Be("view");
            peer.CompleteGathering();
            await Send(new
            {
                type = "view_offer",
                id = view.GetProperty("id").GetString(),
                viewId = "sample-view",
                sdp = peer.CreateOffer()
            }, cancellationToken);

            var answer = await Read(cancellationToken);
            answer.GetProperty("type").GetString().Should().Be("view_answer");
            answer.GetProperty("viewId").GetString().Should().Be("sample-view");
            peer.SetRemoteAnswer(answer.GetProperty("sdp").GetString()!);
            await Send(new { type = "view_ready", id = answer.GetProperty("id").GetString() }, cancellationToken);
            await peer.ConnectAsync(cancellationToken);
        }

        public async Task<byte[]> Speech(CancellationToken cancellationToken)
        {
            var bytes = new byte[1024];
            var result = await socket.ReceiveAsync(bytes.AsMemory(), cancellationToken);
            result.MessageType.Should().Be(WebSocketMessageType.Binary);
            result.EndOfMessage.Should().BeTrue();
            bytes.Take(12).Should().Equal(0, 0, 0, 0, 0, 0, 0, 0, 128, 62, 0, 0);
            return bytes[12..result.Count];
        }

        public async Task Interrupted(CancellationToken cancellationToken) =>
            (await Read(cancellationToken)).GetProperty("type").GetString().Should().Be("clear");

        public async Task ProduceFrame(CancellationToken cancellationToken)
        {
            // A synthetic 32 × 32 red IDR with its parameter sets in one STAP-A packet.
            var packet = Convert.FromBase64String("eAAVZ0LACtkJbARAAAADAEAAAAejxImSAAVoy4PLIAAWZYiEBLxGKAAKi8cAASjY4AAvrSddeA==");
            // The first RTP marker establishes the access-unit boundary on a fresh WebRTC connection.
            for (var timestamp = 0u; timestamp <= 12_000; timestamp += 3000)
            {
                await peer.SendVideoRtpAsync(packet, timestamp, marker: true, cancellationToken: cancellationToken);
                await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            socket.Dispose();
            await peer.DisposeAsync();
        }

        #endregion

        #region Private Methods

        private async Task<JsonElement> Read(CancellationToken cancellationToken)
        {
            var bytes = new byte[16 * 1024];
            var result = await socket.ReceiveAsync(bytes.AsMemory(), cancellationToken);
            result.MessageType.Should().Be(WebSocketMessageType.Text);
            result.EndOfMessage.Should().BeTrue();
            using var json = JsonDocument.Parse(bytes.AsMemory(0, result.Count));
            return json.RootElement.Clone();
        }

        private Task Send<T>(T message, CancellationToken cancellationToken) =>
            socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message).AsMemory(),
                WebSocketMessageType.Text, true, cancellationToken).AsTask();

        #endregion
    }

    #endregion
}
