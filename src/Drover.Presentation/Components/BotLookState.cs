namespace Drover.Ui.Components;

/// <summary>Names and state colors shared by a bot's character and picture.</summary>
public static class BotLookState
{
    #region Public Methods

    public static string PictureName(string botName) => $"{botName}'s picture";

    public static bool CanShowPicture(string? address, string? failedAddress) =>
        address is not null && address != failedAddress;

    public static string CharacterName(string botName, AvatarState state) => state switch
    {
        AvatarState.Thinking => $"{botName}, thinking",
        AvatarState.Writing => $"{botName}, writing",
        AvatarState.Tool => $"{botName}, running a tool",
        AvatarState.Failed => $"{botName}, failed",
        _ => botName,
    };

    public static string? RingToken(AvatarState state) => state switch
    {
        AvatarState.Thinking or AvatarState.Writing => "DvIon",
        AvatarState.Tool => "DvEmber",
        AvatarState.Failed => "DvDanger",
        _ => null,
    };

    public static string[] StateWords() =>
        ["Thinking", "Writing", "Running a tool", "Failed"];

    #endregion
}
