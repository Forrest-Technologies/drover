namespace Drover.Server.Phone;

/// <summary>
/// The space's one phone connection, which is how a bot places outbound calls. Reading it, connecting it,
/// replacing its key and disconnecting it run under the tenant scope filter. Testing waits on the provider, so it
/// sits outside the filter and the service opens its own short scopes around the call. Any member may read; only an
/// owner or admin may change or test. No response carries the key: the connection says <c>HasKey</c> and nothing more.
/// </summary>
public static class PhoneConnectionEndpoints
{
    #region Public Methods

    public static IEndpointRouteBuilder MapPhoneConnectionEndpoints(this RouteGroupBuilder space)
    {
        var scoped = space.MapGroup("/phone-connection").AddEndpointFilter<TenantScopeFilter>();
        scoped.MapGet("/", Read).WithName("GetPhoneConnection");
        scoped.MapPut("/", Set).RequireSpaceRole(MembershipRole.Admin).WithName("SetPhoneConnection");
        scoped.MapPost("/key", ReplaceKey).RequireSpaceRole(MembershipRole.Admin).WithName("ReplacePhoneConnectionKey");
        scoped.MapDelete("/", Disconnect).RequireSpaceRole(MembershipRole.Admin).WithName("DisconnectPhoneConnection");

        var calling = space.MapGroup("/phone-connection");
        calling.MapPost("/test", Test).RequireSpaceRole(MembershipRole.Admin).WithName("TestPhoneConnection");
        return space;
    }

    #endregion

    #region Endpoints

    private static async Task<Ok<PhoneConnectionViewResponse>> Read(HttpContext context, PhoneConnectionService phones)
    {
        var view = await phones.Read(context.RequestAborted);
        return TypedResults.Ok(new PhoneConnectionViewResponse(
            view.Connection is { } connection ? ToResponse(connection, view.Kinds) : null,
            [.. view.Kinds.Select(ToKind)],
            view.PhoneCallsAllowed));
    }

    private static async Task<Results<Ok<PhoneConnectionResponse>, ProblemHttpResult>> Set(
        SetPhoneConnectionRequest request,
        HttpContext context,
        PhoneConnectionService phones)
    {
        var change = await phones.Set(request, context.GetSpaceAccess().UserId, context.RequestAborted);

        if (change.Problem is { } problem)
        {
            return TypedResults.Problem(title: problem, statusCode: StatusCodes.Status400BadRequest);
        }

        return TypedResults.Ok(ToResponse(change.Connection!, phones.OfferedKinds()));
    }

    private static async Task<Results<Ok<PhoneConnectionResponse>, NotFound, ProblemHttpResult>> ReplaceKey(
        ReplacePhoneKeyRequest request,
        HttpContext context,
        PhoneConnectionService phones)
    {
        var change = await phones.ReplaceKey(request.ApiKey, context.GetSpaceAccess().UserId, context.RequestAborted);

        if (change.Problem is { } problem)
        {
            return TypedResults.Problem(title: problem, statusCode: StatusCodes.Status400BadRequest);
        }

        return change.Connection is { } connection ? TypedResults.Ok(ToResponse(connection, phones.OfferedKinds())) : TypedResults.NotFound();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Disconnect(HttpContext context, PhoneConnectionService phones)
    {
        var change = await phones.Disconnect(context.GetSpaceAccess().UserId, context.RequestAborted);

        if (change.Problem is { } problem)
        {
            return TypedResults.Problem(title: problem, statusCode: StatusCodes.Status400BadRequest);
        }

        return change.Connection is not null ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<PhoneConnectionTestResponse>, NotFound, ProblemHttpResult>> Test(HttpContext context, PhoneConnectionService phones)
    {
        var test = await phones.Test(context.RequestAborted);

        if (test is null)
        {
            return TypedResults.NotFound();
        }

        if (test.Problem is { } problem)
        {
            return TypedResults.Problem(title: problem, statusCode: StatusCodes.Status400BadRequest);
        }

        var result = test.Result!;
        return TypedResults.Ok(new PhoneConnectionTestResponse(
            result.Succeeded,
            result.Failure?.ToWireName(),
            result.Message,
            ToResponse(test.Connection!, phones.OfferedKinds())));
    }

    #endregion

    #region Private Methods

    private static PhoneConnectionResponse ToResponse(PhoneConnection connection, IReadOnlyList<IPhoneCallerProvider> kinds) =>
        new(
            connection.Kind,
            kinds.FirstOrDefault(kind => kind.Kind == connection.Kind)?.DisplayName ?? connection.Kind,
            connection.KeySecretId is not null,
            connection.Status.ToString().ToLowerInvariant(),
            connection.TestedAt,
            connection.LastError);

    private static PhoneConnectionKindResponse ToKind(IPhoneCallerProvider kind) =>
        new(kind.Kind, kind.DisplayName, kind.KeyHint ?? string.Empty);

    #endregion
}
