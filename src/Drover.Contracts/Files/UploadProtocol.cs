namespace Drover.Contracts.Files;

/// <summary>The resumable upload exchange. A server that omits it accepts the whole file in one request.</summary>
public static class UploadProtocol
{
    #region Protocol

    /// <summary>The protocol version this server speaks.</summary>
    public const string Version = "1.0.0";

    /// <summary>The header that carries <see cref="Version"/>.</summary>
    public const string Header = "Tus-Resumable";

    #endregion
}
