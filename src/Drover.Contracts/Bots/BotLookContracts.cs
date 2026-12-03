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

/// <summary>
/// The states a bot's animated look may hold. The seven run states are required in every sheet. An expression
/// state is optional and falls back to the run state it shares a face with.
/// </summary>
public static class BotLookStates
{
    #region Constants

    public const string Rest = "Rest";

    public const string Thinking = "Thinking";

    public const string Writing = "Writing";

    public const string Tool = "Tool";

    public const string Waiting = "Waiting";

    public const string Idle = "Idle";

    public const string Failed = "Failed";

    public const string Talking = "Talking";

    public const string Yes = "Yes";

    public const string No = "No";

    public const string Excited = "Excited";

    public const string Curious = "Curious";

    public const string Sorry = "Sorry";

    #endregion

    #region Properties

    public static IReadOnlyList<string> Run { get; } = [Rest, Thinking, Writing, Tool, Waiting, Idle, Failed];

    public static IReadOnlyList<string> Expressions { get; } = [Talking, Yes, No, Excited, Curious, Sorry];

    public static IReadOnlyList<string> All { get; } = [.. Run, .. Expressions];

    #endregion

    #region Public Methods

    /// <summary>The state whose frames a missing expression state shows.</summary>
    public static string Fallback(string state) => state switch
    {
        Talking => Writing,
        Yes or No or Excited or Curious or Sorry => Rest,
        _ => state,
    };

    /// <summary>The known state a sheet named, in the spelling the rest of the server uses.</summary>
    public static string? Read(string state) =>
        All.FirstOrDefault(known => string.Equals(known, state, StringComparison.OrdinalIgnoreCase));

    public static string FallbackFor(string state) => Fallback(Read(state) ?? state);

    #endregion
}

/// <summary>The frame size and the frames of every state in one sprite sheet.</summary>
public sealed record SpriteSheetBody(
    int FrameWidth,
    int FrameHeight,
    IReadOnlyDictionary<string, IReadOnlyList<SpriteFrameBody>> States);

/// <summary>One frame of a sprite sheet, by its place in the grid, and how long it shows.</summary>
public sealed record SpriteFrameBody(int Frame, int Milliseconds);

/// <summary>
/// Starts a preview of an animated look from a picture: one returned by the picture options, or one already in
/// the bot's space. The image model is the one the person chose for the options, or the automatic choice when left
/// out. Nothing is stored until the preview is accepted.
/// </summary>
public sealed record StartAnimatedLookRequest(string? Description, string? Picture, Guid? PictureFileId)
{
    public Guid? ConnectionId { get; init; }

    public string? Model { get; init; }
}

/// <summary>One frame of a state, returned only for the preview.</summary>
public sealed record GeneratedLookFrame(string MediaType, string Data);

/// <summary>One state's frames in a preview, and a note when the frame keeps its background.</summary>
public sealed record AnimatedLookStatePreview(
    string State,
    IReadOnlyList<GeneratedLookFrame> Frames,
    int Milliseconds,
    string? Note = null);

/// <summary>The states made so far in a preview, and the required states still to make.</summary>
public sealed record AnimatedLookPreviewBody(
    string Id,
    IReadOnlyList<AnimatedLookStatePreview> States,
    IReadOnlyList<string> MissingStates);
