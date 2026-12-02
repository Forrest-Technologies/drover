namespace Drover.Ui.Components;

/// <summary>Names and state colors shared by a bot's character, picture and animation.</summary>
public static class BotLookState
{
    #region Public Methods

    public static string PictureName(string botName, AvatarState state) =>
        $"{botName}'s picture{StateWords(state)}";

    public static bool CanShowPicture(string? address, string? failedAddress) =>
        address is not null && address != failedAddress;

    public static bool CanShowSheet(string? address, string? failedAddress) =>
        address is not null && address != failedAddress;

    public static string SheetName(string botName, AvatarState state) =>
        $"{botName}'s animated look{StateWords(state)}";

    public static string FramesName(int count) => count == 1 ? "1 frame" : $"{count} frames";

    public static string CharacterName(string botName, AvatarState state) =>
        $"{botName}{StateWords(state)}";

    public static string? RingToken(AvatarState state) => state switch
    {
        AvatarState.Thinking or AvatarState.Writing => "DvIon",
        AvatarState.Tool => "DvEmber",
        AvatarState.Failed => "DvDanger",
        _ => null,
    };

    #endregion

    #region Private Methods

    private static string StateWords(AvatarState state) => state switch
    {
        AvatarState.Thinking => ", thinking",
        AvatarState.Writing => ", writing",
        AvatarState.Tool => ", running a tool",
        AvatarState.Waiting => ", waiting",
        AvatarState.Idle => ", idle",
        AvatarState.Failed => ", failed",
        AvatarState.Talking => ", talking",
        AvatarState.Yes => ", nodding",
        AvatarState.No => ", shaking its head",
        AvatarState.Excited => ", excited",
        AvatarState.Curious => ", curious",
        AvatarState.Sorry => ", sorry",
        _ => string.Empty,
    };

    #endregion
}
