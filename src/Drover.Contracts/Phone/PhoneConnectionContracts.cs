namespace Drover.Contracts.Phone;

/// <summary>
/// Input only: connects the space's phone caller, or replaces the connection it has. The key never comes back in
/// any response, and no response says anything but whether one is stored.
/// </summary>
public sealed record SetPhoneConnectionRequest(string? Kind, string? ApiKey)
{
    public override string ToString() => nameof(SetPhoneConnectionRequest);
}

/// <summary>Input only: the new key for the space's phone connection. Never part of a response.</summary>
public sealed record ReplacePhoneKeyRequest(string? ApiKey)
{
    public override string ToString() => nameof(ReplacePhoneKeyRequest);
}

/// <summary>A kind of phone caller this server offers. The key hint says where the key is made, never its value.</summary>
public sealed record PhoneConnectionKindResponse(string Kind, string DisplayName, string KeyHint);

/// <summary>
/// The space's phone connection. <see cref="HasKey"/> says a key is stored; the key is never returned. The status is
/// "pending", "ready" or "failed"; only "ready" offers a call.
/// </summary>
public sealed record PhoneConnectionResponse(
    string Kind,
    string DisplayName,
    bool HasKey,
    string Status,
    DateTimeOffset? TestedAt,
    string? LastError);

/// <summary>
/// What the phone setup screen needs: the connection, or null when there is none; the kinds this server offers; and
/// whether this server allows phone calls at all (deployment rule AllowPhoneCalls).
/// </summary>
public sealed record PhoneConnectionViewResponse(
    PhoneConnectionResponse? Connection,
    IReadOnlyList<PhoneConnectionKindResponse> Kinds,
    bool PhoneCallsAllowed);

/// <summary>What a test found: whether the provider answered, how it went, and the connection after it.</summary>
public sealed record PhoneConnectionTestResponse(bool Succeeded, string? Failure, string Message, PhoneConnectionResponse Connection);
