namespace DroverHand.Engine.Tests.Tools;

public sealed class ConversationCardsTests
{
    #region Private Fields

    private static readonly CardCeilings defaults = PolicyService.Cards(new DeploymentPolicy());

    #endregion

    #region Public Methods

    [Theory]
    [InlineData("""{"kind":"replies","replies":["Yes","No"]}""", "1. Yes")]
    [InlineData("""{"kind":"choices","choices":["Morning","Evening","Tomorrow"]}""", "4. Something else")]
    [InlineData("""{"kind":"form","fields":[{"name":"day","label":"Date","type":"date"}]}""", "Date")]
    [InlineData("""{"kind":"checklist","items":[{"label":"First","state":"done"}]}""", "First (Done)")]
    [InlineData("""{"kind":"table","columns":["Name"],"rows":[["One"]]}""", "One")]
    [InlineData("""{"kind":"board","figures":[{"label":"Open","value":"1"}],"states":[],"rows":[]}""", "Open")]
    public async Task The_card_has_the_words_from_its_own_fields(string input, string words)
    {
        var result = await Show(input, defaults);
        result.GetProperty("fallback").GetString().Should().Contain(words).And.NotContain("Injected fallback");
        result.GetProperty("title").GetString().Should().Be("Sample card");
    }

    [Theory]
    [InlineData("""{"kind":"unknown"}""", "A card is one of")]
    [InlineData("""{"kind":"replies","replies":["Yes"]}""", "Quick replies need 2 to 4")]
    [InlineData("""{"kind":"choices","choices":["Morning"]}""", "A choices card needs 2 to 8")]
    [InlineData("""{"kind":"choices","choices":["Morning","MORNING"]}""", "Each choice must be different.")]
    [InlineData("""{"kind":"choices","choices":["Morning","Something Else"]}""", "DroverHand adds it")]
    [InlineData("""{"kind":"form","fields":[{"name":"x","label":"Password","type":"text"}]}""", "cannot ask for a credential")]
    [InlineData("""{"kind":"form","fields":[{"name":"x","label":"Date","type":"choice","options":["One"]}]}""", "A choice field needs")]
    [InlineData("""{"kind":"form","fields":[{"name":"x","label":"Day","type":"date"},{"name":"x","label":"Day","type":"date"}]}""", "each with its own name")]
    [InlineData("""{"kind":"form","fields":[{"name":"bad-name","label":"Day","type":"date"}]}""", "each with its own name")]
    [InlineData("""{"kind":"checklist","items":[]}""", "A checklist needs")]
    [InlineData("""{"kind":"checklist","items":[{"label":"First","state":"ok"}]}""", "A state is one of")]
    [InlineData("""{"kind":"table","columns":[],"rows":[["One"]]}""", "A table needs")]
    [InlineData("""{"kind":"table","columns":["Name"],"rows":[["One","Two"]]}""", "at most one cell per column")]
    [InlineData("""{"kind":"board","figures":[],"states":[],"rows":[]}""", "A board needs")]
    [InlineData("""{"kind":"board","figures":[{"label":"Open","value":"1","state":"done"}],"states":[],"rows":[]}""", "A state is one of")]
    [InlineData("""{"kind":"board","figures":[{"label":"Open","value":"1"}],"states":[],"rows":[{"label":"Document","link":"http://example.test"}]}""", "only to an https address")]
    [InlineData("""{"kind":"board","figures":[{"label":"Open","value":"1"}],"states":[],"rows":[{"label":"Document","link":"https://trusted.example@other.test"}]}""", "only to an https address")]
    [InlineData("""{"kind":"choices","choices":["Morn\ting","Evening"]}""", "no control characters")]
    public async Task Invalid_cards_are_refused_with_a_reason(string input, string reason)
    {
        var show = () => Show(input, defaults);
        await show.Should().ThrowAsync<BuiltinToolException>().WithMessage($"*{reason}*");
    }

    [Fact]
    public async Task The_limits_apply_to_the_stored_bytes_and_card_position()
    {
        const string Input = """{"kind":"replies","replies":["Yes","No"]}""";
        var tooLarge = () => Show(Input, defaults with { MaxCardBytes = 50 });
        await tooLarge.Should().ThrowAsync<BuiltinToolException>().WithMessage("A card is at most 50 bytes.");

        var tooMany = () => Show(Input, defaults, earlier: 3);
        await tooMany.Should().ThrowAsync<BuiltinToolException>().WithMessage("A reply can show at most 3 cards.");

        var result = await Show(Input, defaults with { MaxCardsPerReply = int.MaxValue }, earlier: 3);
        result.GetProperty("kind").GetString().Should().Be("replies");
    }

    [Fact]
    public async Task A_raised_count_is_used_for_both_the_schema_and_the_call()
    {
        const string Input = """{"kind":"choices","choices":["1","2","3","4","5","6","7","8","9"]}""";
        var tooMany = () => Show(Input, defaults);
        await tooMany.Should().ThrowAsync<BuiltinToolException>().WithMessage("A choices card needs 2 to 8 choices.");

        var limits = defaults with { MaxCardChoices = 9, MaxCardReplies = int.MaxValue };
        var result = await Show(Input, limits);
        result.GetProperty("choices").GetArrayLength().Should().Be(9);
        var properties = ConversationCards.Show(limits).InputSchema.GetProperty("properties");
        properties.GetProperty("choices").GetProperty("maxItems").GetInt32().Should().Be(9);
        properties.GetProperty("replies").TryGetProperty("maxItems", out _).Should().BeFalse();
    }

    #endregion

    #region Private Methods

    private static async Task<JsonElement> Show(string input, CardCeilings limits, int earlier = 0)
    {
        var arguments = JsonObject.Create(JsonElement.Parse(input))!;
        arguments["title"] = "Sample card";
        arguments["fallback"] = "Injected fallback";
        var call = new BuiltinToolCall(
            JsonSerializer.SerializeToElement(arguments), Guid.Empty, Guid.Empty, Guid.Empty, null!,
            _ => Task.CompletedTask, () => Task.CompletedTask, _ => { })
        {
            EarlierCallsOfSameTool = earlier,
        };

        return await ConversationCards.Show(limits).Run(call, TestContext.Current.CancellationToken);
    }

    #endregion
}
