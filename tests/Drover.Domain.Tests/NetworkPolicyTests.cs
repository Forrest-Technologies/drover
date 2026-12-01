namespace Drover.Domain.Tests;

/// <summary>The network rules a sandbox is given, normalized so the same rules are the same value.</summary>
public sealed class NetworkPolicyTests
{
    [Fact]
    public void Normalized_trims_lowercases_deduplicates_and_sorts_hosts()
    {
        var policy = new NetworkPolicy(
            NetworkAccess.Allowlist,
            ["  Beta.Example.com ", "alpha.example.com", "BETA.example.com", "ALPHA.example.com", "   ", ""]);

        var normalized = policy.Normalized();

        normalized.Access.Should().Be(NetworkAccess.Allowlist);
        normalized.AllowedHosts.Should().Equal("alpha.example.com", "beta.example.com");
    }
}
