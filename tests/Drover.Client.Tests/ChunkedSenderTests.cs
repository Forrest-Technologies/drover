namespace Drover.Client.Tests;

/// <summary>The resumable sender against an in-process handler. Every byte here is made up.</summary>
public sealed class ChunkedSenderTests
{
    #region Public Methods

    [Fact]
    public async Task An_unknown_length_stream_uploads_with_memory_bounded_by_one_chunk()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Enumerable.Range(0, 20).Select(index => (byte)(index + 1)).ToArray();
        var source = new BoundStream(bytes);
        var fileId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var stored = new List<byte>();
        using var http = Http(async (request, cancellationToken) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path.EndsWith("/uploads", StringComparison.Ordinal))
            {
                return Created(sessionId);
            }

            if (request.Method == HttpMethod.Patch)
            {
                var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                stored.AddRange(body);
                return Offset(stored.Count);
            }

            if (request.Method == HttpMethod.Post && path.EndsWith("/complete", StringComparison.Ordinal))
            {
                return File(fileId, stored.Count);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var api = new DroverApi(http);
        var rules = Rules(chunkBytes: 8);

        var uploaded = await api.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "notes.txt", source, 0, rules, 1024, cancellationToken: token);

        uploaded.Id.Should().Be(fileId);
        stored.Should().Equal(bytes);
        source.LargestRead.Should().BeLessThanOrEqualTo(8);
        source.Reads.Should().BeGreaterThan(1);
    }

    [Fact]
    public async Task A_file_that_ends_inside_the_first_chunk_uses_the_single_request_route()
    {
        var token = TestContext.Current.CancellationToken;
        var shortFile = "hey"u8.ToArray();
        var lengths = new List<long?>();
        var uploads = 0;
        using var http = Http(async (request, cancellationToken) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.Contains("/uploads", StringComparison.Ordinal))
            {
                uploads++;
            }

            if (request.Method == HttpMethod.Post && path.Contains("/files", StringComparison.Ordinal))
            {
                lengths.Add(request.Content?.Headers.ContentLength);
                (await request.Content!.ReadAsByteArrayAsync(cancellationToken)).Should().Equal(shortFile);
                return File(Guid.NewGuid(), shortFile.Length);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var api = new DroverApi(http);
        using var content = new MemoryStream(shortFile);

        await api.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "notes.txt", content, 100, Rules(8), 1024, cancellationToken: token);

        uploads.Should().Be(0);
        lengths.Should().ContainSingle().Which.Should().Be(shortFile.Length);
        using var emptyHttp = Http((request, _) =>
        {
            request.RequestUri!.AbsolutePath.Should().Contain("/files");
            request.RequestUri.AbsolutePath.Should().NotContain("/uploads");
            request.Content?.Headers.ContentLength.Should().Be(0);
            return Task.FromResult(File(Guid.NewGuid(), 0));
        });
        var emptyApi = new DroverApi(emptyHttp);
        using var empty = new MemoryStream([]);
        await emptyApi.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "empty.txt", empty, 0, Rules(8), 1024, cancellationToken: token);
    }

    [Fact]
    public async Task A_lost_acknowledgement_is_settled_by_head_without_sending_the_chunk_again()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Enumerable.Range(0, 10).Select(index => (byte)index).ToArray();
        var sessionId = Guid.NewGuid();
        var committed = 0;
        var lost = false;
        var patches = new List<byte[]>();
        var heads = 0;
        using var http = Http(async (request, cancellationToken) =>
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/uploads", StringComparison.Ordinal))
            {
                return Created(sessionId);
            }

            if (request.Method == HttpMethod.Head)
            {
                heads++;
                return Offset(committed, HttpStatusCode.OK);
            }

            if (request.Method == HttpMethod.Patch)
            {
                var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                patches.Add(body);
                if (!lost)
                {
                    lost = true;
                    committed += body.Length;
                    throw new HttpRequestException("The answer was lost.");
                }

                committed += body.Length;
                return Offset(committed);
            }

            if (request.Method == HttpMethod.Post)
            {
                return File(Guid.NewGuid(), committed);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var api = new DroverApi(http);

        await api.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "notes.txt", new MemoryStream(bytes), 0, Rules(8), 1024, cancellationToken: token);

        heads.Should().Be(1);
        patches.Should().HaveCount(2);
        patches[0].Should().HaveCount(8);
        patches.Should().ContainSingle(body => body.SequenceEqual(patches[0]));
        committed.Should().Be(bytes.Length);
    }

    [Fact]
    public async Task A_resume_after_a_server_restart_continues_from_the_servers_offset()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Enumerable.Range(0, 16).Select(index => (byte)(index + 3)).ToArray();
        var sessionId = Guid.NewGuid();
        var committed = 0;
        var patches = new List<byte[]>();
        using var http = Http(async (request, cancellationToken) =>
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/uploads", StringComparison.Ordinal))
            {
                return Created(sessionId);
            }

            if (request.Method == HttpMethod.Head)
            {
                return Offset(committed, HttpStatusCode.OK);
            }

            if (request.Method == HttpMethod.Patch)
            {
                var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                var seen = patches.Count(found => found.AsSpan().SequenceEqual(body));
                patches.Add(body);
                if (seen == 0 && committed > 0)
                {
                    throw new HttpRequestException("The server restarted.");
                }

                committed += body.Length;
                return Offset(committed);
            }

            return File(Guid.NewGuid(), committed);
        });
        var api = new DroverApi(http);

        await api.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "notes.txt", new MemoryStream(bytes), bytes.Length, Rules(8), 1024, cancellationToken: token);

        patches.Should().HaveCount(3);
        patches[0].Should().Equal(bytes.AsSpan(0, 8).ToArray());
        patches.Count(body => body.AsSpan().SequenceEqual(bytes.AsSpan(0, 8))).Should().Be(1);
        patches.Count(body => body.AsSpan().SequenceEqual(bytes.AsSpan(8, 8))).Should().Be(2);
    }

    [Fact]
    public async Task An_older_server_falls_back_once()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Enumerable.Range(0, 10).Select(index => (byte)(index + 4)).ToArray();
        var posts = new List<string>();
        using var legacy = Http(async (request, cancellationToken) =>
        {
            posts.Add($"{request.Method.Method} {request.RequestUri!.AbsolutePath}");
            request.Method.Should().Be(HttpMethod.Post);
            (await request.Content!.ReadAsByteArrayAsync(cancellationToken)).Should().Equal(bytes);
            return File(Guid.NewGuid(), bytes.Length);
        });
        var legacyApi = new DroverApi(legacy);
        var guarded = new BoundStream(bytes);
        await legacyApi.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "notes.txt", guarded, bytes.Length, null, 1024, cancellationToken: token);
        posts.Should().ContainSingle().Which.Should().Contain("/files").And.NotContain("/uploads");

        posts.Clear();
        var sessionMissed = false;
        using var missing = Http(async (request, cancellationToken) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            posts.Add($"{request.Method.Method} {path}");
            if (request.Method == HttpMethod.Post && path.EndsWith("/uploads", StringComparison.Ordinal))
            {
                sessionMissed = true;
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            body.Should().Equal(bytes);
            return File(Guid.NewGuid(), body.Length);
        });
        var missingApi = new DroverApi(missing);
        await missingApi.UploadFileResumable(
            Guid.NewGuid(), Guid.NewGuid(), "notes.txt", new MemoryStream(bytes), bytes.Length, Rules(4), 1024, cancellationToken: token);
        sessionMissed.Should().BeTrue();
        posts.Count(path => path.Contains("/uploads", StringComparison.Ordinal)).Should().Be(1);
        posts.Count(path => path.StartsWith("POST ", StringComparison.Ordinal) && path.Contains("/files", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task Cancel_sends_delete()
    {
        var sessionId = Guid.NewGuid();
        using var cts = new CancellationTokenSource();
        var deleted = false;
        var patches = 0;
        using var http = Http(async (request, cancellationToken) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path.EndsWith("/uploads", StringComparison.Ordinal))
            {
                return Created(sessionId);
            }

            if (request.Method == HttpMethod.Patch)
            {
                patches++;
                if (patches == 2)
                {
                    await cts.CancelAsync();
                    throw new OperationCanceledException(cancellationToken);
                }

                return Offset(8);
            }

            if (request.Method == HttpMethod.Delete)
            {
                deleted = path.EndsWith($"/{sessionId}", StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var api = new DroverApi(http);
        var bytes = new byte[20];
        var act = () => api.UploadFileResumable(Guid.NewGuid(), Guid.NewGuid(), "notes.txt", new MemoryStream(bytes), 0, Rules(8), 1024, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        deleted.Should().BeTrue();
    }

    #endregion

    #region Private Methods

    private static AttachmentRules Rules(int chunkBytes) => new(1024, 10, true, true, UploadProtocol.Version, chunkBytes, 30, 24);

    private static HttpResponseMessage Created(Guid sessionId)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Created);
        response.Headers.TryAddWithoutValidation("Location", $"/api/spaces/{Guid.NewGuid()}/uploads/{sessionId}");
        response.Headers.TryAddWithoutValidation("Upload-Offset", "0");
        response.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
        return response;
    }

    private static HttpResponseMessage Offset(int offset, HttpStatusCode status = HttpStatusCode.NoContent)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.TryAddWithoutValidation("Upload-Offset", offset.ToString(System.Globalization.CultureInfo.InvariantCulture));
        response.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
        return response;
    }

    private static HttpResponseMessage File(Guid id, int size) =>
        new(HttpStatusCode.Created)
        {
            Content = JsonContent.Create(new FileResponse(id, "notes.txt", "text/plain", FileKinds.Text, size)),
        };

    // This client reaches only the in-process request handler.
#pragma warning disable RS0030
    private static HttpClient Http(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new UploadHandler(send)) { BaseAddress = new Uri("https://drover.test/") };
#pragma warning restore RS0030

    #endregion

    #region Nested Types

    private sealed class UploadHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class BoundStream(byte[] bytes) : Stream
    {
        #region Private Fields

        private int served;

        #endregion

        #region Properties

        public int LargestRead { get; private set; }

        public int Reads { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => throw new NotSupportedException();

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        #endregion

        #region Overrides

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;
            LargestRead = Math.Max(LargestRead, buffer.Length);
            var count = Math.Min(buffer.Length, bytes.Length - served);
            bytes.AsSpan(served, count).CopyTo(buffer.Span);
            served += count;
            return ValueTask.FromResult(count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        #endregion
    }

    #endregion
}
