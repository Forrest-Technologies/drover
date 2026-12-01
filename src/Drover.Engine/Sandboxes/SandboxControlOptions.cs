namespace Drover.Engine.Sandboxes;

/// <summary>
/// Settings for a person's own actions on a bot's sandbox, bound from <c>Drover:Sandbox</c>. A value below one
/// second is not a usable command window, so one is read as one second; there is no upper bound.
/// </summary>
public sealed class SandboxControlOptions
{
    #region Properties

    /// <summary>
    /// How many seconds a person's command in a bot's sandbox may run before it is stopped. The request waits for
    /// the command, so this is also how long the person's request may hold. Defaults to five minutes; there is no
    /// ceiling, the operator decides.
    /// </summary>
    public int PersonCommandSeconds { get; set; } = DefaultPersonCommandSeconds;

    #endregion

    #region Constants

    public const string Section = "Drover:Sandbox";

    public const int DefaultPersonCommandSeconds = 300;

    #endregion
}
