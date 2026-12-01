namespace Drover.Client;

/// <summary>
/// Resumable uploads. A server that does not advertise the exchange, or that answers the old route, still takes the
/// whole file in one request. Bytes already accepted are never sent again, and a dropped answer is settled by asking
/// how far the server got.
/// </summary>
public sealed partial class DroverApi
{
    #region Private Fields

    private const int MaxAttempts = 3;

    #endregion

    #region Public Methods

    /// <summary>
    /// Uploads a conversation file in pieces when <paramref name="rules"/> names this exchange, and in one request
    /// otherwise. <paramref name="size"/> is zero when the length is not known. Cancelling <paramref name="cancellationToken"/>
    /// drops an upload that already has an id.
    /// </summary>
    public Task<FileResponse> UploadFileResumable(
        Guid spaceId,
        Guid threadId,
        string name,
        Stream content,
        long size,
        AttachmentRules? rules,
        long maxBytes,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) =>
        UploadResumable<FileResponse>(
            $"{Space(spaceId)}/threads/{threadId}/uploads?name={Uri.EscapeDataString(name)}",
            $"{Space(spaceId)}/threads/{threadId}/files?name={Uri.EscapeDataString(name)}",
            $"{Space(spaceId)}/uploads",
            content,
            size,
            rules?.UploadProtocol,
            rules?.UploadChunkBytes,
            maxBytes,
            progress,
            cancellationToken);

    /// <summary>
    /// Uploads a shared project file in pieces when <paramref name="rules"/> names this exchange, and in one request
    /// otherwise. <paramref name="size"/> is zero when the length is not known.
    /// </summary>
    public Task<ProjectFileResponse> UploadProjectFileResumable(
        Guid spaceId,
        Guid projectId,
        string name,
        Stream content,
        long size,
        FileRules? rules,
        long maxBytes,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) =>
        UploadResumable<ProjectFileResponse>(
            $"{Space(spaceId)}/projects/{projectId}/uploads?name={Uri.EscapeDataString(name)}",
            $"{Space(spaceId)}/projects/{projectId}/files?name={Uri.EscapeDataString(name)}",
            $"{Space(spaceId)}/uploads",
            content,
            size,
            rules?.UploadProtocol,
            rules?.UploadChunkBytes,
            maxBytes,
            progress,
            cancellationToken);

    #endregion

    #region Private Methods

    private async Task<T> UploadResumable<T>(
        string createPath,
        string legacyPath,
        string uploads,
        Stream content,
        long size,
        string? protocol,
        int? advertisedChunk,
        long maxBytes,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        if (protocol != UploadProtocol.Version || advertisedChunk is not > 0)
        {
            return size > 0
                ? await SendFile<T>(legacyPath, new ProgressContent(content, size, progress), cancellationToken)
                : await BufferAndSendFile<T>(legacyPath, content, maxBytes, progress, cancellationToken);
        }

        var chunkBytes = advertisedChunk.Value;
        var buffer = new byte[chunkBytes];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var first = await ReadChunk(content, buffer, cancellationToken);
        if (first > 0)
        {
            hash.AppendData(buffer.AsSpan(0, first));
        }

        if (first < chunkBytes)
        {
            var exact = buffer.AsSpan(0, first).ToArray();
            using var single = new MemoryStream(exact, 0, exact.Length, writable: false);
            return await SendFile<T>(legacyPath, new ProgressContent(single, exact.Length, progress), cancellationToken);
        }

        var pending = buffer.AsSpan(0, first).ToArray();
        var pendingStart = 0L;
        Guid? session = null;
        try
        {
            var opened = await OpenSession(createPath, size, cancellationToken);
            if (opened.Fallback)
            {
                var prefixed = new PrefixedStream(pending, content);
                return size > 0
                    ? await SendFile<T>(legacyPath, new ProgressContent(prefixed, size, progress), cancellationToken)
                    : await BufferAndSendFile<T>(legacyPath, prefixed, maxBytes, progress, cancellationToken);
            }

            session = opened.Id;
            var offset = 0L;
            while (true)
            {
                await SendChunk(uploads, session.Value, pending, pendingStart, cancellationToken);
                offset = pendingStart + pending.Length;
                progress?.Report(offset);
                if (size > 0 && offset >= size)
                {
                    break;
                }

                var read = await ReadChunk(content, buffer, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer.AsSpan(0, read));
                pending = buffer.AsSpan(0, read).ToArray();
                pendingStart = offset;
            }

            var digest = Convert.ToHexStringLower(hash.GetHashAndReset());
            return await Finish<T>(uploads, session.Value, offset, digest, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (session is { } id)
            {
                await AbortQuietly(uploads, id);
            }

            throw;
        }
    }

    private async Task<(bool Fallback, Guid Id)> OpenSession(
        string createPath,
        long size,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var opened = await PostSession(createPath, size, attempt, cancellationToken);
            if (!opened.Again)
            {
                return (opened.Fallback, opened.Id);
            }
        }

        throw new DroverApiException(HttpStatusCode.ServiceUnavailable, "The upload did not start.");
    }

