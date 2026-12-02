namespace Drover.Client;

/// <summary>
/// The space's one phone connection, which is how a bot places outbound calls. A key is sent when connecting or
/// replacing one and never comes back. The server allows reading to any member and every change to owners and admins.
/// </summary>
public sealed partial class DroverApi
{
    #region Phone Connection

    public Task<PhoneConnectionViewResponse> GetPhoneConnection(Guid spaceId, CancellationToken cancellationToken = default) =>
        Get<PhoneConnectionViewResponse>($"{Space(spaceId)}/phone-connection", cancellationToken);

    public Task<PhoneConnectionResponse> SetPhoneConnection(Guid spaceId, SetPhoneConnectionRequest request, CancellationToken cancellationToken = default) =>
        Send<PhoneConnectionResponse>(HttpMethod.Put, $"{Space(spaceId)}/phone-connection", request, cancellationToken);

    public Task<PhoneConnectionResponse> ReplacePhoneConnectionKey(Guid spaceId, ReplacePhoneKeyRequest request, CancellationToken cancellationToken = default) =>
        Send<PhoneConnectionResponse>(HttpMethod.Post, $"{Space(spaceId)}/phone-connection/key", request, cancellationToken);

    public Task<PhoneConnectionTestResponse> TestPhoneConnection(Guid spaceId, CancellationToken cancellationToken = default) =>
        Post<PhoneConnectionTestResponse>($"{Space(spaceId)}/phone-connection/test", null, cancellationToken);

    public Task DisconnectPhoneConnection(Guid spaceId, CancellationToken cancellationToken = default) =>
        SendForNothing(HttpMethod.Delete, $"{Space(spaceId)}/phone-connection", cancellationToken);

    #endregion
}
