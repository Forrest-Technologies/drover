namespace Drover.Engine.Tools;

/// <summary>The built-in tool that returns a validated card through the ordinary tool result.</summary>
public static class ConversationCards
{
    #region Properties

    public const string ShowName = "conversation.show";

    public const string RunGuidance =
        """
        Inline UI: you have the conversation_show tool to render native UI cards directly in the conversation.
        Use conversation_show with kind "board" for live figures, stock quotes, metrics, and status, "table" for
        comparisons, and "checklist", "form", "choices", or "replies" for progress and interactive input.
        When asked for a UI or structured display, call conversation_show instead of creating standalone HTML files or
        sandbox screenshots.
        """;

    #endregion

    #region Public Methods

    public static IServiceCollection AddConversationCards(this IServiceCollection services) =>
        services.AddSingleton(provider => Show(PolicyService.Cards(provider.GetRequiredService<IOptions<DeploymentPolicyOptions>>().Value.Rules)));

    public static BuiltinTool Show(CardCeilings limits) =>
        new(
            ShowName,
            "Show a card",
            """
            Renders an inline UI card in the conversation at the end of your reply. Use this tool whenever the person
            asks for a UI, quote, live figures, or structured display instead of writing standalone HTML files or
            screenshots in a sandbox. Kinds: board (live figures, quotes, metrics, and status), table (structured
            comparisons), checklist (step progress), form (short structured input), choices (pick from options), and
            replies (quick reply buttons). DroverHand adds "Something else" to choices so the person can answer in
            their own words. Their answer becomes their next message. Do not use a card to ask for a password or key.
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
