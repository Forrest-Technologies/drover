namespace Drover.Presentation.Tests.Chat;

public sealed class ToolCardsTests
{
    [Fact]
    public void Phone_call_tool_card_uses_plain_words_and_shows_number_summary()
    {
        var arguments =
            """
            {
              "phone_number": "+15555550100",
              "task": "Confirm Tuesday at ten, and ask whether another time is better.",
              "first_sentence": "Hello, I am calling to confirm your appointment.",
              "voice": "warm",
              "max_duration_minutes": 5
            }
            """;
        var call = new ToolCallView(
            Guid.CreateVersion7(),
            "phone.call",
            "phone.call",
            arguments,
            "ask",
            "awaiting_approval",
            Details:
            [
                new("max_duration_minutes", "5 minutes"),
                new("provider", "Fake phone"),
            ]);

        var card = call.ToCard();

        card.Label.Should().Be("Placing a phone call");
        card.Request.Should().Be("place a phone call");
        card.Summary.Should().Be("+15555550100");
        card.Facts.Select(fact => (fact.Name, fact.Value)).Should().Equal(
            ("Number", "+15555550100"),
            ("Task", "Confirm Tuesday at ten, and ask whether another time is better."),
            ("First sentence", "Hello, I am calling to confirm your appointment."),
            ("Voice", "warm"),
            ("Duration", "5 minutes"),
            ("Provider", "Fake phone"));
    }
}
