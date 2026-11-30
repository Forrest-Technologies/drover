namespace Drover.Server.Tests.Support;

/// <summary>
/// A git host in memory. A sign-in is approved on the first poll with <see cref="Accounts"/>; each credential is a new
/// generated value, and every request for one is kept so tests can see what was asked.
/// </summary>
public sealed class FakeGitHost : IGitHost
{
    #region Private Fields

    public const string DeviceCode = "fake-device-code-31d7";

    #endregion

    #region Properties

    public string Kind => "fakegit";

    public string DisplayName => "Test host";

    public string GitHost => "git.example.test";

    public string? SetupProblem { get; set; }

    public Uri? InstallAddress => new("https://git.example.test/apps/drover/install");

    public IReadOnlyList<GitHostAccount> Accounts { get; set; } = [new("101", "barn-works", GitAccountKind.Organization)];

    public bool Approved { get; set; } = true;

    public ConcurrentQueue<GitCredentialRequest> Requests { get; } = new();

    public ConcurrentQueue<GitCredential> Issued { get; } = new();

    #endregion

    #region Interface Implementations

    public Task<GitSignInStep> BeginSignIn(CancellationToken cancellationToken) =>
        SetupProblem is { } problem
            ? throw new GitHostException(GitHostFailure.NotSetUp, problem)
            : Task.FromResult(new GitSignInStep(new Uri("https://git.example.test/device"), "ABCD-1234", DeviceCode, TimeSpan.Zero, TimeSpan.FromMinutes(10)));

    public Task<GitSignInPoll> PollSignIn(string deviceCode, CancellationToken cancellationToken) =>
        Task.FromResult(deviceCode == DeviceCode && Approved ? new GitSignInPoll(GitSignInState.Done, Accounts) : GitSignInPoll.Waiting);

    public Task<IReadOnlyList<GitRepository>> ListRepositories(string accountId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GitRepository>>([new("api", false), new("website", true)]);

    public Task<GitCredential> IssueCredential(GitCredentialRequest request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        var credential = new GitCredential("x-access-token", $"fake-git-{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}", DateTimeOffset.UtcNow.AddHours(1));
        Issued.Enqueue(credential);
        return Task.FromResult(credential);
    }

    #endregion
}
