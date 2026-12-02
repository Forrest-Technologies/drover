namespace Drover.Presentation.Tests.ViewModels.Chat;

public sealed class AgentCardsTests
{
    #region Private Fields

    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);

    private static readonly Guid person = Guid.Parse("0196f1a0-0000-7000-8000-000000000133");

    #endregion

    #region Public Methods

    [Fact]
    public void The_live_run_and_reopened_conversation_show_the_same_cards_and_answers()
    {
        var events = Read<RunEventResponse[]>("agent-cards.json");
        var run = RunReducer.Apply(RunView.Start(events[0].RunId), events);
        var reader = new CardReader(person, ReadOnly: false, IsShared: false);
        var live = run.Messages.ToChatMessages(run.ToolCalls.ToDictionary(call => call.ToolCallId), run, cardReader: reader);
        var stored = Read<MessageResponse[]>("agent-cards.messages.json").Select(MessageView.From).ToChatMessages(cardReader: reader);

        var cards = stored.AllTools().Where(tool => tool.Card is not null).ToList();
        cards.Should().HaveCount(6, "an answer to one card leaves the other cards of the same run in place");
        live.AllTools().Select(tool => (JsonSerializer.Serialize<CardSpec>(tool.Card!), tool.CardStatus?.Note))
            .Should().Equal(cards.Select(tool => (JsonSerializer.Serialize<CardSpec>(tool.Card!), tool.CardStatus?.Note)));
        var answered = cards.Single(tool => tool.Card is ChoicesSpec);
        answered.Card!.Title.Should().Be("[Sample report](https://example.test)");
        answered.CardStatus!.Note.Should().Be("You chose Returns.");
        cards.Should().OnlyContain(tool => !TurnLedger.Folds(tool) && ChatRows.Shape(tool, null) == ToolCardShape.Card);
    }

    [Fact]
    public void Sibling_cards_stay_open_in_the_client_after_one_is_answered()
    {
        var reader = new CardReader(person, ReadOnly: false, IsShared: false);
        var cards = Read<MessageResponse[]>("agent-cards.messages.json").Select(MessageView.From)
            .ToChatMessages(cardReader: reader).AllTools().Where(tool => tool.Card is not null).ToList();
        var answered = cards.Single(tool => tool.Card is ChoicesSpec);
        var sibling = cards.Single(tool => tool.Card is RepliesSpec);

        answered.CardStatus!.State.Should().Be(CardState.Answered);
        sibling.CardStatus!.State.Should().Be(CardState.Waiting);
        sibling.CardStatus.Note.Should().Be("Waiting for you");
        new CardViewModel(sibling, _ => Task.FromResult<string?>(null)).CanAnswer.Should().BeTrue();
    }

    [Fact]
    public void An_unknown_completed_card_is_visible_with_no_answer_action()
    {
        var stored = Read<MessageResponse[]>("agent-cards.messages.json");
        var first = stored[0].Parts[1];
        var result = new MessagePartResponse("tool_result")
        {
            ToolCallId = first.ToolCallId,
            Result = """{"kind":"later","title":"Sample title","fallback":"Read this text"}""",
        };
        var call = ToolCards.FromParts(new PartView(first.Kind, ToolCallId: first.ToolCallId, ToolName: first.ToolName),
            new PartView(result.Kind, Result: result.Result));
        var card = call.ToCard(new PartView(result.Kind, Result: result.Result));
        card.Card!.Fallback.Should().Be("Read this text");
        var history = new[]
        {
            MessageView.From(stored[0] with { Parts = [first] }),
            MessageView.From(stored[1] with { Parts = [result] }),
        };
        var drawn = history.ToChatMessages(cardReader: new(person, false, false)).AllTools().Single();

        drawn.CardStatus!.State.Should().Be(CardState.NotShown);
        drawn.CardStatus.Note.Should().Be(CardStates.NotShown);
        new CardViewModel(drawn, _ => throw new InvalidOperationException()).CanAnswer.Should().BeFalse();
    }

    [Fact]
    public void An_answer_by_another_person_and_a_later_message_have_different_states()
    {
        var messages = Read<MessageResponse[]>("agent-cards.messages.json");
        var reader = new CardReader(Guid.NewGuid(), ReadOnly: false, IsShared: true, NameOf: _ => "Sample person");
        var answered = messages.Select(MessageView.From).ToChatMessages(cardReader: reader).AllTools()
            .Single(tool => tool.Card is ChoicesSpec);
        answered.CardStatus!.Note.Should().Be("Sample person chose Returns.");

        var visible = messages.Take(2).Select(MessageView.From).ToChatMessages(cardReader: reader).AllTools()
            .Single(tool => tool.Card is ChoicesSpec);
        visible.CardStatus!.State.Should().Be(CardState.ReadOnly);
        visible.CardStatus.Note.Should().Be("Only Sample person can answer this.");

        messages[^1] = messages[^1] with { Parts = [new MessagePartResponse("text") { Text = "A different message" }] };
        var closed = messages.Select(MessageView.From).ToChatMessages(cardReader: reader).AllTools().Single(tool => tool.Card is ChoicesSpec);
        closed.CardStatus!.Note.Should().Be("Closed. The conversation went on.");
    }

    [Fact]
    public void A_card_with_one_hundred_options_keeps_every_option()
    {
        var original = Read<MessageResponse[]>("agent-cards.messages.json").Take(2).Select(MessageView.From)
            .ToChatMessages(cardReader: new(person, false, false)).AllTools().Single(tool => tool.Card is ChoicesSpec);
        var options = Enumerable.Range(1, 100).Select(number => number.ToString(CultureInfo.InvariantCulture)).ToArray();
        var card = (ChoicesSpec)original.Card!;
        var picker = new CardViewModel(original with { Card = card with { Choices = options } }, _ => Task.FromResult<string?>(null));

        ((ChoicesSpec)picker.Card).Choices.Should().HaveCount(100);
        picker.Choose(99);
        picker.Selected.Should().Equal(99);
    }

    [Fact]
    public async Task Choosing_never_posts_and_pressing_send_twice_sends_once()
    {
        var calls = 0;
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker = Model(answer =>
        {
            calls++;
            answer.Choices.Should().Equal(1);
            return completion.Task;
        });
        picker.Choose(1);
        calls.Should().Be(0);

        var sent = picker.Send();
        await picker.Send();
        calls.Should().Be(1);
        picker.Note.Should().Be("Sending your answer.");
        completion.SetResult(null);
        await sent;
        picker.Note.Should().Be("You chose Returns.");
    }

    [Fact]
    public async Task A_failed_answer_keeps_the_typed_words()
    {
        var picker = Model(answer =>
        {
            answer.Text.Should().Be("Stock as well");
            return Task.FromResult<string?>("Try again later.");
        });
        picker.OpenSomethingElse();
        picker.OtherText = "Stock as well";
        await picker.Send();

        picker.State.Should().Be(CardState.Failed);
        picker.OtherText.Should().Be("Stock as well");
        picker.Note.Should().Be("DroverHand could not send your answer. Try again later.");
    }

    [Fact]
    public void A_card_longer_than_500_characters_draws_from_its_stored_result()
    {
        const string Tool = "conversation.show";
        var choices = Enumerable.Range(1, 8).Select(index => $"{index} {new string('x', 90)}").ToArray();
        var card = new ChoicesSpec(choices, Multiple: false) { Title = "Long card", Fallback = "Choose one." };
        var stored = JsonSerializer.Serialize<CardSpec>(card, json);
        var callId = Guid.Parse("0196f1a0-0000-7000-8000-000000000199");
        stored.Length.Should().BeGreaterThan(500);

        var part = new PartView("tool_call", ToolCallId: callId, ToolName: Tool, Arguments: "{}");
        var result = new PartView("tool_result", ToolCallId: callId, Result: stored);
        var drawn = ToolCards.FromParts(part, result).ToCard(result);

        drawn.Card.Should().BeOfType<ChoicesSpec>().Which.Choices.Should().Equal(choices);
    }

    [Fact]
    public async Task A_form_marks_missing_values_and_checks_number_bounds_and_dates()
    {
        var form = FormModel(
            [
                new("name", "Name", "text", true, null, null, null),
                new("people", "People", "number", true, 2, 8, null),
                new("date", "Date", "date", true, null, null, null),
            ],
            _ => throw new InvalidOperationException("The invalid form must not send."));

        form.SetValue("people", "9");
        form.FieldProblems["people"].Should().Be("People is between 2 and 8.");
        form.SetValue("date", "2026-02-31");
        form.FieldProblems["date"].Should().Be("Date is a date such as 2026-12-31.");
        await form.Send();
        form.FieldProblems["name"].Should().Be("Name is needed.");
        form.SetValue("people", "8");
        form.FieldProblems.Should().NotContainKey("people");
    }

    [Fact]
    public async Task A_form_sends_twenty_fields_and_a_typed_alternative()
    {
        CardAnswer? sent = null;
        IReadOnlyList<CardField> fields =
        [
            .. Enumerable.Range(1, 19).Select(index => new CardField($"field{index}", $"Field {index}", "text", true, null, null, null)),
            new("room", "Room", "choice", true, null, null, ["Small room", "Large room"]),
        ];
        var form = FormModel(fields, answer =>
        {
            sent = answer;
            return Task.FromResult<string?>(null);
        });

        foreach (var field in fields.Take(19))
        {
            form.SetValue(field.Name, field.Label);
        }

        form.SetValue("room", "Outside", somethingElse: true);
        await form.Send();
        sent!.Values.Should().HaveCount(20);
        sent.Values!["room"].Should().Be("Outside");
        sent.OtherFields.Should().Equal("room");
        form.Answer.Should().Be(sent);
        form.AnsweredWords.Should().Be("You sent this form.");
    }

    [Fact]
    public void Sorting_a_large_table_uses_numbers_and_can_restore_the_original_order()
    {
        var rows = Enumerable.Range(1, 1000).Reverse().Select(index => new[] { index.ToString(CultureInfo.InvariantCulture) }).ToArray();
        var table = new TableSpec(["Number"], rows) { Title = "Sample totals", Fallback = "Sample totals" };

        CardTables.Sorted(table, 0, CardSort.Ascending).Select(row => row[0]).Should().HaveCount(1000).And.StartWith("1", "2");
        CardTables.Sorted(table, 0, CardSort.Descending).Select(row => row[0]).Should().StartWith("1000", "999");
        CardTables.Sorted(table, 0, CardSort.Original).Should().BeSameAs(rows);
    }

    [Fact]
    public async Task A_refused_answer_shows_the_answer_that_the_server_already_has()
    {
        var messages = Read<MessageResponse[]>("agent-cards.messages.json");
        var reader = new CardReader(person, ReadOnly: false, IsShared: false);
        var stored = messages.Select(MessageView.From).ToChatMessages(cardReader: reader).AllTools()
            .Single(tool => tool.Card is ChoicesSpec);
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = Model(_ => result.Task);
        model.Choose(0);
        var sending = model.Send();
        model.Show(stored);
        result.SetResult("This card has already been answered, or the conversation has moved on.");
        await sending;

        model.State.Should().Be(CardState.AnsweredElsewhere);
        model.Note.Should().Be("Answered on another device.");
        model.AnsweredWords.Should().Be("You chose Returns.");
    }

    [Fact]
    public void A_card_in_read_only_work_uses_the_conversations_notice()
    {
        var messages = Read<MessageResponse[]>("agent-cards.messages.json").Take(2).Select(MessageView.From);
        var card = messages.ToChatMessages().AllTools().Single(tool => tool.Card is ChoicesSpec);

        card.CardStatus!.State.Should().Be(CardState.ReadOnly);
        card.CardStatus.Note.Should().BeNull();
    }

    #endregion

    #region Private Methods

    private static CardViewModel Model(Func<CardAnswer, Task<string?>> send)
    {
        var stored = Read<MessageResponse[]>("agent-cards.messages.json").Take(2).Select(MessageView.From);
        var picker = stored.ToChatMessages(cardReader: new(person, false, false)).AllTools().Single(tool => tool.Card is ChoicesSpec);
        return new CardViewModel(picker, send);
    }

    private static CardViewModel FormModel(IReadOnlyList<CardField> fields, Func<CardAnswer, Task<string?>> send)
    {
        var stored = Read<MessageResponse[]>("agent-cards.messages.json").Take(2).Select(MessageView.From);
        var original = stored.ToChatMessages(cardReader: new(person, false, false)).AllTools().Single(tool => tool.Card is FormSpec);
        var form = (FormSpec)original.Card!;
        return new CardViewModel(original with { Card = form with { Fields = fields } }, send);
    }

    private static T Read<T>(string fixture) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture)), json)!;

    #endregion
}
