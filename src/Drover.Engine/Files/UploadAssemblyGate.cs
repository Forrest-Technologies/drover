namespace Drover.Engine.Files;

/// <summary>How many resumable uploads may assemble their final file at once, on the whole server.</summary>
public sealed class UploadAssemblyGate(IOptions<DeploymentPolicyOptions> deployment)
{
    #region Private Fields

    private readonly SemaphoreSlim slots = new(Slots(deployment), Slots(deployment));

    #endregion

    #region Public Methods

    public Task Wait(CancellationToken cancellationToken) => slots.WaitAsync(cancellationToken);

    public void Release() => slots.Release();

    #endregion

    #region Private Methods

    /// <summary><see cref="int.MaxValue"/> is no limit on other rules and is not a semaphore count.</summary>
    private static int Slots(IOptions<DeploymentPolicyOptions> deployment)
    {
        var configured = deployment.Value.Rules.MaxConcurrentUploadAssemblies;
        return configured is > 0 and < int.MaxValue ? configured : 1;
    }

    #endregion
}
