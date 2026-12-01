namespace Drover.Presentation.Tests.Support;

/// <summary>
/// Stands in for the server. Each test says what an address answers; every request made is kept so a test
/// can assert what the screen sent. An address with no answer is a 404, as on the real server.
/// </summary>
public sealed class FakeServer : HttpMessageHandler
{
    #region Private Fields

    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);

    private const string ClientName = "fake-server";

    private readonly Dictionary<string, Func<HttpResponseMessage>> answers = [];

    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> handlers = [];

    private readonly Dictionary<string, TaskCompletionSource> holds = [];

    private readonly HashSet<string> uncancellable = [];

    private ServiceProvider? clients;

    #endregion

    #region Properties

    public List<(string Method, string Path, string Body)> Requests { get; } = [];

    /// <summary>Every request's method and address with its query, in order, for a test that checks what a query carried.</summary>
    public List<string> Addresses { get; } = [];

    /// <summary>The antiforgery token each request carried, by request, or null when it carried none.</summary>
    public List<string?> AntiforgeryTokens { get; } = [];

    /// <summary>When set, every request fails as it does when the server cannot be reached.</summary>
    public bool Unreachable { get; set; }

    #endregion

    #region Public Methods

    public FakeServer Answer<T>(string method, string path, T body, HttpStatusCode status = HttpStatusCode.OK)
    {
        answers[$"{method} {path}"] = () => new(status) { Content = JsonContent.Create(body, options: json) };
        return this;
    }

    /// <summary>Answers the address with each body in turn, then with the last one for every later request.</summary>
    public FakeServer AnswerInTurn<T>(string method, string path, params T[] bodies)
    {
        var next = new Queue<T>(bodies);
        answers[$"{method} {path}"] = () => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(next.Count > 1 ? next.Dequeue() : next.Peek(), options: json),
        };
        return this;
    }

    /// <summary>Answers from the request, so a test can copy a header such as an upload offset.</summary>
    public FakeServer Handle(string method, string path, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var key = $"{method} {path}";
        answers.Remove(key);
        handlers[key] = answer;
        return this;
    }

    public FakeServer Answer(string method, string path, HttpStatusCode status)
    {
        answers[$"{method} {path}"] = () => new(status);
        return this;
    }

    /// <summary>Answers the address with bytes of the given type, as the server sends a picture.</summary>
    public FakeServer AnswerBytes(string method, string path, byte[] body, string contentType)
    {
        answers[$"{method} {path}"] = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) { Headers = { ContentType = new(contentType) } } };
        return this;
    }

    /// <summary>Answers the address with text to keep as a file, named as the server names a download.</summary>
    public FakeServer AnswerFile(string method, string path, string text, string contentType, string fileName)
    {
        answers[$"{method} {path}"] = () => new(HttpStatusCode.OK)
        {
            Content = new StringContent(text, Encoding.UTF8, contentType)
            {
                Headers = { ContentDisposition = new("attachment") { FileNameStar = fileName } },
            },
        };
        return this;
    }

    /// <summary>
    /// Holds every request to the address until the test completes what this returns, so a screen can be seen while it
    /// waits for the server. A held request ends at once when its caller cancels it, unless
    /// <paramref name="ignoreCancellation"/> says the answer is already on its way and cannot be called back.
    /// </summary>
    public TaskCompletionSource Hold(string method, string path, bool ignoreCancellation = false)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        holds[$"{method} {path}"] = gate;

        if (ignoreCancellation)
        {
            uncancellable.Add($"{method} {path}");
        }

        return gate;
    }

    /// <summary>
    /// Fails every request to the address the way the client's own time limit ends one: cancelled, because of a
    /// timeout, while the screen that asked is still open.
    /// </summary>
    public FakeServer TimeOut(string method, string path)
    {
        answers[$"{method} {path}"] = () => throw new TaskCanceledException("The request ran past the client's time limit.", new TimeoutException());
        return this;
    }

    /// <summary>
    /// Answers the address with a web page and success, as a proxy in front of the server sometimes does, so a screen
    /// that asked for data gets something it cannot read.
    /// </summary>
    public FakeServer AnswerPage(string method, string path)
    {
        answers[$"{method} {path}"] = () => new(HttpStatusCode.OK) { Content = new StringContent("<!DOCTYPE html><title>Sample proxy page</title>", Encoding.UTF8, "text/html") };
        return this;
    }

    /// <summary>Fails every request to the address with the given exception, for a failure no screen expects.</summary>
    public FakeServer Fail(string method, string path, Exception failure)
    {
        answers[$"{method} {path}"] = () => throw failure;
        return this;
    }

    /// <summary>Answers the way the server does when it refuses: a problem document with a sentence as its title.</summary>
    public FakeServer Refuse(string method, string path, HttpStatusCode status, string title)
    {
        answers[$"{method} {path}"] = () => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { title, status = (int)status }), Encoding.UTF8, "application/problem+json"),
        };
        return this;
    }

    /// <summary>
    /// Answers the address with an event stream the test writes to while the screen reads it. The stream stays
    /// open until the test ends it, as a run's stream does while the run is working.
    /// </summary>
    public LiveEvents Stream(string path)
    {
        var live = new LiveEvents();
        answers[$"GET {path}"] = () => new(HttpStatusCode.OK) { Content = live.ToContent() };
        return live;
    }

    public IEnumerable<string> Sent(string method, string path) =>
        Requests.Where(request => request.Method == method && request.Path == path).Select(request => request.Body);

    /// <summary>
    /// A client whose every request lands here. It comes from the client factory, as every client in Drover
    /// does, with this fake as the one handler behind it.
    /// </summary>
    public DroverApi CreateApi(StreamPresence? presence = null)
    {
        clients ??= new ServiceCollection()
            .AddHttpClient(ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => this)
            .Services
            .BuildServiceProvider();
        var client = clients.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName);
        client.BaseAddress = new("https://drover.test/");
        return new(client, presence);
    }

    #endregion

    #region Interface Implementations

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            clients?.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, body));
        Addresses.Add($"{request.Method.Method} {request.RequestUri.PathAndQuery}");
        AntiforgeryTokens.Add(request.Headers.TryGetValues("X-XSRF-TOKEN", out var tokens) ? tokens.Single() : null);

        if (Unreachable)
        {
            throw new HttpRequestException("The server cannot be reached.");
        }

        var held = $"{request.Method.Method} {request.RequestUri.AbsolutePath}";

        if (holds.TryGetValue(held, out var gate))
        {
            await (uncancellable.Contains(held) ? gate.Task : gate.Task.WaitAsync(cancellationToken));
        }

        var key = $"{request.Method.Method} {request.RequestUri.AbsolutePath}";
        if (handlers.TryGetValue(key, out var handler))
        {
            return handler(request);
        }

        return answers.TryGetValue(key, out var answer)
            ? answer()
            : new(HttpStatusCode.NotFound);
    }

    #endregion
}
