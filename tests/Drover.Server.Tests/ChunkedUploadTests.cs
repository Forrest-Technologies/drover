namespace Drover.Server.Tests;

/// <summary>
/// Resumable uploads over HTTP. A class limit of 1000 staged bytes makes the mid-stream refusal cheap. Every name
/// here is a sample.
/// </summary>
public sealed class ChunkedUploadTests(PostgresServer postgres) : ServerTestBase(postgres)
{
    #region Private Fields

    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool holdFirstSave;

    private bool failNextSave;

    #endregion

    #region Properties

    protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["Drover:SignInRateLimit:PermitLimit"] = "1000",
        ["Drover:Policy:Rules:MaxStagedUploadBytesPerMember"] = "1000",
    };

    #endregion

    #region Public Methods

    [Fact]
    public async Task An_unknown_length_upload_is_stored_whole_and_charged_once()
    {
        var (client, spaceId, threadId) = await Conversation();
        var bytes = "hello world!"u8.ToArray();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        var offset = 0;
        foreach (var part in new[] { bytes[..4], bytes[4..8], bytes[8..] })
        {
            var response = await Patch(client, spaceId, sessionId, offset, part);
            response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Token));
            offset += part.Length;
            Offset(response).Should().Be(offset);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var created = await Complete(client, spaceId, sessionId, bytes.Length, hash);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Token));
        var file = (await created.Content.ReadFromJsonAsync<FileResponse>(Token))!;
        var again = await Complete(client, spaceId, sessionId, bytes.Length, hash);
        again.StatusCode.Should().Be(HttpStatusCode.OK, await again.Content.ReadAsStringAsync(Token));
        (await again.Content.ReadFromJsonAsync<FileResponse>(Token))!.Id.Should().Be(file.Id);
        (await Stored(spaceId)).Should().Be(bytes.Length);
        (await Download(client, spaceId, file.Id)).Should().Equal(bytes);
    }

    [Fact]
    public async Task A_known_length_over_the_limit_is_refused_at_create_and_reserves_nothing()
    {
        var (client, spaceId, threadId) = await Conversation();
        var before = await Stored(spaceId);
        var response = await client.Exchange(
            HttpMethod.Post,
            $"{Space(spaceId)}/threads/{threadId}/uploads?name=big.bin",
            headers:
            [
                (UploadProtocol.Header, UploadProtocol.Version),
                ("Upload-Length", $"{DeploymentPolicy.SelfHostedMaxFileBytes + 1L}"),
            ]);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await Refusal(response)).Should().Be(FileRefusals.TooLarge);
        (await Stored(spaceId)).Should().Be(before);
        (await Count(spaceId, "upload_sessions")).Should().Be(0);
    }

    [Fact]
    public async Task A_repeated_last_chunk_is_accepted_once()
    {
        var (client, spaceId, threadId) = await Conversation();
        var bytes = "note"u8.ToArray();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        var first = await Patch(client, spaceId, sessionId, 0, bytes);
        first.StatusCode.Should().Be(HttpStatusCode.NoContent, await first.Content.ReadAsStringAsync(Token));
        var again = await Patch(client, spaceId, sessionId, 0, bytes);
        again.StatusCode.Should().Be(HttpStatusCode.NoContent, await again.Content.ReadAsStringAsync(Token));
        Offset(again).Should().Be(bytes.Length);
        (await Stored(spaceId)).Should().Be(bytes.Length);
    }

    [Fact]
    public async Task Two_writers_at_one_offset_leave_the_committed_bytes_intact()
    {
        var (client, spaceId, threadId) = await Conversation();
        var bytes = "note"u8.ToArray();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        holdFirstSave = true;
        try
        {
            var first = Patch(client, spaceId, sessionId, 0, bytes);
            await entered.Task.WaitAsync(Token);
            var busy = await Patch(client, spaceId, sessionId, 0, bytes);
            busy.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await Refusal(busy)).Should().Be(FileRefusals.UploadBusy);
            Offset(busy).Should().Be(0);
            release.TrySetResult();
            var stored = await first;
            stored.StatusCode.Should().Be(HttpStatusCode.NoContent, await stored.Content.ReadAsStringAsync(Token));
            Offset(stored).Should().Be(bytes.Length);
        }
        finally
        {
            release.TrySetResult();
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var created = await Complete(client, spaceId, sessionId, bytes.Length, hash);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Token));
        var file = (await created.Content.ReadFromJsonAsync<FileResponse>(Token))!;
        (await Download(client, spaceId, file.Id)).Should().Equal(bytes);
    }

    [Fact]
    public async Task A_bad_chunk_checksum_keeps_the_offset_and_releases_the_attempt()
    {
        var (client, spaceId, threadId) = await Conversation();
        var first = "note"u8.ToArray();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        (await Patch(client, spaceId, sessionId, 0, first)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var bad = await client.Exchange(
            HttpMethod.Patch,
            Session(spaceId, sessionId),
            Chunk([1, 2, 3, 4]),
            headers:
            [
                (UploadProtocol.Header, UploadProtocol.Version),
                ("Upload-Offset", "4"),
                ("Upload-Chunk-Length", "4"),
                ("Upload-Checksum", $"sha256 {Convert.ToBase64String(SHA256.HashData([9, 9, 9, 9]))}"),
            ]);
        bad.StatusCode.Should().Be((HttpStatusCode)460);
        (await Refusal(bad)).Should().Be(FileRefusals.ChecksumMismatch);
        Offset(bad).Should().Be(first.Length);
        (await Stored(spaceId)).Should().Be(first.Length);
    }

    [Fact]
    public async Task A_limit_reached_mid_stream_leaves_nothing_staged()
    {
        var (client, spaceId, threadId) = await Conversation();
        var before = await Stored(spaceId);
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        var first = new byte[600];
        (await Patch(client, spaceId, sessionId, 0, first)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var second = await Patch(client, spaceId, sessionId, 600, new byte[600]);
        second.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Refusal(second)).Should().Be(FileRefusals.StagedFull);
        (await Stored(spaceId)).Should().Be(before);
        (await Count(spaceId, "files")).Should().Be(0);
    }

    [Fact]
    public async Task A_wrong_final_hash_or_length_publishes_nothing()
    {
        var (client, spaceId, threadId) = await Conversation();
        var bytes = "note"u8.ToArray();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        (await Patch(client, spaceId, sessionId, 0, bytes)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var flipped = hash[^1] == 'a' ? $"{hash[..^1]}b" : $"{hash[..^1]}a";
        var wrongHash = await Complete(client, spaceId, sessionId, bytes.Length, flipped);
        wrongHash.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Refusal(wrongHash)).Should().Be(FileRefusals.HashMismatch);
        (await Stored(spaceId)).Should().Be(0);
        (await Count(spaceId, "files")).Should().Be(0);

        var other = await OpenDeferred(client, spaceId, threadId);
        (await Patch(client, spaceId, other, 0, bytes)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var wrongLength = await Complete(client, spaceId, other, bytes.Length + 1, hash);
        wrongLength.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Refusal(wrongLength)).Should().Be(FileRefusals.LengthMismatch);
        (await Stored(spaceId)).Should().Be(0);
        (await Count(spaceId, "files")).Should().Be(0);
    }

    [Fact]
    public async Task A_repeated_completion_returns_the_same_file()
    {
        var (client, spaceId, threadId) = await Conversation();
        var bytes = "note"u8.ToArray();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        (await Patch(client, spaceId, sessionId, 0, bytes)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var created = await Complete(client, spaceId, sessionId, bytes.Length, hash);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<FileResponse>(Token))!.Id;
        var again = await Complete(client, spaceId, sessionId, bytes.Length, hash);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        (await again.Content.ReadFromJsonAsync<FileResponse>(Token))!.Id.Should().Be(id);
        (await Stored(spaceId)).Should().Be(bytes.Length);
    }

    [Fact]
    public async Task Another_persons_upload_id_answers_404()
    {
        var (client, spaceId, threadId) = await Conversation();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        var member = await SeedMember(spaceId, $"member-{Guid.NewGuid():N}", MembershipRole.Member);
        var other = await SignIn(member.Email, member.Password);
        var response = await other.Exchange(HttpMethod.Head, Session(spaceId, sessionId), token: false);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.Contains("Upload-Offset").Should().BeFalse();
        response.Headers.Contains("Upload-Expires").Should().BeFalse();
    }

    [Fact]
    public async Task A_session_from_another_space_answers_404()
    {
        var (client, spaceId, threadId) = await Conversation();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        var stranger = await SeedPerson($"stranger-{Guid.NewGuid():N}");
        var other = await SignIn(stranger.Email, stranger.Password);
        var response = await other.Exchange(HttpMethod.Head, Session(stranger.SpaceId, sessionId), token: false);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.Contains("Upload-Offset").Should().BeFalse();
        response.Headers.Contains("Upload-Expires").Should().BeFalse();
        _ = client;
    }

    [Fact]
    public async Task A_cookie_caller_without_the_antiforgery_token_is_refused()
    {
        var (client, spaceId, threadId) = await Conversation();
        var created = await client.Exchange(
            HttpMethod.Post,
            $"{Space(spaceId)}/threads/{threadId}/uploads?name=notes.txt",
            token: false,
            headers: [(UploadProtocol.Header, UploadProtocol.Version), ("Upload-Defer-Length", "1")]);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        var patched = await client.Exchange(
            HttpMethod.Patch,
            Session(spaceId, sessionId),
            Chunk([1, 2, 3, 4]),
            token: false,
            headers:
            [
                (UploadProtocol.Header, UploadProtocol.Version),
                ("Upload-Offset", "0"),
                ("Upload-Chunk-Length", "4"),
                ("Upload-Checksum", $"sha256 {Convert.ToBase64String(SHA256.HashData([1, 2, 3, 4]))}"),
            ]);
        patched.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var completed = await client.Exchange(
            HttpMethod.Post,
            $"{Session(spaceId, sessionId)}/complete",
            JsonContent.Create(new UploadCompletion(0, new string('a', 64))),
            token: false,
            headers: [(UploadProtocol.Header, UploadProtocol.Version)]);
        completed.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var deleted = await client.Exchange(
            HttpMethod.Delete,
            Session(spaceId, sessionId),
            token: false,
            headers: [(UploadProtocol.Header, UploadProtocol.Version)]);
        deleted.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_project_upload_after_fifteen_idle_minutes_does_not_reclaim_a_session()
    {
        var (client, spaceId, threadId) = await Conversation();
        var staged = new byte[200];
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        (await Patch(client, spaceId, sessionId, 0, staged)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Stored(spaceId)).Should().Be(staged.Length);
        Time.Advance(TimeSpan.FromMinutes(16));
        var project = await CreateProject(client, spaceId);
        var projectBytes = "project"u8.ToArray();
        var uploaded = await client.PostContent(
            $"{Space(spaceId)}/projects/{project.Id}/files?name=note.txt",
            Text(projectBytes));
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created, await uploaded.Content.ReadAsStringAsync(Token));
        (await Stored(spaceId)).Should().Be(staged.Length + projectBytes.Length);
        var head = await client.Exchange(HttpMethod.Head, Session(spaceId, sessionId), token: false);
        head.StatusCode.Should().Be(HttpStatusCode.OK);
        Offset(head).Should().Be(staged.Length);
        _ = threadId;
    }

    [Fact]
    public async Task A_storage_failure_answers_503_storage_unavailable()
    {
        var (client, spaceId, threadId) = await Conversation();
        var sessionId = await OpenDeferred(client, spaceId, threadId);
        failNextSave = true;
        var failed = await Patch(client, spaceId, sessionId, 0, "note"u8.ToArray());
        failed.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await Refusal(failed)).Should().Be(FileRefusals.StorageUnavailable);
        (await Stored(spaceId)).Should().Be(0);
        var head = await client.Exchange(HttpMethod.Head, Session(spaceId, sessionId), token: false);
        head.StatusCode.Should().Be(HttpStatusCode.OK);
        Offset(head).Should().Be(0);
        (await Count(spaceId, "files")).Should().Be(0);
    }

    #endregion

    #region Private Methods

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IModelClientProvider>(_ => new ScriptedModelProvider(new ScriptedModel()));
        services.AddSingleton<IFileStore>(new HoldingStore(this, new LocalFileStore(DroverFactory.FilesPath(KeyRingPath))));
    }

    private static string Space(Guid spaceId) => $"/api/spaces/{spaceId}";

    private static string Session(Guid spaceId, Guid sessionId) => $"{Space(spaceId)}/uploads/{sessionId}";

    private async Task<(ApiClient Client, Guid SpaceId, Guid ThreadId)> Conversation()
    {
        var person = await SeedPerson($"owner-{Guid.NewGuid():N}");
        var client = await SignIn(person.Email, person.Password);
        var connection = await Read<ModelConnectionSummary>(await client.Post(
            $"{Space(person.SpaceId)}/model-connections",
            new CreateModelConnectionRequest(ScriptedModelProvider.ConnectionKind, "Scripted", null, null, "scripted")));
        var bot = await Read<BotSummary>(await client.Post(
            $"{Space(person.SpaceId)}/bots",
            new CreateBotRequest("Helper", "Answer briefly.", connection.Id, null)));
        var thread = await Read<ThreadSummary>(await client.Put($"{Space(person.SpaceId)}/bots/{bot.Id}/main-thread"));
        return (client, person.SpaceId, thread.Id);
    }

    private async Task<ApiClient> SignIn(string email, string password)
    {
        var client = NewClient();
        (await client.SignIn(email, password)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Token);
        response.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonSerializer.Deserialize<T>(body, JsonSerializerOptions.Web)!;
    }

    private static async Task<Guid> OpenDeferred(ApiClient client, Guid spaceId, Guid threadId)
    {
        var response = await client.Exchange(
            HttpMethod.Post,
            $"{Space(spaceId)}/threads/{threadId}/uploads?name=notes.txt",
            headers: [(UploadProtocol.Header, UploadProtocol.Version), ("Upload-Defer-Length", "1")]);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
        return Guid.Parse(response.Headers.Location!.ToString().Split('/').Last());
    }

    private static Task<HttpResponseMessage> Patch(ApiClient client, Guid spaceId, Guid sessionId, long offset, byte[] bytes) =>
        client.Exchange(
            HttpMethod.Patch,
            Session(spaceId, sessionId),
            Chunk(bytes),
            headers:
            [
                (UploadProtocol.Header, UploadProtocol.Version),
                ("Upload-Offset", offset.ToString(CultureInfo.InvariantCulture)),
                ("Upload-Chunk-Length", bytes.Length.ToString(CultureInfo.InvariantCulture)),
                ("Upload-Checksum", $"sha256 {Convert.ToBase64String(SHA256.HashData(bytes))}"),
            ]);

    private static ByteArrayContent Chunk(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.TryAddWithoutValidation("Content-Type", "application/offset+octet-stream");
        return content;
    }

    private static ByteArrayContent Text(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.TryAddWithoutValidation("Content-Type", "text/plain");
        return content;
    }

    private static Task<HttpResponseMessage> Complete(ApiClient client, Guid spaceId, Guid sessionId, long length, string hash) =>
        client.Exchange(
            HttpMethod.Post,
            $"{Session(spaceId, sessionId)}/complete",
            JsonContent.Create(new UploadCompletion(length, hash)),
            headers: [(UploadProtocol.Header, UploadProtocol.Version)]);

    private static long Offset(HttpResponseMessage response) =>
        long.Parse(response.Headers.GetValues("Upload-Offset").Single(), CultureInfo.InvariantCulture);

    private static async Task<string?> Refusal(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        return body.TryGetProperty("refusal", out var value) ? value.GetString() : null;
    }

    private async Task<long> Stored(Guid spaceId) => await Scalar(spaceId, "select stored_file_bytes from spaces where id = @id");

    private async Task<long> Count(Guid spaceId, string table) =>
        await Scalar(spaceId, $"select count(*) from {table} where space_id = @id");

    private async Task<long> Scalar(Guid spaceId, string sql)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", spaceId);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Token), CultureInfo.InvariantCulture);
    }

    private static async Task<byte[]> Download(ApiClient client, Guid spaceId, Guid fileId)
    {
        var response = await client.Get($"{Space(spaceId)}/files/{fileId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadAsByteArrayAsync(Token);
    }

    private static async Task<ProjectSummary> CreateProject(ApiClient client, Guid spaceId)
    {
        var response = await client.Post($"{Space(spaceId)}/projects", new CreateProjectRequest("Notes"));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<ProjectSummary>(Token))!;
    }

    #endregion

    #region Nested Types

    private sealed class HoldingStore(ChunkedUploadTests test, IFileStore inner) : IFileStore
    {
        #region Public Methods

        public async Task Save(Guid spaceId, string storageKey, Stream content, CancellationToken cancellationToken)
        {
            if (test.failNextSave)
            {
                test.failNextSave = false;
                throw new FileStorageUnavailableException(new IOException("The disk is full."));
            }

            if (test.holdFirstSave)
            {
                test.holdFirstSave = false;
                test.entered.TrySetResult();
                await test.release.Task.WaitAsync(cancellationToken);
            }

            await inner.Save(spaceId, storageKey, content, cancellationToken);
        }

        public Task<Stream?> Open(Guid spaceId, string storageKey, CancellationToken cancellationToken) =>
            inner.Open(spaceId, storageKey, cancellationToken);

        public Task Delete(Guid spaceId, string storageKey, CancellationToken cancellationToken) =>
            inner.Delete(spaceId, storageKey, cancellationToken);

        #endregion
    }

    #endregion
}
