namespace Drover.Presentation.Tests.ViewModels.Chat;

public sealed class ChatRowsQuoteTests
{
    #region Public Methods

    [Fact]
    public void Quote_name_reads_answer_to_the_card_title()
    {
        var quote = new QuoteView(null, "Which report?", Guid.NewGuid(), null, true);

        ChatRows.QuoteName(quote, "Sample bot").Should().Be("Answer to Which report?.");
    }

    [Fact]
    public void Quote_name_falls_back_to_the_bots_question()
    {
        var quote = new QuoteView(null, null, Guid.NewGuid(), null, false);

        ChatRows.QuoteName(quote, "Sample bot").Should().Be("Answer to Sample bot's question.");
    }

    #endregion
}
