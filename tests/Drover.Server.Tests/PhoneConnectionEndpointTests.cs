namespace Drover.Server.Tests.Phone;

/// <summary>
/// The space's phone connection through its routes over real PostgreSQL. The provider is a scripted double: this is
/// about what the routes allow and store, never about calling a phone. A tenant scope opened while the provider is
/// asked would be a bug, so the double records whether one was. Every value here is a sample.
/// </summary>
public sealed class PhoneConnectionEndpointTests(PostgresServer postgres) : ServerTestBase(postgres)
{
    #region Private Fields

    private readonly ScriptedPhoneCallerProvider scripted = new();

    #endregion

    #region Overrides

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IPhoneCallerProvider>(scripted);

    #endregion

    #region The Happy Path

    [Fact]
    public async Task Admin_can_connect_test_replace_key_and_disconnect_bland_without_returning_secret()
    {
        var owner = await SeedPerson("owner");
        var client = await SignIn(owner.Email, owner.Password);
        var key = Key();
        var newKey = Key();

        var set = await client.Put(Route(owner.SpaceId), Connect(key));
        var setBody = await set.Content.ReadAsStringAsync(Token);
        set.StatusCode.Should().Be(HttpStatusCode.OK);
        setBody.Should().Contain("\"hasKey\":true").And.NotContain(key);

        var tested = await client.Post($"{Route(owner.SpaceId)}/test", new { });
        var result = (await tested.Content.ReadFromJsonAsync<PhoneConnectionTestResponse>(Token))!;
        result.Succeeded.Should().BeTrue();
        result.Connection.Status.Should().Be("ready");
        result.Connection.TestedAt.Should().NotBeNull();

        var replaced = await client.Put($"{Route(owner.SpaceId)}/key", new ReplacePhoneKeyRequest(newKey));
        var replacedBody = await Send<PhoneConnectionResponse>(Task.FromResult(replaced), HttpStatusCode.OK);
        replacedBody.Status.Should().Be("pending");
        replacedBody.TestedAt.Should().BeNull();
        replacedBody.HasKey.Should().BeTrue();

        var retested = await client.Post($"{Route(owner.SpaceId)}/test", new { });
        (await retested.Content.ReadAsStringAsync(Token)).Should().NotContain(newKey);

        var read = await client.Get(Route(owner.SpaceId));
        var state = (await read.Content.ReadFromJsonAsync<PhoneConnectionViewResponse>(Token))!;
        state.Connection.Should().NotBeNull();
        state.Connection!.HasKey.Should().BeTrue();
        state.Connection.Status.Should().Be("ready");
        state.PhoneCallsAllowed.Should().BeTrue();
        (await read.Content.ReadAsStringAsync(Token)).Should().NotContain(newKey);

        var disconnected = await client.Delete(Route(owner.SpaceId));
        disconnected.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = (await (await client.Get(Route(owner.SpaceId))).Content.ReadFromJsonAsync<PhoneConnectionViewResponse>(Token))!;
        after.Connection.Should().BeNull();

        var bodies = new[] { set, tested, replaced, retested, read, disconnected }
            .Select(response => response.Content.ReadAsStringAsync(Token));
        (await Task.WhenAll(bodies)).Should().OnlyContain(body => !body.Contains(key) && !body.Contains(newKey));

        var audit = await ReadAudit(owner.SpaceId, owner.UserId);
        audit.Select(entry => entry.Action).Should().Equal(
            "phone_caller.connected", "phone_caller.key_replaced", "phone_caller.disconnected");
        audit.Should().OnlyContain(entry => !entry.Data.GetRawText().Contains(key) && !entry.Data.GetRawText().Contains(newKey));
        scripted.Tests.Should().OnlyContain(test => !test.ScopeOpen, "no tenant scope is open while the provider answers");
        scripted.Tests.Should().OnlyContain(test => test.Key == key || test.Key == newKey);
    }

    #endregion

    #region Who May Call

