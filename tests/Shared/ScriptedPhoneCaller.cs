namespace Drover.Tests.Common;

/// <summary>
/// A phone caller kind for tests: a fixed address, a key it is given, and a test that answers from a script. It records
/// each test's key and whether a tenant scope was open while it was asked, so a test can prove none was. It never
/// places a call.
/// </summary>
public sealed class ScriptedPhoneCallerProvider : IPhoneCallerProvider
{
    #region Private Fields

    public const string ConnectionKind = "scripted_phone";

    private readonly ConcurrentQueue<(string Key, bool ScopeOpen)> tests = new();

    #endregion

    #region Properties

    public string Kind => ConnectionKind;

    public string DisplayName => "Scripted phone";

    public Uri FixedAddress => new("https://phone.example.test/v1/");

    public string KeyHint => "Made in your scripted provider account.";

    public ConnectionTestResult TestResult { get; set; } = ConnectionTestResult.Ok("Connected to scripted phone.");

    /// <summary>Each test: the key it was given, and whether a tenant scope was open in the flow that asked.</summary>
    public IReadOnlyList<(string Key, bool ScopeOpen)> Tests => [.. tests];

    #endregion

    #region Interface Implementations

    public IPhoneCaller CreateClient(string apiKey) => throw new NotSupportedException("The scripted phone caller never places a call.");

    public Task<ConnectionTestResult> TestConnection(string apiKey, CancellationToken cancellationToken)
    {
        tests.Enqueue((apiKey, TenantScope.IsOpenInCurrentFlow));
        return Task.FromResult(TestResult);
    }

    #endregion
}
