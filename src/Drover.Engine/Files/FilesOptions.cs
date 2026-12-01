namespace Drover.Engine.Files;

/// <summary>
/// Settings for files, bound from <c>Files</c>. Zero keeps unsent uploads forever; a negative number is read as zero.
/// </summary>
public sealed class FilesOptions
{
    #region Properties

    /// <summary>
    /// How many days an unsent upload is kept before the sweep removes it. Unsent files are the ones a person
    /// uploaded but never sent with a message. Set to zero to keep them forever; defaults to seven.
    /// </summary>
    public int UnsentUploadDays { get; set; } = DefaultUnsentUploadDays;

    #endregion

    #region Constants

    public const string Section = "Files";

    public const int DefaultUnsentUploadDays = 7;

    #endregion
}
