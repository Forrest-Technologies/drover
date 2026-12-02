namespace Drover.Engine.Bots;

/// <summary>Generates square bot look options without storing any of them.</summary>
public sealed class BotLookGenerationService(
    TenantScope scope,
    TenantContext tenant,
    BotRepository bots,
    ModelConnectionRepository connections,
    ModelConnectionCredentialRepository signIns,
    ISecretVault vault,
    ModelCredentials credentials,
    PolicyService policies,
    IOptions<DeploymentPolicyOptions> deployment,
    IEnumerable<IModelImageGenerator> generators,
    RunRepository runs,
    ILogger<BotLookGenerationService> logger)
{
    #region Private Fields

    private const int MaxDescriptionCharacters = 1500;

    #endregion

    #region Public Methods

    public async Task<BotLookOffer?> GetOffer(Guid botId, CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);
        if (await bots.FindBot(botId, cancellationToken) is null)
        {
            return null;
        }

        var maximum = await policies.GetMaxGeneratedLookOptions(
            tenant.SpaceId ?? throw new InvalidOperationException("Bot look generation needs a space."),
            cancellationToken);
        var hasImageModel = deployment.Value.Rules.AllowImageGeneration
            && await FindImageModel(cancellationToken) is not null;
        await work.Commit(cancellationToken);
        return new BotLookOffer(
            deployment.Value.Rules.AllowImageGeneration,
            hasImageModel,
            maximum,
            deployment.Value.Rules.MaxFileBytes);
    }

    public async Task<(GeneratedBotLookOptions? Result, string? Problem)> Generate(
        Guid botId,
        GenerateBotLookRequest request,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (!deployment.Value.Rules.AllowImageGeneration)
        {
            return (null, "This server does not allow generating pictures.");
        }

        var description = request.Description.Trim();
        if (description.Length is 0 or > MaxDescriptionCharacters)
        {
            return (null, $"Write a description of up to {MaxDescriptionCharacters} characters.");
        }

        if (RealPersonLook.Refuses(description))
        {
            return (
                null,
                string.Join(
                    ' ',
                    [
                        "DroverHand cannot generate a likeness of a real, named person.",
                        "Describe a made-up person or character.",
                    ]));
        }

        var prepared = await Prepare(botId, request.Count, cancellationToken);
        if (prepared.Problem is { } problem)
        {
            return (null, problem);
        }

        var ready = await credentials.Ready(prepared.Credential!, cancellationToken);
        if (ready.Problem is not null)
        {
            return (null, $"The image could not be generated. {ready.Message}");
        }

        List<GeneratedBotLookOption> options = [];
        for (var number = 1; number <= request.Count; number++)
        {
            ModelImageResult generated;
            try
            {
                using var outbound = OutboundAttempt.Begin(prepared.Policy!);
                generated = await prepared.Generator!.Generate(
                    ready.For(
                        new ModelEndpoint(prepared.Connection!.Kind, prepared.Address!)
                        {
                            Limits = new DiscoveryLimits(
                                deployment.Value.Rules.MaxModelListBytes,
                                deployment.Value.Rules.MaxModelsPerConnection),
                        }),
                    ready.Value,
                    new ModelImageRequest(
                        description,
                        prepared.Model!,
                        "1024x1024",
                        deployment.Value.Rules.MaxFileBytes),
                    cancellationToken);
            }
            catch (ModelProviderException failure)
            {
                logger.LogWarning(
                    "Generating a bot picture failed through connection {ConnectionId}: {Failure}",
                    prepared.Connection!.Id,
                    failure.Failure);
                return (null, $"Drover could not generate options. {failure.Message}");
            }

            await RecordUsage(prepared, generated, userId, cancellationToken);

            var clean = AvatarImage.Clean(generated.Data, deployment.Value.Rules.MaxFileBytes);
            if (clean.Bytes is not { } bytes)
            {
                return (null, $"Drover could not generate options. {clean.Refusal}");
            }

            options.Add(
                new GeneratedBotLookOption(
                    $"Option {number} of {request.Count}",
                    "image/png",
                    Convert.ToBase64String(bytes)));
        }

        return (new GeneratedBotLookOptions(options), null);
    }

    #endregion

    #region Private Methods

    private async Task<Prepared> Prepare(
        Guid botId,
        int count,
        CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);
        if (await bots.FindBot(botId, cancellationToken) is null)
        {
            return new Prepared("Bot not found.");
        }

        var spaceId = tenant.SpaceId ?? throw new InvalidOperationException("Bot look generation needs a space.");
        var maximum = await policies.GetMaxGeneratedLookOptions(spaceId, cancellationToken);
        if (count <= 0)
        {
            return new Prepared("Generate at least one option.");
        }

        if (count > maximum)
        {
            return new Prepared($"This server allows at most {Count(maximum)} in one request.");
        }

        if (await FindImageModel(cancellationToken) is not { } found)
        {
            return new Prepared("Generating a picture needs a model that makes images.");
        }

        var credential = await credentials.Read(tenant, signIns, vault, found.Connection, cancellationToken);
        var policy = await policies.GetEffective(spaceId, cancellationToken);
        var imageAddress = found.Generator.FixedAddress
            ?? (Uri.TryCreate(found.Connection.BaseUrl, UriKind.Absolute, out var address) ? address : null);
        if (imageAddress is null)
        {
            return new Prepared("The bot's image model connection has no usable address.");
        }

        await work.Commit(cancellationToken);
        return new Prepared
        {
            BotId = botId,
            Connection = found.Connection,
            Model = found.Entry.Model,
            Pricing = found.Entry.EffectivePricing,
            Credential = credential,
            Policy = policy,
            Generator = found.Generator,
            Address = imageAddress,
        };
    }

    private async Task<(
        ModelConnection Connection,
        ModelCatalogEntry Entry,
        IModelImageGenerator Generator)?> FindImageModel(CancellationToken cancellationToken)
    {
        foreach (var connection in await connections.ListConnections(cancellationToken))
        {
            if (!deployment.Value.Rules.OffersModelProvider(connection.Kind)
                || generators.FirstOrDefault(generator => generator.Kind == connection.Kind) is not { } generator)
            {
                continue;
            }

            var image = (await connections.ListCatalog(connection.Id, cancellationToken))
                .FirstOrDefault(entry =>
                    entry.State == AvailabilityState.Available
                    && entry.EffectiveCapabilities.ImageGeneration);
            if (image is not null)
            {
                return (connection, image, generator);
            }
        }

        return null;
    }

    private async Task RecordUsage(
        Prepared prepared,
        ModelImageResult generated,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var usage = RunGovernor.NonNegative(
            new ToolModelUsage(
                prepared.Connection!.Id,
                generated.Model,
                prepared.Pricing! with { Currency = generated.Usage.Currency },
                generated.Usage.InputTokens,
                generated.Usage.OutputTokens)
            {
                DirectCost = generated.Usage.Cost,
                HasTokenUsage = generated.Usage is { InputTokens: > 0 } or { OutputTokens: > 0 },
            });
        await using var work = await scope.Begin(cancellationToken);
        runs.Add(
            new UsageRecord
            {
                BotId = prepared.BotId,
                PrincipalUserId = userId,
                ModelConnectionId = usage.ModelConnectionId,
                Model = usage.Model,
                InputTokens = usage.InputTokens,
                OutputTokens = usage.OutputTokens,
                Cost = RunGovernor.Cost(usage),
                Currency = usage.Pricing.Currency,
            });
        await work.Commit(cancellationToken);
    }

    private static string Count(int maximum) =>
        maximum == 1 ? "1 generated picture" : $"{maximum} generated pictures";

    #endregion

    #region Nested Types

    private sealed record Prepared(string? Problem = null)
    {
        public Guid BotId { get; init; }

        public ModelConnection? Connection { get; init; }

        public string? Model { get; init; }

        public ModelPricing? Pricing { get; init; }

        public ModelCredential? Credential { get; init; }

        public EffectivePolicy? Policy { get; init; }

        public IModelImageGenerator? Generator { get; init; }

        public Uri? Address { get; init; }
    }

    #endregion
}

