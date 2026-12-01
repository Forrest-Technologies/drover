namespace Drover.Server.Files;

/// <summary>
/// Resumable uploads. The route speaks version 1.0.0 of the exchange: create, append, status, complete, and abort.
/// Bytes are not held inside a tenant transaction, so these routes do not use the scope filter.
/// </summary>
public static class UploadEndpoints
{
    #region Private Fields

    private const int ChecksumStatus = 460;

    #endregion

    #region Public Methods

    public static IEndpointRouteBuilder MapUploadEndpoints(this RouteGroupBuilder space)
    {
        var rules = ((IEndpointRouteBuilder)space).ServiceProvider
            .GetRequiredService<IOptions<DeploymentPolicyOptions>>().Value.Rules;
        var chunk = DeploymentPolicy.ChunkBytesOf(rules);

        space.MapPost("/threads/{threadId:guid}/uploads", CreateThread)
            .WithName("CreateThreadUpload")
            .WithSummary("Opens a resumable upload for a conversation. The server reserves no bytes until a chunk is stored.");
        space.MapPost("/projects/{projectId:guid}/uploads", CreateProject)
            .WithName("CreateProjectUpload")
            .WithSummary("Opens a resumable upload for a shared project file. The caller must be an owner or an admin.");
        space.MapMethods("/uploads/{sessionId:guid}", [HttpMethods.Head], Head)
            .WithName("HeadUpload")
            .WithSummary("The committed offset of an upload the caller opened.");
        space.MapPatch("/uploads/{sessionId:guid}", Append)
            .WithBodyLimit(chunk)
            .WithName("AppendUpload")
            .WithSummary("Stores the next chunk, or acknowledges an exact replay of the previous one.");
        space.MapPost("/uploads/{sessionId:guid}/complete", Complete)
            .WithName("CompleteUpload")
            .WithSummary("Checks the stored bytes and publishes the file. The same completion returns the same file.");
        space.MapDelete("/uploads/{sessionId:guid}", Abort)
            .WithName("AbortUpload")
            .WithSummary("Drops an upload the caller opened and releases the bytes it reserved.");
        space.MapMethods("/uploads/{sessionId:guid}", [HttpMethods.Options], Options)
            .WithName("OptionsUpload")
            .WithSummary("Says which resumable upload version this server speaks.");
        return space;
    }

    #endregion

    #region Endpoints

    private static Task<IResult> CreateThread(
        Guid threadId,
        string? name,
        HttpContext context,
        UploadSessionService sessions) =>
        Create(context, sessions, threadId, null, name);

    private static Task<IResult> CreateProject(
        Guid projectId,
        string? name,
        HttpContext context,
        UploadSessionService sessions) =>
        Create(context, sessions, null, projectId, name);

    private static async Task<IResult> Create(
        HttpContext context,
        UploadSessionService sessions,
        Guid? threadId,
        Guid? projectId,
        string? name)
    {
        var access = context.GetSpaceAccess();
        var length = ReadLength(context.Request, out var defer, out var badLength);
        var result = await sessions.Create(
            access.SpaceId,
            access.UserId,
            threadId,
            projectId,
            name,
            badLength ? -1 : length,
            defer,
            Protocol(context.Request),
            context.RequestAborted);

        if (result.View is { } view && result.Problem is UploadProblem.None)
        {
            WriteSession(context, view);
            context.Response.Headers.Location = $"/api/spaces/{access.SpaceId}/uploads/{view.Id}";
            return Results.StatusCode(StatusCodes.Status201Created);
        }

        return Answer(context, result);
    }

    private static async Task<IResult> Head(Guid sessionId, HttpContext context, UploadSessionService sessions)
    {
        var access = context.GetSpaceAccess();
        var result = await sessions.Head(access.SpaceId, access.UserId, sessionId, context.RequestAborted);
        if (result.View is { } view && result.Problem is UploadProblem.None)
        {
            WriteSession(context, view);
            return Results.StatusCode(StatusCodes.Status200OK);
        }

        return Answer(context, result);
    }

