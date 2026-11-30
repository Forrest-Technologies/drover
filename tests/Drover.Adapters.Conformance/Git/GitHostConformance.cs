namespace Drover.Adapters.Conformance.Git;

/// <summary>How the git host answers in a scenario. The adapter's test turns each into its host's real answer.</summary>
public enum GitHostAnswer
{
    /// <summary>Everything works: sign-in is approved, the account has repositories, credentials are issued.</summary>
    Ready,

    /// <summary>The person has not approved the sign-in yet.</summary>
    Waiting,

    /// <summary>The host asks to be polled less often.</summary>
    SlowDown,

    /// <summary>The person declined the sign-in.</summary>
    Denied,

    /// <summary>The sign-in code ran out.</summary>
    Expired,

    /// <summary>The server's access to the account was removed at the host.</summary>
    AccountGone,

    /// <summary>The host is down.</summary>
    Unavailable,

    Unreachable,

    /// <summary>The answer is not the host's JSON.</summary>
    Malformed,

    /// <summary>The operator has not set the host up.</summary>
    NotSetUp,
}


/// <summary>
/// A git host adapter aimed at a host that answers as asked. <see cref="Sent"/> is the text of every request it
/// sent, headers included, so the suite can see what left.
/// </summary>
public sealed record GitHostRig(IGitHost Host, Func<IReadOnlyList<string>> Sent);


/// <summary>
/// What every <see cref="IGitHost"/> must do. An adapter inherits this class and builds a rig for each answer, using
/// the scenario values below in its host's answers. The suite holds the promises git access rests on: a sign-in ends
/// in the accounts the person may connect, with names a credential helper may hold; credentials are short-lived and
/// narrowed as asked; no failure message or description repeats a code or a token.
/// </summary>
public abstract class GitHostConformance
{
    #region Private Fields

    /// <summary>The code the host gives the server to poll with. It must never reach a person or a message.</summary>
    public const string DeviceCode = "device-code-7f3a";

    /// <summary>The code the person types at the host.</summary>
    public const string UserCode = "WDJB-MJHT";

    /// <summary>The person's own token at the host, once they approve. It must never be kept or shown.</summary>
    public const string UserToken = "user-token-55c1";

    /// <summary>A credential the host issues.</summary>
    public const string IssuedToken = "issued-token-9b2e";

    /// <summary>The account the person may connect.</summary>
    public const string AccountId = "4242";

    /// <summary>Its name at the host, in the case the host writes it.</summary>
    public const string AccountLogin = "Barn-Works";

    /// <summary>The account's repositories, in the case the host writes them, out of order.</summary>
    public static readonly IReadOnlyList<string> RepositoryNames = ["Website", "api"];

    #endregion

    #region Properties

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    #endregion

    #region Description

    [Fact]
    public void The_host_has_a_kind_a_name_and_a_git_host()
    {
        var host = Rig(GitHostAnswer.Ready).Host;

        host.Kind.Should().MatchRegex("^[a-z][a-z0-9_]{0,31}$");
        host.DisplayName.Should().NotBeNullOrWhiteSpace();
        GitRules.IsHost(host.GitHost).Should().BeTrue();
        host.SetupProblem.Should().BeNull();
    }

    [Fact]
    public async Task A_host_that_is_not_set_up_says_what_is_missing_and_refuses_to_start()
    {
        var host = Rig(GitHostAnswer.NotSetUp).Host;

        host.SetupProblem.Should().NotBeNullOrWhiteSpace();
        var begin = () => host.BeginSignIn(Token);
        (await begin.Should().ThrowAsync<GitHostException>()).Which.Failure.Should().Be(GitHostFailure.NotSetUp);
    }

    #endregion

    #region Sign-in

    [Fact]
    public async Task A_sign_in_starts_with_an_https_address_and_a_code_for_the_person()
    {
        var step = await Rig(GitHostAnswer.Ready).Host.BeginSignIn(Token);

        step.VerificationAddress.Scheme.Should().Be(Uri.UriSchemeHttps);
        step.UserCode.Should().Be(UserCode);
        step.DeviceCode.Should().Be(DeviceCode);
        step.Interval.Should().BePositive();
        step.Lifetime.Should().BePositive().And.BeLessThanOrEqualTo(TimeSpan.FromMinutes(15));
    }

