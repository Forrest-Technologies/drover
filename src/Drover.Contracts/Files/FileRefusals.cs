namespace Drover.Contracts.Files;

/// <summary>
/// Why a file cannot go with a message, as the <c>refusal</c> member of a refused upload's problem. The problem's
/// title says the same in a sentence that names the limit.
/// </summary>
public static class FileRefusals
{
    #region Refusals

    /// <summary>Larger than the server's <c>MaxFileBytes</c>.</summary>
    public const string TooLarge = "too_large";

    /// <summary>More files than the server's <c>MaxFilesPerMessage</c>.</summary>
    public const string TooMany = "too_many";

    /// <summary>The space would hold more than the server's <c>MaxSpaceFileMegabytes</c>.</summary>
    public const string SpaceFull = "space_full";

    /// <summary>The upload took longer than the server keeps an uncommitted byte reservation alive.</summary>
    public const string UploadExpired = "upload_expired";

    /// <summary>A picture, for a bot whose model cannot read pictures and that has no sandbox.</summary>
    public const string ModelCannotReadImages = "model_cannot_read_images";

    /// <summary>Neither a picture nor text, for a bot with no sandbox.</summary>
    public const string NothingCanOpenIt = "nothing_can_open_it";

    /// <summary>
    /// A file the bot could open only in its sandbox, in a private conversation of a space where others can reach the
    /// sandbox. Such a file is never copied there.
    /// </summary>
    public const string PrivateConversation = "private_conversation";

    /// <summary>The server could not write to its file store.</summary>
    public const string StorageUnavailable = "storage_unavailable";

    /// <summary>This member, or this space, already has as much waiting to be stored as the server allows.</summary>
    public const string StagedFull = "staged_full";

    /// <summary>This member, or this space, already has as many uploads in progress as the server allows.</summary>
    public const string TooManyUploads = "too_many_uploads";

    /// <summary>A chunk's checksum did not match the bytes the server received.</summary>
    public const string ChecksumMismatch = "checksum_mismatch";

    /// <summary>Another request is already writing or finishing this upload.</summary>
    public const string UploadBusy = "upload_busy";

    /// <summary>The chunk does not continue from the bytes already stored, and it is not an exact replay of the last one.</summary>
    public const string OffsetConflict = "offset_conflict";

    /// <summary>The length named at the end does not match the bytes stored, or the length named when the upload began.</summary>
    public const string LengthMismatch = "length_mismatch";

    /// <summary>The whole-file checksum named at the end does not match the bytes stored.</summary>
    public const string HashMismatch = "hash_mismatch";

    #endregion
}