    private static async Task<IResult> Append(Guid sessionId, HttpContext context, UploadSessionService sessions)
    {
        var access = context.GetSpaceAccess();
        var request = context.Request;
        int? chunkLength = null;
        if (request.Headers.ContainsKey("Upload-Chunk-Length"))
        {
            if (!int.TryParse(request.Headers["Upload-Chunk-Length"], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            {
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            }

            chunkLength = parsed;
        }

        var offsetOk = long.TryParse(
            request.Headers["Upload-Offset"],
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var offset);
        var type = request.ContentType?.Split(';')[0].Trim();
        var result = await sessions.Append(
            access.SpaceId,
            access.UserId,
            sessionId,
            offsetOk ? offset : -1,
            request.Headers["Upload-Checksum"].ToString(),
            chunkLength,
            request.ContentLength,
            string.Equals(type, "application/offset+octet-stream", StringComparison.OrdinalIgnoreCase),
            request.Headers.ContainsKey("Upload-Length") || request.Headers.ContainsKey("Upload-Defer-Length"),
            Protocol(request),
            request.Body,
            context.RequestAborted);

        if (result.View is { } view && result.Problem is UploadProblem.None)
        {
            WriteSession(context, view);
            return Results.StatusCode(StatusCodes.Status204NoContent);
        }

        return Answer(context, result);
    }

    private static async Task<IResult> Complete(
        Guid sessionId,
        UploadCompletion claim,
        HttpContext context,
        UploadSessionService sessions)
    {
        var access = context.GetSpaceAccess();
        if (!Protocol(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        }

        var result = await sessions.Complete(
            access.SpaceId,
            access.UserId,
            sessionId,
            claim.Length,
            claim.Sha256,
            context.RequestAborted);
        if (result.File is { } file)
        {
            if (result.View is { } view)
            {
                WriteSession(context, view);
            }

            var body = file.ProjectId is null ? (object)file.ToResponse() : file.ToProjectFileResponse();
            return result.Repeated
                ? Results.Ok(body)
                : Results.Created($"/api/spaces/{access.SpaceId}/files/{file.Id}", body);
        }

        return Answer(context, result);
    }

    private static async Task<IResult> Abort(Guid sessionId, HttpContext context, UploadSessionService sessions)
    {
        var access = context.GetSpaceAccess();
        if (!Protocol(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        }

        var result = await sessions.Abort(access.SpaceId, access.UserId, sessionId, context.RequestAborted);
        return result.Problem is UploadProblem.None
            ? Results.StatusCode(StatusCodes.Status204NoContent)
            : Answer(context, result);
    }

    private static IResult Options(HttpContext context, IOptions<DeploymentPolicyOptions> deployment)
    {
        context.Response.Headers[UploadProtocol.Header] = UploadProtocol.Version;
        var chunk = DeploymentPolicy.ChunkBytesOf(deployment.Value.Rules);
        context.Response.Headers["Upload-Chunk-Size"] = chunk.ToString(CultureInfo.InvariantCulture);
        context.Response.Headers.CacheControl = "no-store";
        return Results.StatusCode(StatusCodes.Status204NoContent);
    }

    #endregion

    #region Private Helpers

    private static IResult Answer(HttpContext context, UploadResult result)
    {
        if (result.RetryAfterSeconds is { } retry
            && result.Problem is UploadProblem.RateLimited or UploadProblem.Assembling)
        {
            context.Response.Headers.RetryAfter = retry.ToString(CultureInfo.InvariantCulture);
        }

        var status = StatusOf(result);
        if (result.View is not null && status is not StatusCodes.Status404NotFound and not StatusCodes.Status410Gone)
        {
            WriteSession(context, result.View);
        }
        else if (status is not StatusCodes.Status404NotFound)
        {
            context.Response.Headers[UploadProtocol.Header] = UploadProtocol.Version;
        }

        if (result.Refusal is null)
        {
            return Results.StatusCode(status);
        }

        return TypedResults.Problem(
            title: result.Detail,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["refusal"] = result.Refusal });
    }

    private static int StatusOf(UploadResult result) => result.Problem switch
    {
        UploadProblem.NotFound => StatusCodes.Status404NotFound,
        UploadProblem.Gone => StatusCodes.Status410Gone,
        UploadProblem.Conflict => StatusCodes.Status409Conflict,
        UploadProblem.RateLimited => StatusCodes.Status429TooManyRequests,
        UploadProblem.Assembling => StatusCodes.Status202Accepted,
        UploadProblem.Storage => StatusCodes.Status503ServiceUnavailable,
        UploadProblem.BadRequest => StatusCodes.Status400BadRequest,
        UploadProblem.LengthRequired => StatusCodes.Status411LengthRequired,
        UploadProblem.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
        UploadProblem.UnsupportedMedia => StatusCodes.Status415UnsupportedMediaType,
        UploadProblem.Refused => result.Refusal switch
        {
            FileRefusals.TooLarge => StatusCodes.Status413PayloadTooLarge,
            FileRefusals.StorageUnavailable => StatusCodes.Status503ServiceUnavailable,
            FileRefusals.ChecksumMismatch => ChecksumStatus,
            FileRefusals.UploadExpired => StatusCodes.Status410Gone,
            _ => StatusCodes.Status422UnprocessableEntity,
        },
        _ => StatusCodes.Status400BadRequest,
    };

    private static void WriteSession(HttpContext context, UploadView view)
    {
        var headers = context.Response.Headers;
        headers[UploadProtocol.Header] = UploadProtocol.Version;
        headers["Upload-Offset"] = view.Offset.ToString(CultureInfo.InvariantCulture);
        headers["Upload-Chunk-Size"] = view.ChunkBytes.ToString(CultureInfo.InvariantCulture);
        headers["Upload-Expires"] = view.ExpiresAt.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture);
        headers.CacheControl = "no-store";
        if (view.LengthDeferred)
        {
            headers["Upload-Defer-Length"] = "1";
        }
        else if (view.Length is { } length)
        {
            headers["Upload-Length"] = length.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static bool Protocol(HttpRequest request) =>
        string.Equals(request.Headers[UploadProtocol.Header].ToString(), UploadProtocol.Version, StringComparison.Ordinal);

    private static long? ReadLength(HttpRequest request, out bool defer, out bool bad)
    {
        var deferHeader = request.Headers["Upload-Defer-Length"].ToString();
        var hasDefer = deferHeader.Length > 0;
        var hasLength = request.Headers.ContainsKey("Upload-Length");
        defer = false;
        bad = false;
        if (hasDefer && deferHeader != "1")
        {
            bad = true;
            return null;
        }

        if (hasLength == hasDefer)
        {
            bad = true;
            return null;
        }

        if (!hasLength)
        {
            defer = true;
            return null;
        }

        if (!long.TryParse(request.Headers["Upload-Length"], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            bad = true;
            return null;
        }

        return parsed;
    }

    #endregion
}
