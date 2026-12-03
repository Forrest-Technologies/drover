namespace Drover.Ui.Components;

/// <summary>What an avatar draws.</summary>
public enum AvatarFace
{
    /// <summary>The frame of the animated sheet.</summary>
    Sheet,

    /// <summary>
    /// A bot with an animated look whose sheet is not there yet. Nothing new is drawn and the picture is not stood in
    /// for it: the picture is the head's source with its backdrop, so a head that showed it and then the cut-out would
    /// change from one picture to another a moment after it appeared.
    /// </summary>
    Holding,

    /// <summary>The uploaded picture, in its ring.</summary>
    Picture,

    /// <summary>The seeded character, which is also what shows while a picture is read and when it cannot be.</summary>
    Character,
}

/// <summary>
/// What an avatar was given and what of it has been read: the address of its sheet and whether the sheet is described
/// and read, and the address of its picture and whether it is read. An address that could not be read is named so that
/// it is not asked for again.
/// </summary>
public readonly record struct AvatarSources(
    bool HasSheet,
    string? SheetAddress,
    string? FailedSheetAddress,
    bool SheetReady,
    string? PictureAddress,
    string? FailedPictureAddress,
    bool PictureReady)
{
    #region Properties

    /// <summary>The avatar has a sheet it can still read, so the sheet decides what shows.</summary>
    public bool WantsSheet => HasSheet && BotLookState.CanShowSheet(SheetAddress, FailedSheetAddress);

    /// <summary>The avatar has no sheet to show and a picture it can still read.</summary>
    public bool WantsPicture => !WantsSheet && BotLookState.CanShowPicture(PictureAddress, FailedPictureAddress);

    /// <summary>What the avatar draws from these.</summary>
    public AvatarFace Face => (WantsSheet, WantsPicture) switch
    {
        (true, _) => SheetReady ? AvatarFace.Sheet : AvatarFace.Holding,
        (_, true) when PictureReady => AvatarFace.Picture,
        _ => AvatarFace.Character,
    };

    #endregion
}
