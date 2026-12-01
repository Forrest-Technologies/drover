namespace Drover.Presentation.Tests.ViewModels.Chat;

/// <summary>
/// A conversation sending a file in pieces. The setup matches the workspace the other conversation tests open.
/// Every name here is a sample.
/// </summary>
public sealed class ConversationViewModelTests : WorkspaceTest
{
    #region Private Fields

    private static readonly Guid connectionId = Guid.Parse("0196f1a0-0000-7000-8000-000000000003");

    private static readonly Guid botId = Guid.Parse("0196f1a0-0000-7000-8000-000000000004");

    private static readonly Guid threadId = Guid.Parse("0196f1a0-0000-7000-8000-000000000005");

    #endregion

    #region Constructors

    public ConversationViewModelTests()
        : base(new StreamPresence())
    {
        Server.Answer("GET", $"{Space}/model-connections", new[] { Connection });
        Server.Answer("GET", $"{Space}/bots", new[] { Marshal });
        Server.Answer("GET", $"{Space}/bots/{botId}/threads", new[] { Thread() });
        Server.Answer("PUT", $"{Space}/bots/{botId}/main-thread", Thread());
        Server.Answer("GET", $"{Space}/threads/{threadId}", Thread());
        Server.Answer("GET", $"{Space}/threads/{threadId}/messages", Array.Empty<MessageResponse>());
    }

    #endregion

    #region Properties

    private static ModelConnectionSummary Connection { get; } =
        new(connectionId, "Sample connection", "venice", null, true, "connected", null, [], null, null);

    private static BotSummary Marshal { get; } =
        new(botId, "Marshal", "marshal", "Sample instructions", connectionId, "sample-default", "active");

    #endregion

    #region Public Methods

    [Fact]
    public async Task A_large_picked_file_is_sent_in_chunks_and_removed_with_delete()
    {
        var sessionId = Guid.Parse("0196f1a0-0000-7000-8000-0000000000aa");
        var fileId = Guid.Parse("0196f1a0-0000-7000-8000-0000000000ab");
        var uploads = $"{Space}/threads/{threadId}/uploads";
        var session = $"{Space}/uploads/{sessionId}";
        Server.Answer(
            "GET",
            $"{Space}/threads/{threadId}/attachment-rules",
            new AttachmentRules(1024, 10, true, true, UploadProtocol.Version, 4, 30, 24));
        Server.Answer("DELETE", $"{Space}/files/{fileId}", HttpStatusCode.NoContent);
        var offset = 0;
        Server.Handle("POST", uploads, _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Created);
            response.Headers.Location = new Uri($"{session}", UriKind.Relative);
            response.Headers.TryAddWithoutValidation("Upload-Offset", "0");
            return response;
        });
        Server.Handle("PATCH", session, request =>
        {
            offset += (int)(request.Content?.Headers.ContentLength ?? 0);
            var response = new HttpResponseMessage(HttpStatusCode.NoContent);
            response.Headers.TryAddWithoutValidation("Upload-Offset", offset.ToString(CultureInfo.InvariantCulture));
            return response;
        });
        Server.Handle("POST", $"{session}/complete", _ => new(HttpStatusCode.Created)
        {
            Content = JsonContent.Create(
                new FileResponse(fileId, "notes.txt", "text/plain", FileKinds.Text, 10),
                options: new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await Go($"/talk/{botId}");
        await Until(() => Talk.MainPane!.Composer.FieldName.Should().Be("Message to Marshal"));

        await Do(() => Talk.MainPane!.Composer.Chosen([new SamplePickedFile("notes.txt", new byte[10])]));
        await Until(() => Talk.MainPane!.Composer.Attachments.Should().ContainSingle().Which.Phase.Should().Be(UploadPhase.Ready));
        await Do(() => Talk.MainPane!.Composer.Remove(Talk.MainPane.Composer.Attachments[0].Id));

        await Until(() => Talk.MainPane!.Composer.Attachments.Should().BeEmpty());
        Server.Sent("PATCH", session).Should().NotBeEmpty();
        Server.Sent("DELETE", $"{Space}/files/{fileId}").Should().ContainSingle();
    }

    #endregion

    #region Private Methods

    private static ThreadSummary Thread() =>
        new(threadId, botId, null, false, DateTimeOffset.UnixEpoch, null, IsMain: true);

    #endregion
}