    [Theory]
    [InlineData(GitHostAnswer.Waiting, GitSignInState.Waiting)]
    [InlineData(GitHostAnswer.SlowDown, GitSignInState.SlowDown)]
    [InlineData(GitHostAnswer.Denied, GitSignInState.Refused)]
    [InlineData(GitHostAnswer.Expired, GitSignInState.Expired)]
    public async Task A_sign_in_that_is_not_approved_lists_no_accounts(GitHostAnswer answer, GitSignInState state)
    {
        var poll = await Rig(answer).Host.PollSignIn(DeviceCode, Token);

        poll.State.Should().Be(state);
        poll.Accounts.Should().BeEmpty();
    }

    [Fact]
    public async Task An_approved_sign_in_lists_the_accounts_with_names_a_helper_may_hold()
    {
        var poll = await Rig(GitHostAnswer.Ready).Host.PollSignIn(DeviceCode, Token);

        poll.State.Should().Be(GitSignInState.Done);
        var account = poll.Accounts.Should().ContainSingle().Subject;
        account.Id.Should().Be(AccountId);
        account.Login.Should().Be(AccountLogin.ToLowerInvariant());
        GitRules.IsLogin(account.Login).Should().BeTrue();
    }

    [Fact]
    public async Task The_persons_own_token_is_not_part_of_what_a_sign_in_returns()
    {
        var poll = await Rig(GitHostAnswer.Ready).Host.PollSignIn(DeviceCode, Token);

        JsonSerializer.Serialize(poll).Should().NotContain(UserToken);
        poll.ToString().Should().NotContain(UserToken);
    }

    #endregion

    #region Repositories And Credentials

    [Fact]
    public async Task Repositories_are_listed_by_lowercase_name_in_order()
    {
        var repositories = await Rig(GitHostAnswer.Ready).Host.ListRepositories(AccountId, Token);

        repositories.Select(repository => repository.Name).Should().Equal("api", "website");
    }

    [Theory]
    [InlineData(GitAccessLevel.Read)]
    [InlineData(GitAccessLevel.Write)]
    public async Task A_credential_is_issued_for_the_repositories_asked_and_expires_on_its_own(GitAccessLevel access)
    {
        var rig = Rig(GitHostAnswer.Ready);

        var credential = await rig.Host.IssueCredential(new GitCredentialRequest(AccountId, ["website"], access), Token);

        credential.Password.Should().Be(IssuedToken);
        credential.Username.Should().NotBeNullOrWhiteSpace();
        credential.ExpiresAt.Should().BeBefore(DateTimeOffset.UtcNow.AddDays(1));
        credential.ToString().Should().NotContain(IssuedToken);
        rig.Sent().Should().Contain(request => request.Contains("website", StringComparison.Ordinal), "the credential is narrowed to the repository asked");
    }

    #endregion

    #region Failures

    [Theory]
    [InlineData(GitHostAnswer.AccountGone, GitHostFailure.Refused)]
    [InlineData(GitHostAnswer.Unavailable, GitHostFailure.Unavailable)]
    [InlineData(GitHostAnswer.Unreachable, GitHostFailure.Unavailable)]
    [InlineData(GitHostAnswer.Malformed, GitHostFailure.Malformed)]
    public async Task A_failure_is_a_git_host_exception_that_repeats_no_code_or_token(GitHostAnswer answer, GitHostFailure failure)
    {
        var host = Rig(answer).Host;

        List<Func<Task>> calls = [() => host.IssueCredential(new GitCredentialRequest(AccountId, [], GitAccessLevel.Read), Token)];

        if (answer is not GitHostAnswer.AccountGone)
        {
            calls.Add(() => host.PollSignIn(DeviceCode, Token));
        }

        foreach (var call in calls)
        {
            var thrown = (await call.Should().ThrowAsync<GitHostException>()).Which;
            thrown.Failure.Should().Be(failure);
            thrown.Message.Should().NotContain(DeviceCode).And.NotContain(UserToken).And.NotContain(IssuedToken);
        }
    }

    #endregion

    #region Rig

    protected abstract GitHostRig Rig(GitHostAnswer answer);

    #endregion
}
