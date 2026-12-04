namespace Drover.Server.Voice.Avatars;

/// <summary>Opens the bot’s optional avatar with the space’s Simli connection.</summary>
internal sealed class CallAvatars(SimliConnection connection, SimliProvider provider)
{
    #region Private Fields

    private int occupied;

    #endregion

    #region Public Methods

    public CallAvatar? ForCall(CallPlan plan, ILogger logger)
    {
        if (!connection.Available || plan.SimliFaceId is not { } face)
        {
            return null;
        }

        return new CallAvatar(async (show, cancellationToken) =>
        {
            if (Interlocked.CompareExchange(ref occupied, 1, 0) != 0)
            {
                return;
            }

            try
            {
                if (await connection.Key(plan.SpaceId, plan.UserId, cancellationToken) is not { } key)
                {
                    return;
                }

                using var opening = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                opening.CancelAfter(TimeSpan.FromSeconds(15));
                await using var avatar = await provider.Open(key, face, opening.Token);
                await show(avatar, cancellationToken);
            }
            finally
            {
                Volatile.Write(ref occupied, 0);
            }
        }, logger);
    }

    #endregion
}
