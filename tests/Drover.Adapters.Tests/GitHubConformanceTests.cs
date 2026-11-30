namespace Drover.Adapters.Tests;

/// <summary>
/// The GitHub git host against hand-written answers in the shape of GitHub's documented REST and device-flow
/// responses, offline. No real GitHub produced them.
/// </summary>
public sealed class GitHubConformanceTests : GitHostConformance
{
    #region Private Fields

    private const string ClientId = "Iv23-test-client";

    private static readonly RSA appKey = RSA.Create(2048);

    #endregion

    #region Rig

    protected override GitHostRig Rig(GitHostAnswer answer) => Build(answer, clientSecret: string.Empty).Rig;

    /// <summary>A host with the app set up, unless the answer says it is not, and the requests it sent.</summary>
    internal static (GitHostRig Rig, ConcurrentQueue<HttpRequestMessage> Requests, ConcurrentQueue<string> Bodies) Build(GitHostAnswer answer, string clientSecret)
    {
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        var bodies = new ConcurrentQueue<string>();
        var sent = new ConcurrentQueue<string>();
        var handler = new ScriptedHandler(async (request, _, cancellationToken) =>
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            requests.Enqueue(request);
            bodies.Enqueue(body);
            sent.Enqueue($"{request.Method} {request.RequestUri} {request.Headers} {body}");
            return Answer(answer, request);
        });
        var options = new GitHubOptions
        {
            ClientId = answer is GitHostAnswer.NotSetUp ? string.Empty : ClientId,
            ClientSecret = clientSecret,
            PrivateKey = appKey.ExportRSAPrivateKeyPem(),
            AppSlug = "drover-test",
        };
        var host = new GitHubHost(
            new FixtureHttpClientFactory(handler),
            new SettableOptions<GitHubOptions>(options),
            TimeProvider.System,
            NullLogger<GitHubHost>.Instance);
        return (new GitHostRig(host, () => [.. sent]), requests, bodies);
    }

    #endregion

    #region Wire

    [Fact]
    public async Task The_app_proves_itself_with_a_short_token_signed_by_its_key()
    {
        var (rig, requests, _) = Build(GitHostAnswer.Ready, string.Empty);

        await rig.Host.IssueCredential(new GitCredentialRequest(AccountId, [], GitAccessLevel.Read), TestContext.Current.CancellationToken);

        var jwt = requests.Should().ContainSingle().Subject.Headers.Authorization!.Parameter!;
        var parts = jwt.Split('.');
        parts.Should().HaveCount(3);
        appKey.VerifyData(
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
            Base64Url.DecodeFromChars(parts[2]),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1).Should().BeTrue();
        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        claims.RootElement.GetProperty("iss").GetString().Should().Be(ClientId);
        (claims.RootElement.GetProperty("exp").GetInt64() - claims.RootElement.GetProperty("iat").GetInt64()).Should().BeLessThanOrEqualTo(600);
    }

    [Fact]
    public async Task Write_access_asks_for_contents_and_pull_requests_and_nothing_more()
    {
        var (rig, requests, bodies) = Build(GitHostAnswer.Ready, string.Empty);

        await rig.Host.IssueCredential(new GitCredentialRequest(AccountId, ["website"], GitAccessLevel.Write), TestContext.Current.CancellationToken);

        requests.Single().RequestUri!.AbsolutePath.Should().Be($"/app/installations/{AccountId}/access_tokens");
        var body = JsonNode.Parse(bodies.Single())!;
        body["repositories"]!.AsArray().Select(node => node!.GetValue<string>()).Should().Equal("website");
        body["permissions"]!.AsObject().Select(pair => $"{pair.Key}={pair.Value}").Should()
            .BeEquivalentTo("contents=write", "pull_requests=write", "metadata=read");
    }

    [Fact]
    public async Task Read_access_for_every_repository_names_none()
    {
        var (rig, _, bodies) = Build(GitHostAnswer.Ready, string.Empty);

        await rig.Host.IssueCredential(new GitCredentialRequest(AccountId, [], GitAccessLevel.Read), TestContext.Current.CancellationToken);

        var body = JsonNode.Parse(bodies.Single())!.AsObject();
        body.ContainsKey("repositories").Should().BeFalse();
        body["permissions"]!.AsObject().Select(pair => $"{pair.Key}={pair.Value}").Should().BeEquivalentTo("contents=read", "metadata=read");
    }

    [Fact]
    public async Task The_persons_token_reads_their_installations_and_is_then_revoked()
    {
        var (rig, requests, _) = Build(GitHostAnswer.Ready, clientSecret: TestKeys.Generate());

        await rig.Host.PollSignIn(DeviceCode, TestContext.Current.CancellationToken);

        var withUserToken = requests.Where(request => request.Headers.Authorization?.Parameter == UserToken).ToList();
        withUserToken.Should().ContainSingle().Which.RequestUri!.AbsolutePath.Should().Be("/user/installations");
        requests.Last().Method.Should().Be(HttpMethod.Delete);
        requests.Last().RequestUri!.AbsolutePath.Should().Be($"/applications/{ClientId}/token");
    }

    [Fact]
    public async Task Without_the_apps_secret_the_persons_token_is_left_to_expire()
    {
        var (rig, requests, _) = Build(GitHostAnswer.Ready, string.Empty);

        await rig.Host.PollSignIn(DeviceCode, TestContext.Current.CancellationToken);

        requests.Should().NotContain(request => request.Method == HttpMethod.Delete);
    }

    [Fact]
    public void The_install_page_is_the_apps_own()
    {
        Build(GitHostAnswer.Ready, string.Empty).Rig.Host.InstallAddress.Should()
            .Be(new Uri("https://github.com/apps/drover-test/installations/new"));
    }

    #endregion

    #region Answers

    private static HttpResponseMessage Answer(GitHostAnswer answer, HttpRequestMessage request)
    {
        switch (answer)
        {
            case GitHostAnswer.Unreachable:
                throw new HttpRequestException("No route to GitHub.");
            case GitHostAnswer.Unavailable:
                return ScriptedHandler.Json(HttpStatusCode.ServiceUnavailable, "{}");
            case GitHostAnswer.Malformed:
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>maintenance</html>", Encoding.UTF8, "text/html") };
        }

        return (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("POST", "/login/device/code") => ScriptedHandler.Json(
                HttpStatusCode.OK,
                $$"""{"device_code":"{{DeviceCode}}","user_code":"{{UserCode}}","verification_uri":"https://github.com/login/device","expires_in":899,"interval":5}"""),
            ("POST", "/login/oauth/access_token") => ScriptedHandler.Json(HttpStatusCode.OK, Poll(answer)),
            ("GET", "/user/installations") => ScriptedHandler.Json(
                HttpStatusCode.OK,
                $$$"""{"total_count":1,"installations":[{"id":{{{AccountId}}},"account":{"login":"{{{AccountLogin}}}","type":"Organization"}}]}"""),
            ("POST", var path) when path == $"/app/installations/{AccountId}/access_tokens" => answer is GitHostAnswer.AccountGone
                ? ScriptedHandler.Json(HttpStatusCode.NotFound, """{"message":"Not Found"}""")
                : ScriptedHandler.Json(
                    HttpStatusCode.Created,
                    $$"""{"token":"{{IssuedToken}}","expires_at":"{{DateTimeOffset.UtcNow.AddHours(1):yyyy-MM-ddTHH:mm:ssZ}}"}"""),
            ("GET", "/installation/repositories") => ScriptedHandler.Json(
                HttpStatusCode.OK,
                $$"""{"total_count":2,"repositories":[{"name":"{{RepositoryNames[0]}}","private":true},{"name":"{{RepositoryNames[1]}}","private":false}]}"""),
            ("DELETE", _) => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => ScriptedHandler.Json(HttpStatusCode.NotFound, """{"message":"Not Found"}"""),
        };
    }

    private static string Poll(GitHostAnswer answer) => answer switch
    {
        GitHostAnswer.Waiting => """{"error":"authorization_pending"}""",
        GitHostAnswer.SlowDown => """{"error":"slow_down","interval":10}""",
        GitHostAnswer.Denied => """{"error":"access_denied"}""",
        GitHostAnswer.Expired => """{"error":"expired_token"}""",
        _ => $$"""{"access_token":"{{UserToken}}","token_type":"bearer","scope":""}""",
    };

    #endregion
}
