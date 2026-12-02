namespace Drover.Engine.Phone;

/// <summary>The result of a change to the space's phone connection. With neither a connection nor a problem, there is none.</summary>
public sealed record PhoneConnectionChange(PhoneConnection? Connection, string? Problem)
{
    public static PhoneConnectionChange NotFound { get; } = new(null, null);

    public static PhoneConnectionChange Invalid(string problem) => new(null, problem);
}

/// <summary>What the phone setup screen reads: the connection, the kinds this server offers, and whether the server allows phone calls at all.</summary>
public sealed record PhoneConnectionView(
    PhoneConnection? Connection,
    IReadOnlyList<IPhoneCallerProvider> Kinds,
    bool PhoneCallsAllowed);

/// <summary>
/// What a test found. <paramref name="Problem"/> is set when the deployment does not allow phone calls at all, in
/// which case nothing was asked of the provider and nothing was written.
/// </summary>
public sealed record PhoneConnectionTest(ConnectionTestResult? Result, PhoneConnection? Connection, string? Problem);

/// <summary>
/// The space's one phone connection: connected, re-keyed, tested and disconnected by an owner or admin. Set,
/// re-key, disconnect and read run in the tenant scope the endpoint filter opened. A test waits on the provider,
/// so it opens its own short scopes: read what is needed and close, ask the provider, then open a new scope to
/// write, and write nothing when the key or the kind changed meanwhile. The key goes to the vault and is never
/// returned, logged, or written to an audit entry. No route works when the deployment does not allow phone calls.
/// </summary>
public sealed class PhoneConnectionService(
    PhoneConnectionRepository connections,
    ISecretVault vault,
    IEnumerable<IPhoneCallerProvider> providers,
    PolicyService policy,
    AuditLog audit,
    TenantScope scope,
    TenantContext tenant,
    TimeProvider time,
    ILogger<PhoneConnectionService> logger)
{
    #region Private Fields

    public const int MaxKeyLength = 512;

    public const string NotConnected = "This space has no phone connection.";

    /// <summary>What every refusing route says when the deployment does not allow phone calls.</summary>
    public const string RefusedByPolicy = "The operator of this server has not allowed phone calls (deployment rule AllowPhoneCalls).";

    #endregion

    #region Public Methods

    /// <summary>The kinds this server offers, in registration order.</summary>
    public IReadOnlyList<IPhoneCallerProvider> OfferedKinds() => [.. providers];

    public async Task<PhoneConnectionView> Read(CancellationToken cancellationToken) =>
        new(
            await connections.FindConnection(cancellationToken),
            OfferedKinds(),
            policy.Deployment.AllowPhoneCalls);

    /// <summary>
    /// Connects the space's phone caller, or replaces the connection it has. The connection is pending until it is
    /// tested. The key is always given again on a set: there is nothing else on a phone connection to update.
    /// </summary>
    public async Task<PhoneConnectionChange> Set(SetPhoneConnectionRequest request, Guid actorUserId, CancellationToken cancellationToken)
    {
        if (!policy.Deployment.AllowPhoneCalls)
        {
            return PhoneConnectionChange.Invalid(RefusedByPolicy);
        }

        var kind = request.Kind?.Trim() ?? string.Empty;

        if (providers.FirstOrDefault(provider => provider.Kind == kind) is not { } provider)
        {
            return PhoneConnectionChange.Invalid($"The kind {kind} is not available on this server.");
        }

        if (FindKeyProblem(request.ApiKey) is { } keyProblem)
        {
            return PhoneConnectionChange.Invalid(keyProblem);
        }

        var key = request.ApiKey!.Trim();
        var existing = await connections.GetConnection(cancellationToken);
        var before = existing is null ? null : Snapshot(existing);
        var now = time.GetUtcNow();
        var connection = existing ?? new PhoneConnection { Kind = kind, CreatedByUserId = actorUserId, CreatedAt = now };
        var oldKey = existing?.KeySecretId;
        connection.Kind = kind;
        connection.KeySecretId = await vault.Store(SecretKind.PhoneCallerKey, key, null, cancellationToken);
        connection.UpdatedAt = now;
        MarkUntested(connection);

        if (oldKey is { } old)
        {
            await vault.Delete(old, cancellationToken);
        }

        if (existing is null)
        {
            connections.Add(connection);
        }

        audit.Record(actorUserId, "phone_caller.connected", AuditTargets.PhoneCaller, connection.Id, before, Snapshot(connection));
        logger.LogInformation("Phone connection {ConnectionId} of kind {Kind} set", connection.Id, kind);
        return new PhoneConnectionChange(connection, null);
    }

    /// <summary>Stores a new key as a new secret and deletes the old one. The connection is pending until it is tested again.</summary>
    public async Task<PhoneConnectionChange> ReplaceKey(string? apiKey, Guid actorUserId, CancellationToken cancellationToken)
    {
        if (!policy.Deployment.AllowPhoneCalls)
        {
            return PhoneConnectionChange.Invalid(RefusedByPolicy);
        }

        if (FindKeyProblem(apiKey) is { } keyProblem)
        {
            return PhoneConnectionChange.Invalid(keyProblem);
        }

        if (await connections.GetConnection(cancellationToken) is not { } connection)
        {
            return PhoneConnectionChange.NotFound;
        }

        var previous = connection.KeySecretId;
        connection.KeySecretId = await vault.Store(SecretKind.PhoneCallerKey, apiKey!.Trim(), null, cancellationToken);

        if (previous is { } old)
        {
            await vault.Delete(old, cancellationToken);
        }

        connection.UpdatedAt = time.GetUtcNow();
        MarkUntested(connection);
        audit.Record(actorUserId, "phone_caller.key_replaced", AuditTargets.PhoneCaller, connection.Id, null, null);
        logger.LogInformation("Phone connection {ConnectionId} has a new key", connection.Id);
        return new PhoneConnectionChange(connection, null);
    }

    /// <summary>Removes the space's phone connection and its key. A problem naming the deployment rule when calls are off.</summary>
    public async Task<PhoneConnectionChange> Disconnect(Guid actorUserId, CancellationToken cancellationToken)
    {
        if (!policy.Deployment.AllowPhoneCalls)
        {
            return PhoneConnectionChange.Invalid(RefusedByPolicy);
        }

        if (await connections.GetConnection(cancellationToken) is not { } connection)
        {
            return PhoneConnectionChange.NotFound;
        }

        if (connection.KeySecretId is { } key)
        {
            await vault.Delete(key, cancellationToken);
        }

        connections.Remove(connection);
        audit.Record(actorUserId, "phone_caller.disconnected", AuditTargets.PhoneCaller, connection.Id, Snapshot(connection), null);
        logger.LogInformation("Phone connection {ConnectionId} disconnected", connection.Id);
        return new PhoneConnectionChange(connection, null);
    }

    /// <summary>
    /// Asks the provider the one read-only question that places no call. Records ready, or failed with the mapped
    /// reason; a rate limit leaves the status as it was. <c>Problem</c> is set when the deployment does not allow
    /// phone calls, null when the space has no connection. No scope is open while the provider answers.
    /// </summary>
    public async Task<PhoneConnectionTest?> Test(CancellationToken cancellationToken)
    {
        if (!policy.Deployment.AllowPhoneCalls)
        {
            return new PhoneConnectionTest(null, null, RefusedByPolicy);
        }

        if (await ReadForTest(cancellationToken) is not { } read)
        {
            return null;
        }

        var result = await Ask(read, cancellationToken);
        var connection = await Record(read.Connection, result, cancellationToken) ?? read.Connection;
        logger.LogInformation("Phone connection {ConnectionId} tested: succeeded {Succeeded}, failure {Failure}", read.Connection.Id, result.Succeeded, result.Failure);
        return new PhoneConnectionTest(result, connection, null);
    }

    #endregion

    #region Validation

    private static string? FindKeyProblem(string? apiKey) =>
        string.IsNullOrWhiteSpace(apiKey) || apiKey.Trim().Length > MaxKeyLength || apiKey.Trim().Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
            ? "Paste the key without spaces or line breaks."
            : null;

    #endregion

    #region Testing

    /// <summary>First scope: the connection and its key. Closed when this returns.</summary>
    private async Task<ReadConnection?> ReadForTest(CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);

        if (await connections.FindConnection(cancellationToken) is not { } connection)
        {
            return null;
        }

        var spaceId = tenant.SpaceId ?? throw new InvalidOperationException("No space is set for this request.");
        var effective = await policy.GetEffective(spaceId, cancellationToken);
        var key = connection.KeySecretId is { } secret ? await vault.Reveal(secret, cancellationToken) : null;
        await work.Commit(cancellationToken);
        return new ReadConnection(connection, key, effective);
    }

    /// <summary>No scope is open here. The adapter's requests carry the space's outbound rule.</summary>
    private async Task<ConnectionTestResult> Ask(ReadConnection read, CancellationToken cancellationToken)
    {
        var connection = read.Connection;

        if (providers.FirstOrDefault(provider => provider.Kind == connection.Kind) is not { } provider)
        {
            return ConnectionTestResult.Failed(ModelFailure.Rejected, "This server has no adapter for that kind of phone connection.");
        }

        using var attempt = OutboundAttempt.Begin(read.Policy);
        return await provider.TestConnection(read.Key ?? string.Empty, cancellationToken);
    }

    /// <summary>
    /// Second scope: write the outcome. A connection that changed while the provider answered is another connection,
    /// so nothing is written about it.
    /// </summary>
    private async Task<PhoneConnection?> Record(PhoneConnection asked, ConnectionTestResult result, CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);

        if (await connections.GetConnection(cancellationToken) is not { } connection || HasChanged(connection, asked))
        {
            return null;
        }

        if (result.Succeeded || result.Failure is not ModelFailure.RetryLater)
        {
            connection.Status = result.Succeeded ? ConnectionStatus.Ready : ConnectionStatus.Failed;
            connection.LastError = result.Succeeded ? null : result.Message;
        }

        connection.TestedAt = time.GetUtcNow();
        connection.UpdatedAt = time.GetUtcNow();
        await work.Commit(cancellationToken);
        return connection;
    }

    private static bool HasChanged(PhoneConnection now, PhoneConnection asked) =>
        now.Id != asked.Id || now.KeySecretId != asked.KeySecretId || now.Kind != asked.Kind;

    #endregion

    #region Private Methods

    private void MarkUntested(PhoneConnection connection)
    {
        connection.Status = ConnectionStatus.Pending;
        connection.TestedAt = null;
        connection.LastError = null;
    }

    // What an audit entry keeps: never the key or its secret's id.
    private static JsonObject Snapshot(PhoneConnection connection) =>
        AuditLog.Snapshot(new
        {
            connection.Kind,
            HasKey = connection.KeySecretId is not null,
        });

    #endregion

    #region Nested Types

    private sealed record ReadConnection(PhoneConnection Connection, string? Key, EffectivePolicy Policy);

    #endregion
}
