namespace DroverHand.Adapters.Honcho;

public sealed class HonchoOptions
{
    #region Properties

    public string? BaseUrl { get; set; }

    public string? ApiKey { get; set; }

    public int RequestTimeoutSeconds { get; set; } = 10;

    public int MaxResponseBytes { get; set; } = 1024 * 1024;

    #endregion

    #region Public Methods

    internal static bool IsBaseUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var address)
        && address.Scheme is "http" or "https"
        && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0;

    #endregion

    #region Constants

    public const string Section = "DroverHand:Memory:Honcho";

    #endregion
}
