namespace Drover.Contracts.Bots;

/// <summary>The largest edge in pixels a bot picture is drawn at, so a cleaned copy stays small.</summary>
public static class BotPicture
{
    public const int Edge = 256;
}

/// <summary>What the bot editor can offer for generated looks.</summary>
public sealed record BotLookOffer(bool GenerationAllowed, bool HasImageModel, int MaxOptions, long MaxFileBytes);

/// <summary>
/// A request for transient square options. No option is stored until the person chooses one and saves.
/// </summary>
public sealed record GenerateBotLookRequest(string Description, int Count);

/// <summary>One generated picture returned only in the response, never kept by the server.</summary>
public sealed record GeneratedBotLookOption(string Name, string MediaType, string Data);

/// <summary>The transient options for one bot look request.</summary>
public sealed record GeneratedBotLookOptions(IReadOnlyList<GeneratedBotLookOption> Options);
