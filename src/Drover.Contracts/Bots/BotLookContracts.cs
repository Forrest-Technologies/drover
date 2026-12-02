namespace Drover.Contracts.Bots;

/// <summary>The largest edge in pixels a bot picture is drawn at, so a cleaned copy stays small.</summary>
public static class BotPicture
{
    public const int Edge = 256;
}

/// <summary>What the bot editor can offer for generated looks.</summary>
public sealed record BotLookOffer(bool GenerationAllowed, bool HasImageModel, int MaxOptions, long MaxFileBytes)
{
    public IReadOnlyList<BotLookModel> ImageModels { get; init; } = [];

    public IReadOnlyList<BotLookProvider> Providers { get; init; } = [];
}

/// <summary>An available image model, in automatic preference order.</summary>
public sealed record BotLookModel(Guid ConnectionId, string Model, string DisplayName, string ConnectionName);

/// <summary>An offered provider with an image adapter.</summary>
public sealed record BotLookProvider(string Kind, string DisplayName);

/// <summary>
/// A request for transient square options. No option is stored until the person chooses one and saves.
/// </summary>
public sealed record GenerateBotLookRequest(string Description, int Count)
{
    public Guid? ConnectionId { get; init; }

    public string? Model { get; init; }
}

/// <summary>One generated picture returned only in the response, never kept by the server.</summary>
public sealed record GeneratedBotLookOption(string Name, string MediaType, string Data);

/// <summary>The transient options for one bot look request.</summary>
public sealed record GeneratedBotLookOptions(IReadOnlyList<GeneratedBotLookOption> Options);
