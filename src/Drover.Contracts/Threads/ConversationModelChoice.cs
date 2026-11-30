namespace Drover.Contracts.Threads;

/// <summary>
/// The models a conversation may answer with. <see cref="BotModel"/> is the bot's own model, named
/// <see cref="BotModelName"/>; it answers while <see cref="Chosen"/> is null. <see cref="Chosen"/> is the model the
/// conversation answers with in its place. <see cref="Models"/> are the models it may choose. Newer clients ask for
/// all connections; older clients receive the bot connection they have always received.
/// </summary>
public sealed record ConversationModelChoice(
    string BotModel,
    string BotModelName,
    string? Chosen,
    IReadOnlyList<ConversationModelOption> Models,
    Guid? BotModelConnectionId = null,
    Guid? ChosenConnectionId = null);

/// <summary>One model a conversation may choose: its id, the name people read, and its connection when supplied.</summary>
public sealed record ConversationModelOption(
    string Model,
    string Name,
    Guid? ConnectionId = null,
    string? Provider = null);

/// <summary>The model the conversation answers with from its next run. Null, or the bot's own model, goes back to the bot's.</summary>
public sealed record ChooseModelRequest(string? Model, Guid? ConnectionId = null);
