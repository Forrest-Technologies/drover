namespace Drover.Engine.Tests.Git;

/// <summary>Git sign-ins held in memory: who may read one, how often the host is asked, and when one ends.</summary>
public sealed class GitSignInsTests
{
    #region Private Fields

    private static readonly Guid spaceId = Guid.CreateVersion7();

    private static readonly Guid userId = Guid.CreateVersion7();

    private readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-11-30T12:00:00Z", CultureInfo.InvariantCulture));

    private readonly ScriptedHost host = new();

    #endregion

    #region Polling

    [Fact]
    public async Task The_host_is_asked_at_most_once_per_interval_however_often_the_person_looks()
    {
        var signIns = SignIns();
        var begun = await signIns.Begin(spaceId, userId, host.Kind, Token);

        await signIns.Check(spaceId, userId, begun.AttemptId, Token);
        host.Polls.Should().Be(0, "the interval has not passed");
        time.Advance(TimeSpan.FromSeconds(5));
        await signIns.Check(spaceId, userId, begun.AttemptId, Token);
        await signIns.Check(spaceId, userId, begun.AttemptId, Token);

        host.Polls.Should().Be(1);
    }

    [Fact]
    public async Task A_slow_down_lengthens_the_wait()
    {
        var signIns = SignIns();
        var begun = await signIns.Begin(spaceId, userId, host.Kind, Token);
        host.Next = GitSignInPoll.SlowDown;
        time.Advance(TimeSpan.FromSeconds(5));
        await signIns.Check(spaceId, userId, begun.AttemptId, Token);
        host.Next = GitSignInPoll.Waiting;

        time.Advance(TimeSpan.FromSeconds(9));
        await signIns.Check(spaceId, userId, begun.AttemptId, Token);
        host.Polls.Should().Be(1, "five seconds were added to the wait");
        time.Advance(TimeSpan.FromSeconds(1));
        await signIns.Check(spaceId, userId, begun.AttemptId, Token);

        host.Polls.Should().Be(2);
    }

    [Fact]
    public async Task A_code_that_runs_out_ends_the_sign_in_without_asking_the_host()
    {
        var signIns = SignIns();
        var begun = await signIns.Begin(spaceId, userId, host.Kind, Token);

        time.Advance(TimeSpan.FromMinutes(16));
        var look = await signIns.Check(spaceId, userId, begun.AttemptId, Token);

        look.State.Should().Be(GitSignInState.Expired);
        host.Polls.Should().Be(0);
    }

    #endregion

    #region Choosing

    [Fact]
    public async Task An_approved_sign_in_offers_its_accounts_to_its_own_person_for_ten_minutes()
    {
        var signIns = SignIns();
        var begun = await signIns.Begin(spaceId, userId, host.Kind, Token);
        host.Next = new GitSignInPoll(GitSignInState.Done, [new GitHostAccount("7", "barn-works", GitAccountKind.Organization)]);
        time.Advance(TimeSpan.FromSeconds(5));

        var look = await signIns.Check(spaceId, userId, begun.AttemptId, Token);

        look.State.Should().Be(GitSignInState.Done);
        signIns.Choice(spaceId, userId, begun.AttemptId, "7").Should().NotBeNull();
        signIns.Choice(spaceId, Guid.CreateVersion7(), begun.AttemptId, "7").Should().BeNull("another person cannot use it");
        signIns.Choice(Guid.CreateVersion7(), userId, begun.AttemptId, "7").Should().BeNull("another space cannot use it");
        signIns.Choice(spaceId, userId, begun.AttemptId, "8").Should().BeNull("only accounts the host listed");
        (await signIns.Check(spaceId, Guid.CreateVersion7(), begun.AttemptId, Token)).State.Should().BeNull();
        time.Advance(GitSignIns.ChoiceLifetime);
        signIns.Choice(spaceId, userId, begun.AttemptId, "7").Should().BeNull("the choice ran out");
    }

    [Fact]
    public async Task Starting_again_ends_the_earlier_sign_in()
    {
        var signIns = SignIns();
        var first = await signIns.Begin(spaceId, userId, host.Kind, Token);

        await signIns.Begin(spaceId, userId, host.Kind, Token);

        (await signIns.Check(spaceId, userId, first.AttemptId, Token)).State.Should().BeNull();
    }

    [Fact]
    public async Task A_host_that_is_not_set_up_or_not_offered_refuses_with_a_sentence()
    {
        var signIns = SignIns();
        host.SetupProblem = "Set the app up first.";

        (await signIns.Begin(spaceId, userId, host.Kind, Token)).Problem.Should().Be("Set the app up first.");
        (await signIns.Begin(spaceId, userId, "nowhere", Token)).Problem.Should().Be("That git host is not offered on this server.");
    }

    #endregion

    #region Private Methods

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private GitSignIns SignIns() => new([host], time, NullLogger<GitSignIns>.Instance);

    #endregion

    #region Nested Types

    private sealed class ScriptedHost : IGitHost
    {
        #region Properties

        public string Kind => "scripted";

        public string DisplayName => "Scripted";

        public string GitHost => "git.example.test";

        public string? SetupProblem { get; set; }

        public Uri? InstallAddress => null;

        public GitSignInPoll Next { get; set; } = GitSignInPoll.Waiting;

        public int Polls { get; private set; }

        #endregion

        #region Interface Implementations

        public Task<GitSignInStep> BeginSignIn(CancellationToken cancellationToken) =>
            Task.FromResult(new GitSignInStep(new Uri("https://git.example.test/device"), "ABCD-1234", "device", TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15)));

        public Task<GitSignInPoll> PollSignIn(string deviceCode, CancellationToken cancellationToken)
        {
            Polls++;
            return Task.FromResult(Next);
        }

        public Task<IReadOnlyList<GitRepository>> ListRepositories(string accountId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GitRepository>>([]);

        public Task<GitCredential> IssueCredential(GitCredentialRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        #endregion
    }

    #endregion
}
