namespace Drover.Adapters.Simli;

/// <summary>Discovers faces and opens the avatar stream on the configured Simli account.</summary>
public sealed class SimliProvider(IHttpClientFactory clients, ILogger<SimliProvider> logger)
{
    #region Public Methods

    public const string HttpClientName = "SimliAvatar";

    public async Task<IRealtimeAvatarClient> Open(string key, Guid face, CancellationToken cancellationToken)
    {
        using var api = new SimliRestClient(httpClient: clients.CreateClient(HttpClientName));
        api.AuthorizeUsingApiKeyInHeader(key);
        return await SimliAvatar.Connect(api, face.ToString(), logger, cancellationToken);
    }

    public static Task Interrupt(IRealtimeAvatarClient client, CancellationToken cancellationToken) =>
        client is SimliAvatar avatar ? avatar.ClearAudio(cancellationToken) : Task.CompletedTask;

    public async Task<(IReadOnlyList<SimliFace> Faces, string? Problem)> ReadFaces(string key, CancellationToken cancellationToken)
    {
        using var http = clients.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(SimliRestClient.DefaultBaseUrl), "faces"));
        request.Headers.Add("x-simli-api-key", key);

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return ([], "Simli rejected the API key. Check it in your Simli account.");
            }

            response.EnsureSuccessStatusCode();
            var faces = await response.Content.ReadFromJsonAsync<ProviderFace?[]>(cancellationToken);
            return ([.. (faces ?? [])
                .OfType<ProviderFace>()
                .Where(face => face.Id != Guid.Empty && !face.IsDeleted)
                .Take(100)
                .Select(face => new SimliFace(face.Id, string.IsNullOrWhiteSpace(face.Name) ? face.Id.ToString() : face.Name))], null);
        }
        catch (Exception problem) when (!cancellationToken.IsCancellationRequested
            && problem is HttpRequestException or JsonException or OperationCanceledException or IOException)
        {
            logger.LogWarning("Simli face discovery failed ({Reason})", problem.GetType().Name);
            return ([], "Simli could not list your faces. Try again.");
        }
    }

    #endregion

    #region Nested Types

    private sealed record ProviderFace(Guid Id, string? Name, [property: JsonPropertyName("is_deleted")] bool IsDeleted);

    #endregion
}
