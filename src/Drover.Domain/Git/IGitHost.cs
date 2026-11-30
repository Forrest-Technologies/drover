namespace Drover.Domain.Git;

/// <summary>
/// A git hosting service a space connects accounts from, such as GitHub. A person signs in once to prove they may use
/// an account; no token of theirs is kept. Afterwards the host issues short-lived credentials for one bot's chosen
/// repositories and access level, minted from the operator's own registration with the host.
/// Failures are <see cref="GitHostException"/>; no vendor type leaves the adapter.
/// </summary>
public interface IGitHost
{
    /// <summary>The stored name of this host, such as <c>github</c>.</summary>
    string Kind { get; }

    /// <summary>The name a person reads, such as <c>GitHub</c>.</summary>
    string DisplayName { get; }

    /// <summary>The host name git talks to over HTTPS, such as <c>github.com</c>.</summary>
    string GitHost { get; }

    /// <summary>What the operator has not set up yet, in plain words, or null when the host is ready.</summary>
    string? SetupProblem { get; }

    /// <summary>Where a person adds this server's registration to another account on the host, when the host has such a page.</summary>
    Uri? InstallAddress { get; }

    /// <summary>Starts a device sign-in: the person opens an address and types a code there.</summary>
    Task<GitSignInStep> BeginSignIn(CancellationToken cancellationToken);

    /// <summary>
    /// Asks once whether the person has approved. When they have, the result lists the accounts they may connect and
    /// the person's own token is dropped.
    /// </summary>
    Task<GitSignInPoll> PollSignIn(string deviceCode, CancellationToken cancellationToken);

    /// <summary>The repositories this server may reach in an account, by name without the owner.</summary>
    Task<IReadOnlyList<GitRepository>> ListRepositories(string accountId, CancellationToken cancellationToken);

    /// <summary>A credential for exactly these repositories and this access level, which expires on its own.</summary>
    Task<GitCredential> IssueCredential(GitCredentialRequest request, CancellationToken cancellationToken);
}