    [Fact]
    public async Task Member_can_read_connection_status_but_cannot_modify_key()
    {
        var owner = await SeedPerson("owner");
        var ownerClient = await SignIn(owner.Email, owner.Password);
        await Send<PhoneConnectionResponse>(ownerClient.Put(Route(owner.SpaceId), Connect()), HttpStatusCode.OK);
        var member = await SeedMember(owner.SpaceId, "member", MembershipRole.Member);
        var memberClient = await SignIn(member.Email, member.Password);

        var read = await Send<PhoneConnectionViewResponse>(memberClient.Get(Route(owner.SpaceId)), HttpStatusCode.OK);
        var set = await memberClient.Put(Route(owner.SpaceId), Connect(Key()));
        var replace = await memberClient.Post($"{Route(owner.SpaceId)}/key", new ReplacePhoneKeyRequest(Key()));
        var test = await memberClient.Post($"{Route(owner.SpaceId)}/test", new { });
        var disconnect = await memberClient.Delete(Route(owner.SpaceId));

        read.Connection.Should().NotBeNull();
        read.Connection!.HasKey.Should().BeTrue();
        read.PhoneCallsAllowed.Should().BeTrue();
        new[] { set.StatusCode, replace.StatusCode, test.StatusCode, disconnect.StatusCode }
            .Should().OnlyContain(status => status == HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Other_space_receives_404_on_phone_connection_routes()
    {
        var alice = await SeedPerson("alice");
        var aliceClient = await SignIn(alice.Email, alice.Password);
        await Send<PhoneConnectionResponse>(aliceClient.Put(Route(alice.SpaceId), Connect()), HttpStatusCode.OK);
        var bob = await SeedPerson("bob");
        var bobClient = await SignIn(bob.Email, bob.Password);

        var responses = new[]
        {
            await bobClient.Get(Route(alice.SpaceId)),
            await bobClient.Put(Route(alice.SpaceId), Connect()),
            await bobClient.Post($"{Route(alice.SpaceId)}/key", new ReplacePhoneKeyRequest(Key())),
            await bobClient.Post($"{Route(alice.SpaceId)}/test", new { }),
            await bobClient.Delete(Route(alice.SpaceId)),
        };
        var own = await Send<PhoneConnectionViewResponse>(bobClient.Get(Route(bob.SpaceId)), HttpStatusCode.OK);

        responses.Select(response => response.StatusCode).Should().OnlyContain(status => status == HttpStatusCode.NotFound);
        own.Connection.Should().BeNull("Bob's space has none, and Alice's is not visible from it");
    }

    #endregion

    #region Refused Requests

    [Fact]
    public async Task Connecting_with_an_unknown_kind_is_refused()
    {
        var owner = await SeedPerson("owner");
        var client = await SignIn(owner.Email, owner.Password);

        var refused = await client.Put(Route(owner.SpaceId), new SetPhoneConnectionRequest("not_a_kind", Key()));

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Title(refused)).Should().Contain("not available on this server");
    }

    [Fact]
    public async Task Connecting_without_a_key_is_refused_with_the_reason()
    {
        var owner = await SeedPerson("owner");
        var client = await SignIn(owner.Email, owner.Password);

        var refused = await client.Put(Route(owner.SpaceId), new SetPhoneConnectionRequest(ScriptedPhoneCallerProvider.ConnectionKind, null));

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Title(refused)).Should().Contain("key");
    }

    #endregion

    #region Private Methods

    private static string Route(Guid spaceId) => $"/api/spaces/{spaceId}/phone-connection";

    private static string Key() => $"test-phone-key-{Guid.NewGuid():N}";

    private static SetPhoneConnectionRequest Connect(string? key = null) =>
        new(ScriptedPhoneCallerProvider.ConnectionKind, key ?? Key());

    private static async Task<string?> Title(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("title").GetString();

    private static async Task<T> Send<T>(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        var response = await request;
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<T>(Token))!;
    }

    private async Task<ApiClient> SignIn(string email, string password)
    {
        var client = NewClient();
        (await client.SignIn(email, password)).EnsureSuccessStatusCode();
        return client;
    }

    private Task<List<AuditLogEntry>> ReadAudit(Guid spaceId, Guid userId) =>
        InSpace(spaceId, userId, services => services.GetRequiredService<DroverDbContext>().AuditLog
            .Where(entry => entry.TargetKind == AuditTargets.PhoneCaller)
            .OrderBy(entry => entry.Id)
            .ToListAsync(Token));

    private async Task<T> InSpace<T>(Guid spaceId, Guid userId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(spaceId, userId);
        await using var tenant = await scope.ServiceProvider.GetRequiredService<TenantScope>().Begin(Token);
        var result = await work(scope.ServiceProvider);
        await tenant.Commit(Token);
        return result;
    }

    #endregion
}

/// <summary>The same routes on a server whose operator turned phone calls off (deployment rule AllowPhoneCalls).</summary>
public sealed class PhoneConnectionDisabledTests(PostgresServer postgres) : ServerTestBase(postgres)
{
    #region Private Fields

    private readonly ScriptedPhoneCallerProvider scripted = new();

    #endregion

    #region Properties

    protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        [$"Drover:Policy:Rules:{nameof(DeploymentPolicy.AllowPhoneCalls)}"] = "false",
    };

    #endregion

    #region Overrides

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IPhoneCallerProvider>(scripted);

    #endregion

    #region Tests

    [Fact]
    public async Task Phone_connection_routes_refuse_when_allow_phone_calls_is_false()
    {
        var owner = await SeedPerson("owner");
        var client = await SignIn(owner.Email, owner.Password);

        var set = await client.Put(Route(owner.SpaceId), new SetPhoneConnectionRequest(ScriptedPhoneCallerProvider.ConnectionKind, Key()));
        var replaceKey = await client.Post($"{Route(owner.SpaceId)}/key", new ReplacePhoneKeyRequest(Key()));
        var test = await client.Post($"{Route(owner.SpaceId)}/test", new { });
        var disconnect = await client.Delete(Route(owner.SpaceId));
        var read = await client.Get(Route(owner.SpaceId));

        foreach (var response in new[] { set, replaceKey, test, disconnect })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Title(response)).Should().Contain(nameof(DeploymentPolicy.AllowPhoneCalls));
        }

        var state = (await read.Content.ReadFromJsonAsync<PhoneConnectionViewResponse>(Token))!;
        read.StatusCode.Should().Be(HttpStatusCode.OK);
        state.PhoneCallsAllowed.Should().BeFalse();
        state.Connection.Should().BeNull();
        scripted.Tests.Should().BeEmpty();
    }

    #endregion

    #region Private Methods

    private static string Route(Guid spaceId) => $"/api/spaces/{spaceId}/phone-connection";

    private static string Key() => $"test-phone-key-{Guid.NewGuid():N}";

    private static async Task<string?> Title(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("title").GetString();

    private async Task<ApiClient> SignIn(string email, string password)
    {
        var client = NewClient();
        (await client.SignIn(email, password)).EnsureSuccessStatusCode();
        return client;
    }

    #endregion
}
