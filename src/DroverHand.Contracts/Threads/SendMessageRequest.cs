namespace DroverHand.Contracts.Threads;

/// <summary>
/// A message for the thread's bot. <see cref="WhenBusy"/> says what happens if the bot is still working on an
/// earlier one: <c>steer</c> (the default) hands it to that run at its next step, <c>queue</c> holds it until the
/// run has ended. Either way the message is stored at once and never refused for arriving early.
/// <see cref="FileIds"/> are files the sender uploaded to this thread and has not sent yet, in the order they go
/// with the message; a message with files may have no text. <see cref="Answer"/> answers a card, and the server
/// writes its words from the stored card.
/// </summary>
public sealed record SendMessageRequest(
    string? Text,
    string? WhenBusy = null,
    IReadOnlyList<Guid>? FileIds = null,
    CardAnswer? Answer = null);

/// <summary>The values of <see cref="SendMessageRequest.WhenBusy"/>.</summary>
public static class BusyModes
{
    #region Modes

    public const string Steer = "steer";

    public const string Queue = "queue";

    #endregion
}

/// <summary>
/// The stored message and the run that answers it. For a message sent while the bot was working, that is the run
/// already under way: the message is pending (it has no position yet) and the run's events say when it is delivered.
/// </summary>
public sealed record SendMessageResponse(MessageResponse Message, RunSummary Run);

/// <summary>
/// A new version of a person's message: <see cref="Text"/> replaces its words, and any files sent with it go with it.
/// The message and everything after it are kept as the earlier version, and a new run answers the edit.
/// </summary>
public sealed record EditMessageRequest(string? Text);

/// <summary>
/// Rewrites the words of a reply in place, with no new version and no new run. <see cref="Was"/> is the text the
/// caller saw; when it is no longer the text, nothing changes (409), so two screens cannot overwrite each other.
/// </summary>
public sealed record ChangeMessageRequest(string? Text, string? Was = null);

/// <summary>
/// The messages a deletion took out of the conversation, and until when it can be undone. <see cref="UndoUntil"/> is
/// null when it cannot: an unsent message that was still pending.
/// </summary>
public sealed record DeletedMessagesResponse(IReadOnlyList<Guid> Ids, DateTimeOffset? UndoUntil);
