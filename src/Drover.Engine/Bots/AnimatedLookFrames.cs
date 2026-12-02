namespace Drover.Engine.Bots;

/// <summary>The frames, timing and words of each state an animated look can hold.</summary>
internal static class AnimatedLookFrames
{
    #region Public Methods

    /// <summary>A short loop is four frames of a run state and two of an expression.</summary>
    public static int Desired(string state) =>
        BotLookStates.Expressions.Contains(state, StringComparer.Ordinal) ? 2 : 4;

    public static int Milliseconds(string state) => state switch
    {
        BotLookStates.Thinking => 240,
        BotLookStates.Writing => 200,
        BotLookStates.Tool => 160,
        BotLookStates.Waiting => 400,
        BotLookStates.Idle => 800,
        BotLookStates.Failed => 300,
        BotLookStates.Talking => 120,
        BotLookStates.Yes or BotLookStates.No => 160,
        BotLookStates.Excited => 120,
        BotLookStates.Curious or BotLookStates.Sorry => 300,
        _ => 500,
    };

    public static string Prompt(string description, string state, int index, int count) =>
        $"{Character(description)} {Motion(state)} This is frame {index + 1} of {count} of the {state} state.";

    #endregion

    #region Private Methods

    private static string Character(string description) =>
        string.IsNullOrWhiteSpace(description)
            ? "Draw one made-up character."
            : $"{description} Keep the same character, colours, and style in every frame.";

    private static string Motion(string state) => state switch
    {
        BotLookStates.Thinking => "Looking up and to one side, one hand near the chin, thinking.",
        BotLookStates.Writing => "Looking down at a page, writing with one hand.",
        BotLookStates.Tool => "Both hands busy with a tool, focused on the work.",
        BotLookStates.Waiting => "Standing patiently, facing forward, as if waiting for someone.",
        BotLookStates.Idle => "Relaxed and a little bored, eyes half closed.",
        BotLookStates.Failed => "Disappointed, shoulders down, looking away.",
        BotLookStates.Talking => "Mouth open as if speaking, mid sentence.",
        BotLookStates.Yes => "Nodding, head dipped slightly.",
        BotLookStates.No => "Shaking the head, turned slightly to one side.",
        BotLookStates.Excited => "Smiling widely with both hands raised.",
        BotLookStates.Curious => "Head tilted, one hand under the chin.",
        BotLookStates.Sorry => "Apologetic, hands together, looking down a little.",
        _ => "Standing at ease, facing forward, eyes open.",
    };

    #endregion
}
