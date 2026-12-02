namespace Drover.Client;

/// <summary>Suggested rules a conversation offers to keep.</summary>
public sealed partial class DroverApi
{
    #region Rule Suggestions

    /// <summary>
    /// Answers a suggested rule. Yes adds it. No leaves it unadded. A suggestion that was declined can still be added.
    /// </summary>
    public Task<RuleSuggestionResponse> AnswerRuleSuggestion(
        Guid spaceId,
        Guid suggestionId,
        bool yes,
        CancellationToken cancellationToken = default) =>
        Post<RuleSuggestionResponse>(
            $"{Space(spaceId)}/rule-suggestions/{suggestionId}/answer",
            new AnswerRuleSuggestionRequest(yes ? "yes" : "no"),
            cancellationToken);

    #endregion
}
