namespace Drover.Contracts.Git;

/// <summary>
/// A git host this server knows: whether its operator set it up, and if not, what is missing in plain words.
/// <see cref="InstallAddress"/> is where a person adds this server's app to another account at the host.
/// </summary>
public sealed record GitHostSummary(string Kind, string DisplayName, string GitHost, string? SetupProblem, string? InstallAddress);

/// <summary>A bot's use of a connected account. An empty repository list means every repository the account lets this server reach.</summary>
public sealed record GitBotAccessResponse(Guid BotId, string BotName, string Access, IReadOnlyList<string> Repositories);

/// <summary>A connected account at a git host, with the bots that may use it. No credential is stored for it.</summary>
public sealed record GitAccountResponse(
    Guid Id,
    string Host,
    string HostName,
    string Login,
    string Kind,
    string? ConnectedBy,
    DateTimeOffset ConnectedAt,
    IReadOnlyList<GitBotAccessResponse> Bots);

/// <summary>Everything the git setup screen shows: the hosts this server offers and the space's connected accounts.</summary>
public sealed record GitOverview(IReadOnlyList<GitHostSummary> Hosts, IReadOnlyList<GitAccountResponse> Accounts);
