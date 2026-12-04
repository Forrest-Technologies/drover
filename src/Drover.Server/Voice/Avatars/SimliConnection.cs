namespace Drover.Server.Voice.Avatars;

/// <summary>Manages one encrypted Simli credential per space and reads that account's face catalog.</summary>
internal sealed class SimliConnection(
    RunScopes scopes,
    IOptions<DeploymentPolicyOptions> policy,
    SimliProvider provider)
{
    #region Properties

    public bool Available => policy.Value.Rules.AllowLiveAvatars;

    #endregion

    #region Public Methods

    public async Task<SimliSettings> Settings(Guid spaceId, Guid userId, CancellationToken cancellationToken)
    {
        var connected = Available && await scopes.For(spaceId, userId).Transact(
            async services => await services.GetRequiredService<SecretRepository>().FindSimliKey(cancellationToken) is not null,
            cancellationToken);
        return new(Available, connected);
    }

    public async Task<string?> Save(Guid spaceId, Guid userId, string? apiKey, CancellationToken cancellationToken)
    {
        if (!Available)
        {
            return SimliEndpoints.Unavailable;
        }

        if (apiKey?.Trim() is not { Length: > 0 and <= FieldLimits.SimliApiKey } key || key.Any(character => character is < '!' or > '~'))
        {
            return "Paste a Simli API key.";
        }

        var (_, problem) = await provider.ReadFaces(key, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        await scopes.For(spaceId, userId).Transact(async services =>
        {
            var secrets = services.GetRequiredService<SecretRepository>();
            var vault = services.GetRequiredService<ISecretVault>();
            await secrets.LockSimliKey(cancellationToken);
            var existing = await secrets.FindSimliKey(cancellationToken);
            if (existing is { } id)
            {
                await vault.Replace(id, key, cancellationToken);
            }
            else
            {
                await vault.Store(SecretKind.SimliKey, key, privateToUserId: null, cancellationToken);
            }

            services.GetRequiredService<AuditLog>().Record(
                AuditActor.Person(userId),
                existing is null ? "simli.connected" : "simli.key_replaced",
                AuditTargets.Space,
                spaceId,
                null,
                null);
        }, cancellationToken);
        return null;
    }

    public Task Disconnect(Guid spaceId, Guid userId, CancellationToken cancellationToken) =>
        scopes.For(spaceId, userId).Transact(async services =>
        {
            var secrets = services.GetRequiredService<SecretRepository>();
            await secrets.LockSimliKey(cancellationToken);
            if (await secrets.FindSimliKey(cancellationToken) is { } id)
            {
                await services.GetRequiredService<ISecretVault>().Delete(id, cancellationToken);
                services.GetRequiredService<AuditLog>().Record(
                    AuditActor.Person(userId), "simli.disconnected", AuditTargets.Space, spaceId, null, null);
            }
        }, cancellationToken);

    public async Task<(IReadOnlyList<SimliFace> Faces, string? Problem)> Faces(
        Guid spaceId, Guid userId, CancellationToken cancellationToken)
    {
        if (!Available)
        {
            return ([], SimliEndpoints.Unavailable);
        }

        var key = await Key(spaceId, userId, cancellationToken);
        return key is null
            ? ([], "Connect Simli in Voice settings to list your faces.")
            : await provider.ReadFaces(key, cancellationToken);
    }

    public Task<string?> Key(Guid spaceId, Guid userId, CancellationToken cancellationToken) =>
        scopes.For(spaceId, userId).Transact(async services =>
        {
            var secrets = services.GetRequiredService<SecretRepository>();
            await secrets.LockSimliKey(cancellationToken);
            return await secrets.FindSimliKey(cancellationToken) is { } id
                ? await services.GetRequiredService<ISecretVault>().Reveal(id, cancellationToken)
                : null;
        }, cancellationToken);

    #endregion
}
