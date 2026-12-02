namespace Drover.Presentation.Tests.ViewModels;

public sealed class PhoneConnectionViewModelTests : IDisposable
{
    #region Private Fields

    private static readonly string path = $"/api/spaces/{Samples.Session().Spaces[0].Id}/phone-connection";

    private static readonly PhoneConnectionKindResponse[] kinds =
    [
        new("bland", "Bland", "Made in your Bland account, under API keys."),
    ];

    private static readonly DateTimeOffset testedAt = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeServer server = new();

    #endregion

    #region Public Methods

    public void Dispose() => server.Dispose();

    [Fact]
    public async Task Connecting_masks_key_state_and_supports_test_replace_and_disconnect()
    {
        var key = SampleKey();
        var newKey = SampleKey();
        var model = Open();
        server.Answer("GET", path, new PhoneConnectionViewResponse(null, kinds, true));
        server.Answer("PUT", path, Pending());
        server.Answer("POST", $"{path}/test", new PhoneConnectionTestResponse(true, null, "Connected to Bland.", Ready()));
        server.Answer("POST", $"{path}/key", Pending());
        server.Answer("DELETE", path, HttpStatusCode.NoContent);

        await model.Load();
        model.OpenConnect();
        model.Kind.Should().Be("bland");
        model.Key = key;
        await model.ConnectAndTest();

        model.Editing.Should().BeFalse("a successful test closes the sheet");
        model.Key.Should().BeEmpty("the key is kept nowhere after it is saved");
        model.Connection.Should().NotBeNull();
        model.Connection!.HasKey.Should().BeTrue();
        model.Connection.Status.Should().Be("ready");
        model.TestMessage.Should().Be("Connected to Bland.");

        model.OpenReplacement();
        model.NewKey.Should().BeEmpty();
        model.NewKey = newKey;
        await model.ReplaceKey();

        model.NewKey.Should().BeEmpty();
        model.Connection!.Status.Should().Be("pending");
        model.Connection.TestedAt.Should().BeNull();

        server.Answer("POST", $"{path}/test", new PhoneConnectionTestResponse(true, null, "Connected to Bland.", Ready()));
        await model.Test();
        model.Connection!.Status.Should().Be("ready");

        await model.OpenDisconnect();
        model.ConfirmingDisconnect.Should().BeTrue();
        await model.Disconnect();
        model.Connection.Should().BeNull();

        var keySent = server.Requests
            .Where(request => request.Body.Contains(key) || request.Body.Contains(newKey))
            .Select(request => (request.Method, request.Path))
            .ToList();
        keySent.Should().Equal(("PUT", path), ("POST", $"{path}/key"));
    }

    [Fact]
    public async Task Member_sees_read_only_state_without_mutation_actions()
    {
        var model = Open("member", Connection("ready"));
        await model.Load();

        model.Connection.Should().NotBeNull();
        model.CanEdit.Should().BeFalse();
        model.CanConfigure.Should().BeFalse();
        model.CanTest.Should().BeFalse();
        model.CanReplaceKey.Should().BeFalse();
        model.OpenConnect();
        model.Editing.Should().BeFalse();
        model.OpenReplacement();
        model.Replacing.Should().BeFalse();
        await model.OpenDisconnect();
        model.ConfirmingDisconnect.Should().BeFalse();
        await model.Test();
        await model.ConnectAndTest();
        server.Requests.Should().ContainSingle().Which.Method.Should().Be("GET");
    }

    [Fact]
    public async Task Phone_calls_turned_off_shows_one_line_and_no_action()
    {
        var model = Open(connection: Connection("ready"), allowed: false);
        await model.Load();

        model.PhoneCallsAllowed.Should().BeFalse();
        model.CanEdit.Should().BeFalse();
        model.CanConfigure.Should().BeFalse();
        model.CanTest.Should().BeFalse();
        model.CanReplaceKey.Should().BeFalse();
    }

    [Fact]
    public async Task A_failed_test_keeps_the_connection_and_says_what_happened()
    {
        const string Message = "Bland refused that key. Check it in your Bland account, then paste it again.";
        var model = Open();
        server.Answer("GET", path, new PhoneConnectionViewResponse(null, kinds, true));
        server.Answer("PUT", path, Pending());
        var failed = Connection("failed") with { LastError = Message, TestedAt = testedAt };
        server.Answer("POST", $"{path}/test", new PhoneConnectionTestResponse(false, "invalid_key", Message, failed));

        await model.Load();
        model.OpenConnect();
        model.Key = SampleKey();
        await model.ConnectAndTest();

        model.Editing.Should().BeTrue("the sheet stays open so the key can be fixed");
        model.Problem.Should().Be(Message);
        model.Connection!.Status.Should().Be("failed");
        model.Connection.LastError.Should().Be(Message);
    }

    #endregion

    #region Private Methods

    private PhoneConnectionViewModel Open(string role = "owner", PhoneConnectionResponse? connection = null, bool allowed = true)
    {
        var api = server.CreateApi();
        var session = new SessionState(api, new ShareInbox());
        session.Begin(Samples.Session(role));
        server.Answer("GET", path, new PhoneConnectionViewResponse(connection, kinds, allowed));
        return new(api, session, NullLogger<PhoneConnectionViewModel>.Instance);
    }

    private static PhoneConnectionResponse Connection(string status) =>
        new("bland", "Bland", true, status, testedAt, status == "failed" ? "The key was refused." : null);

    private static PhoneConnectionResponse Pending() => Connection("pending") with { TestedAt = null, LastError = null };

    private static PhoneConnectionResponse Ready() => Connection("ready");

    private static string SampleKey() => Guid.NewGuid().ToString("N");

    #endregion
}