    private async Task<(bool Fallback, Guid Id, bool Again)> PostSession(
        string createPath,
        long size,
        int attempt,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, createPath);
            request.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
            if (size > 0)
            {
                request.Headers.TryAddWithoutValidation("Upload-Length", size.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                request.Headers.TryAddWithoutValidation("Upload-Defer-Length", "1");
            }

            AddToken(request);
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
            {
                return (true, Guid.Empty, false);
            }

            if (response.StatusCode == HttpStatusCode.Created)
            {
                return (false, ReadSessionId(response), false);
            }

            if (ShouldRetry(response) && attempt < MaxAttempts)
            {
                await Wait(response, cancellationToken);
                return (false, Guid.Empty, true);
            }

            throw await DroverApiException.From(response, cancellationToken);
        }
        catch (HttpRequestException lost) when (attempt < MaxAttempts)
        {
            return LostPost(lost);
        }
    }

    private static (bool Fallback, Guid Id, bool Again) LostPost(HttpRequestException lost) =>
        (false, Guid.Empty, lost is not null);

    private async Task SendChunk(
        string uploads,
        Guid sessionId,
        byte[] bytes,
        long start,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (await TrySendChunk(uploads, sessionId, bytes, start, attempt, cancellationToken))
            {
                return;
            }
        }

        throw new DroverApiException(HttpStatusCode.Conflict, "The upload cannot continue from this point.");
    }

    private async Task<bool> TrySendChunk(
        string uploads,
        Guid sessionId,
        byte[] bytes,
        long start,
        int attempt,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await Patch(uploads, sessionId, bytes, start, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return true;
            }

            if (response.StatusCode != HttpStatusCode.Conflict)
            {
                if (ShouldRetry(response) && attempt < MaxAttempts)
                {
                    await Wait(response, cancellationToken);
                    return false;
                }

                throw await DroverApiException.From(response, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException lost)
        {
            return await Settled(lost, uploads, sessionId, start, bytes.Length, cancellationToken);
        }
        catch (HttpRequestException lost)
        {
            return await Settled(lost, uploads, sessionId, start, bytes.Length, cancellationToken);
        }

        return await ChunkLanded(uploads, sessionId, start, bytes.Length, cancellationToken);
    }

    private async Task<bool> Settled(
        Exception lost,
        string uploads,
        Guid sessionId,
        long start,
        int count,
        CancellationToken cancellationToken) =>
        lost is OperationCanceledException or HttpRequestException
            && await ChunkLanded(uploads, sessionId, start, count, cancellationToken);

    private async Task<HttpResponseMessage> Patch(
        string uploads,
        Guid sessionId,
        byte[] bytes,
        long start,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"{uploads}/{sessionId}");
        var body = new ByteArrayContent(bytes);
        body.Headers.TryAddWithoutValidation("Content-Type", "application/offset+octet-stream");
        request.Content = body;
        request.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
        request.Headers.TryAddWithoutValidation("Upload-Offset", start.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("Upload-Chunk-Length", bytes.Length.ToString(CultureInfo.InvariantCulture));
        var checksum = Convert.ToBase64String(SHA256.HashData(bytes));
        request.Headers.TryAddWithoutValidation("Upload-Checksum", $"sha256 {checksum}");
        AddToken(request);
        return await http.SendAsync(request, cancellationToken);
    }

    private async Task<bool> ChunkLanded(
        string uploads,
        Guid sessionId,
        long start,
        int count,
        CancellationToken cancellationToken)
    {
        var offset = await HeadOffset(uploads, sessionId, cancellationToken);
        if (offset == start + count)
        {
            return true;
        }

        if (offset == start)
        {
            return false;
        }

        throw new DroverApiException(HttpStatusCode.Conflict, "The upload cannot continue from this point.");
    }

    private async Task<long> HeadOffset(string uploads, Guid sessionId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"{uploads}/{sessionId}");
        request.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
        AddToken(request);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await DroverApiException.From(response, cancellationToken);
        }

        if (!response.Headers.TryGetValues("Upload-Offset", out var values)
            || !long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var offset))
        {
            throw new DroverApiException(response.StatusCode, "The server did not say how far the upload got.");
        }

        return offset;
    }

    private async Task<T> Finish<T>(
        string uploads,
        Guid sessionId,
        long length,
        string sha256,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var finished = await PostComplete<T>(uploads, sessionId, length, sha256, attempt, cancellationToken);
            if (finished.Value is { } value)
            {
                return value;
            }
        }

        throw new DroverApiException(HttpStatusCode.ServiceUnavailable, "The upload did not finish.");
    }

    private async Task<(T? Value, bool Again)> PostComplete<T>(
        string uploads,
        Guid sessionId,
        long length,
        string sha256,
        int attempt,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{uploads}/{sessionId}/complete");
            request.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
            request.Content = JsonContent.Create(new UploadCompletion(length, sha256), options: json);
            AddToken(request);
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK)
            {
                return (await Read<T>(response, cancellationToken), false);
            }

            if (ShouldRetry(response) && attempt < MaxAttempts)
            {
                await Wait(response, cancellationToken);
                return (default, true);
            }

            throw await DroverApiException.From(response, cancellationToken);
        }
        catch (HttpRequestException lost) when (attempt < MaxAttempts)
        {
            return LostCompletion<T>(lost);
        }
    }

    private static (T? Value, bool Again) LostCompletion<T>(HttpRequestException lost) => (default, lost is not null);

    private async Task AbortQuietly(string uploads, Guid sessionId)
    {
        _ = await TryAbort(uploads, sessionId);
    }

    private async Task<bool> TryAbort(string uploads, Guid sessionId)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{uploads}/{sessionId}");
            request.Headers.TryAddWithoutValidation(UploadProtocol.Header, UploadProtocol.Version);
            AddToken(request);
            using var response = await http.SendAsync(request, CancellationToken.None);
            return response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound or HttpStatusCode.Gone;
        }
        catch (DroverApiException lost)
        {
            return Noted(lost);
        }
        catch (HttpRequestException lost)
        {
            return Noted(lost);
        }
    }

    private static bool Noted(Exception lost) => lost is DroverApiException or HttpRequestException;

    private static async Task<int> ReadChunk(Stream content, byte[] buffer, CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = await content.ReadAsync(buffer.AsMemory(filled), cancellationToken);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled;
    }

    private static Guid ReadSessionId(HttpResponseMessage response)
    {
        var location = response.Headers.Location?.OriginalString;
        if (location is null && response.Headers.TryGetValues("Location", out var values))
        {
            location = values.FirstOrDefault();
        }

        var idText = location?.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (!Guid.TryParse(idText, out var id))
        {
            throw new DroverApiException(response.StatusCode, "The server did not name the upload.");
        }

        return id;
    }

    private static bool ShouldRetry(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Accepted
        || (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
            && response.Headers.Contains("Retry-After"));

    private static async Task Wait(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var seconds = response.StatusCode == HttpStatusCode.Accepted ? 2 : 0;
        if (response.Headers.TryGetValues("Retry-After", out var values)
            && int.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            seconds = parsed;
        }

        if (seconds > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 60)), cancellationToken);
        }
    }

    private void AddToken(HttpRequestMessage request)
    {
        if (AntiforgeryToken is { Length: > 0 } token)
        {
            request.Headers.TryAddWithoutValidation(AntiforgeryHeader, token);
        }
    }

    #endregion

    #region Nested Types

    /// <summary>The bytes already read, then the rest of the source. Disposing this does not dispose the rest.</summary>
    private sealed class PrefixedStream(byte[] prefix, Stream rest) : Stream
    {
        #region Private Fields

        private int served;

        #endregion

        #region Properties

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => served;
            set => throw new NotSupportedException();
        }

        #endregion

        #region Overrides

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var copied = CopyPrefix(buffer);
            if (copied == buffer.Length)
            {
                return copied;
            }

            return copied + rest.Read(buffer[copied..]);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var copied = CopyPrefix(buffer.Span);
            if (copied == buffer.Length)
            {
                return copied;
            }

            return copied + await rest.ReadAsync(buffer[copied..], cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        #endregion

        #region Private Methods

        private int CopyPrefix(Span<byte> buffer)
        {
            var remaining = prefix.Length - served;
            if (remaining <= 0 || buffer.Length == 0)
            {
                return 0;
            }

            var count = Math.Min(remaining, buffer.Length);
            prefix.AsSpan(served, count).CopyTo(buffer);
            served += count;
            return count;
        }

        #endregion
    }

    #endregion
}