/// <summary>A narrow refusal for a real person's requested likeness.</summary>
internal static class RealPersonLook
{
    #region Private Fields

    private static readonly string[] personWords =
        ["person", "people", "portrait", "likeness", "face", "man", "woman", "actor", "singer", "leader"];

    #endregion

    #region Public Methods

    public static bool Refuses(string description)
    {
        var words = description.Split(
            [' ', '\t', '\r', '\n', ',', '.', ':', ';', '-', '(', ')'],
            StringSplitOptions.RemoveEmptyEntries);
        var asksForPerson = personWords.Any(word => description.Contains(word, StringComparison.OrdinalIgnoreCase))
            || description.Contains("picture of ", StringComparison.OrdinalIgnoreCase)
            || description.Contains("image of ", StringComparison.OrdinalIgnoreCase);
        return asksForPerson
            && words.Where(IsCapitalizedName).Pairwise().Any(pair => pair.First && pair.Second);
    }

    #endregion

    #region Private Methods

    private static bool IsCapitalizedName(string word) =>
        word.Length > 1
        && char.IsUpper(word[0])
        && word.Skip(1).All(char.IsLetter);

    #endregion
}

internal static class NamePairs
{
    #region Public Methods

    public static IEnumerable<(bool First, bool Second)> Pairwise(this IEnumerable<bool> words)
    {
        using var enumerator = words.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            yield break;
        }

        var first = enumerator.Current;
        while (enumerator.MoveNext())
        {
            yield return (first, enumerator.Current);
            first = enumerator.Current;
        }
    }

    #endregion
}
