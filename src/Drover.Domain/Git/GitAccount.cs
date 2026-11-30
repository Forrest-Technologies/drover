namespace Drover.Domain.Git;

/// <summary>
/// An account at a git host that a space has connected, such as a GitHub organization. No credential is stored with
/// it: the host issues a short-lived one per use from the operator's registration. Who may use it is
/// <see cref="GitAccess"/>.
/// </summary>
public sealed class GitAccount : ISpaceOwned
{
    #region Properties

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SpaceId { get; set; }

    /// <summary>The host's <see cref="IGitHost.Kind"/>, such as <c>github</c>.</summary>
    public required string Host { get; set; }

    /// <summary>The host's id for this server's access to the account.</summary>
    public required string ExternalId { get; set; }

    /// <summary>The account's name at the host, lowercased, as <see cref="GitRules.LoginPattern"/> allows.</summary>
    public required string Login { get; set; }

    public GitAccountKind Kind { get; set; }

    public Guid ConnectedByUserId { get; set; }

    public DateTimeOffset ConnectedAt { get; set; }

    #endregion

    #region Public Methods

    public override string ToString() => $"{nameof(GitAccount)} {Host}/{Login}";

    #endregion
}
