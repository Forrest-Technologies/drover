namespace Drover.Domain.Git;

/// <summary>
/// What account names, repository names and access lists may be. Each check returns the sentence a person is told,
/// or null when the input is fine. The names matter beyond tidiness: they are written into the credential helper's
/// shell text, so only characters with no meaning to a shell are allowed.
/// </summary>
public static partial class GitRules
{
    #region Properties

    public const string LoginPattern = "^[a-z0-9](?:[a-z0-9-]{0,38})$";

    public const string RepositoryPattern = "^[a-z0-9._-]{1,100}$";

    public const string HostPattern = "^[a-z0-9](?:[a-z0-9.-]{0,251}[a-z0-9])?$";

    public const int MaxLoginCharacters = 39;

    public const int MaxRepositoryCharacters = 100;

    /// <summary>The most repositories one bot may be given by name in one account. More than this is every repository.</summary>
    public const int MaxRepositories = 100;

    /// <summary>The most bots one account may be given to.</summary>
    public const int MaxBots = 200;

    #endregion

    #region Public Methods

    public static bool IsLogin(string login) => ValidLogin().IsMatch(login);

    public static bool IsHost(string host) => ValidHost().IsMatch(host);

    public static string? RepositoriesProblem(IReadOnlyList<string> repositories)
    {
        if (repositories.Count > MaxRepositories)
        {
            return $"Choose at most {MaxRepositories} repositories, or give every repository.";
        }

        return repositories.FirstOrDefault(name => !ValidRepository().IsMatch(name)) is { } bad
            ? $"{bad} is not a repository name. Use the name without the owner, such as website."
            : null;
    }

    /// <summary>A repository name as stored: trimmed, lowercased, without a trailing <c>.git</c>.</summary>
    public static string NormalizeRepository(string name)
    {
        var trimmed = name.Trim().ToLowerInvariant();
        return trimmed.EndsWith(".git", StringComparison.Ordinal) ? trimmed[..^4] : trimmed;
    }

    #endregion

    #region Private Methods

    [GeneratedRegex(LoginPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ValidLogin();

    [GeneratedRegex(RepositoryPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ValidRepository();

    [GeneratedRegex(HostPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ValidHost();

    #endregion
}
