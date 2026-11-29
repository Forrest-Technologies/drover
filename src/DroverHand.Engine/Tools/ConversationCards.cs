namespace DroverHand.Engine.Tools;

/// <summary>The built-in tool that returns a validated card through the ordinary tool result.</summary>
public static class ConversationCards
{
    #region Properties

    public const string ShowName = "conversation.show";

    #endregion

    #region Public Methods

    public static IServiceCollection AddConversationCards(this IServiceCollection services) =>
        services.AddSingleton(provider => Show(PolicyService.Cards(provider.GetRequiredService<IOptions<DeploymentPolicyOptions>>().Value.Rules)));

    public static BuiltinTool Show(CardCeilings limits) =>
        new(
            ShowName,
            "Show a card",
            """
            Shows a card at the end of your reply: quick replies, choices, a short form, a checklist, a table, or a
            board of figures. DroverHand adds "Something else" to choices so the person can answer in their own words.
            Their answer becomes their next message. Do not use a card to ask for a password or key.
            """,
            ConversationCardSchema.Build(limits),
            ToolSensitivity.Read,
            (call, _) => Task.FromResult(Write(call, limits)))
        {
            IsIdempotent = true,
        };

    #endregion

    #region Private Methods

    private static JsonElement Write(BuiltinToolCall call, CardCeilings limits)
    {
        if (call.EarlierCallsOfSameTool >= limits.MaxCardsPerReply)
        {
            throw new BuiltinToolException($"A reply can show at most {limits.MaxCardsPerReply} cards.");
        }

        var card = ConversationCardValidation.Read(call.RedactJson(call.Arguments), limits);
        var stored = JsonSerializer.SerializeToUtf8Bytes<CardSpec>(card with { Fallback = CardText.Plain(card) });

        if (stored.Length > limits.MaxCardBytes)
        {
            throw new BuiltinToolException($"A card is at most {limits.MaxCardBytes} bytes.");
        }

        return JsonElement.Parse(stored);
    }

    #endregion
}
