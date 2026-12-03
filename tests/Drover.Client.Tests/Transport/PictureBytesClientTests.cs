namespace Drover.Client.Tests.Transport;

/// <summary>
/// A picture's address is the placeholder host plus the file route, and nothing but the client's handler turns that
/// into the real server with the person's sign-in. These read a picture's bytes through the same client, the way the
/// native avatar does, and fail while the bytes are fetched any other way.
/// </summary>
public sealed class PictureBytesClientTests
{
    #region Public Methods

    [Fact]
    public async Task A_picture_address_is_sent_to_the_server_with_the_bearer()
    {
        var spaceId = Guid.CreateVersion7();
        var fileId = Guid.CreateVersion7();
        var picture = new byte[] { 1, 2, 3, 4, 5 };
        var transport = new RecordingTransport(picture);
        using var native = Open(new SavedSession());
        var api = Api(native, transport);
        var address = api.FileAddress(spaceId, fileId);
        address.Should().StartWith(AppRequests.Placeholder.ToString(), "the address names no real server");

        var bytes = await api.ReadPictureBytes(address, 1024, TestContext.Current.CancellationToken);

        bytes.Should().Equal(picture);
        var request = transport.Pictures.Should().ContainSingle().Subject;
        request.Host.Should().Be("drover.example.test", "the placeholder host is rewritten to the server");
        request.Path.Should().Be($"/api/spaces/{spaceId}/files/{fileId}");
        request.Bearer.Should().Be(transport.AccessToken);
    }

    [Fact]
    public async Task A_picture_larger_than_the_bound_is_refused_whatever_the_server_says_it_is()
    {
        var transport = new RecordingTransport(new byte[600]) { SendsLength = false };
        using var native = Open(new SavedSession());
        var api = Api(native, transport);
        var address = api.FileAddress(Guid.CreateVersion7(), Guid.CreateVersion7());

        var read = () => api.ReadPictureBytes(address, 500, TestContext.Current.CancellationToken);

        (await read.Should().ThrowAsync<DroverApiException>())
            .Which.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task A_picture_the_server_says_is_larger_than_the_bound_is_refused_before_it_is_read()
    {
        var transport = new RecordingTransport(new byte[600]);
        using var native = Open(new SavedSession());
        var api = Api(native, transport);
        var address = api.FileAddress(Guid.CreateVersion7(), Guid.CreateVersion7());

        var read = () => api.ReadPictureBytes(address, 500, TestContext.Current.CancellationToken);

        (await read.Should().ThrowAsync<DroverApiException>())
            .Which.Refusal.Should().Be(FileRefusals.TooLarge);
        transport.BytesRead.Should().Be(0);
    }

    [Fact]
    public async Task An_address_that_is_not_on_the_server_is_not_fetched()
    {
        var transport = new RecordingTransport([1]);
        using var native = Open(new SavedSession());
        var api = Api(native, transport);

        var read = () => api.ReadPictureBytes("https://elsewhere.example.test/api/spaces/x/files/y", 1024, TestContext.Current.CancellationToken);

        await read.Should().ThrowAsync<ArgumentException>();
        transport.Pictures.Should().BeEmpty("a picture off the server never receives the person's sign-in");
    }

    [Fact]
    public async Task A_refused_picture_reports_the_status()
    {
        var transport = new RecordingTransport([1]) { Status = HttpStatusCode.NotFound };
        using var native = Open(new SavedSession());
        var api = Api(native, transport);
        var address = api.FileAddress(Guid.CreateVersion7(), Guid.CreateVersion7());

        var read = () => api.ReadPictureBytes(address, 1024, TestContext.Current.CancellationToken);

        (await read.Should().ThrowAsync<DroverApiException>())
            .Which.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion

    #region Private Methods

    private static NativeSession Open(SavedSession storage) =>
        new(storage, TimeProvider.System, NullLogger<NativeSession>.Instance);

    private static DroverApi Api(NativeSession session, RecordingTransport transport)
    {
        var server = new ServerAddress();
        server.Set(new Uri("https://drover.example.test/"));

        // The banned constructor guards outbound calls in the product. This client reaches only the recording handler.
#pragma warning disable RS0030
        return new DroverApi(new HttpClient(new AppRequests(server, session, transport)) { BaseAddress = AppRequests.Placeholder });
#pragma warning restore RS0030
    }

    #endregion

    #region Nested Types

    private sealed record PictureRequest(string Host, string Path, string? Bearer);

    private sealed class RecordingTransport(byte[] picture) : HttpMessageHandler
    {
        #region Private Fields

        private readonly byte[] picture = picture;

        #endregion

        #region Properties

        public string AccessToken { get; } = Guid.NewGuid().ToString("N");

        public List<PictureRequest> Pictures { get; } = [];

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        public bool SendsLength { get; init; } = true;

        public int BytesRead { get; private set; }

        #endregion

        #region Overrides

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/native/refresh")
            {
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new NativeSessionTokens(AccessToken, Guid.NewGuid().ToString("N"), 600)),
                    });
            }

            Pictures.Add(new PictureRequest(
                request.RequestUri.Host,
                request.RequestUri.AbsolutePath,
                request.Headers.Authorization?.Parameter));
            var body = new CountingStream(picture, read => BytesRead += read);
            HttpContent content = SendsLength
                ? new StreamContent(body)
                : new ChunkedContent(body);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = content });
        }

        #endregion
    }

    /// <summary>A body whose length the response does not tell, as a chunked response gives none.</summary>
    private sealed class ChunkedContent(Stream stream) : HttpContent
    {
        #region Overrides

        protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
            await stream.CopyToAsync(target);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Stream CreateContentReadStream(CancellationToken cancellationToken) => stream;

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(stream);

        #endregion
    }

    private sealed class CountingStream(byte[] bytes, Action<int> counted) : MemoryStream(bytes)
    {
        #region Overrides

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            counted(read);
            return read;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = base.Read(buffer.Span);
            counted(read);
            return ValueTask.FromResult(read);
        }

        #endregion
    }

    private sealed class SavedSession : ISecureStorage
    {
        #region Properties

        public string? Value { get; private set; } = Guid.NewGuid().ToString("N");

        #endregion

        #region Interface Implementations

#pragma warning disable DRV0001 // Matches the storage API used by the linked transport.
        public Task<string?> GetAsync(string key) => Task.FromResult(Value);

        public Task SetAsync(string key, string value)
        {
            Value = value;
            return Task.CompletedTask;
        }
#pragma warning restore DRV0001

        public bool Remove(string key)
        {
            Value = null;
            return true;
        }

        #endregion
    }

    #endregion
}
