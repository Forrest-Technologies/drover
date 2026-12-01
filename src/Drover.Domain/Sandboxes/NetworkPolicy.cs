namespace Drover.Domain.Sandboxes;

/// <summary>Outbound network for a sandbox. <paramref name="AllowedHosts"/> is read only for <see cref="NetworkAccess.Allowlist"/>.</summary>
public sealed record NetworkPolicy(NetworkAccess Access, IReadOnlyList<string> AllowedHosts)
{
    #region Public Methods

    /// <summary>The same rules with the hosts trimmed, lower-cased, without duplicates, in ordinal order, so two policies that allow the same hosts are the same policy.</summary>
    public NetworkPolicy Normalized() =>
        this with
        {
            AllowedHosts =
            [
                .. AllowedHosts
                    .Select(host => host.Trim().ToLowerInvariant())
                    .Where(host => host.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ],
        };

    #endregion
}
