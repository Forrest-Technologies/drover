namespace Drover.Presentation.Tests.ViewModels.Chat;

public sealed class InitiativeRailViewModelTests
{
    #region Plan Scrolling

    [Fact]
    public async Task Game_plan_view_scrolls_without_paging_buttons()
    {
        using var bench = new ChatBench();
        var bot = new BotSummary(
            Guid.Parse("0196f1a0-0000-7000-8000-000000000004"),
            "Marshal",
            "marshal",
            "Sample instructions",
            Guid.Empty,
            "sample-model",
            "active");
        List<PlanEntryBody> entries =
        [
            .. Enumerable.Range(1, 45).Select(index =>
                new PlanEntryBody(
                    Guid.CreateVersion7(),
                    "goals",
                    $"Sample goal {index}",
                    null,
                    "person",
                    null,
                    DateTimeOffset.UnixEpoch.AddMinutes(index))),
        ];
        bench.Server.Answer(
            "GET",
            $"{ChatBench.Space}/bots/{bot.Id}/initiative",
            new BotInitiativeResponse(
                true,
                true,
                "draft",
                ["conversations", "notes", "tool_reads"],
                new("21:00", "07:00", "UTC"),
                "08:00",
                new(),
                false,
                new(null, "USD", 0, 0, false),
                "ask",
                [],
                new(),
                "review",
                entries));
        var view = bench.Make<InitiativeRailViewModel>();
        view.Bot = bot;

        await view.ParametersSet();

        view.ShownPlan.Should().HaveCount(30, "only a scroll-sized window is drawn");
        view.HasEarlierPlanEntries.Should().BeTrue();
        view.RevealEarlierPlanEntries().Should().BeTrue();
        view.ShownPlan.Should().HaveCount(40);
        view.HasLaterPlanEntries.Should().BeFalse("the first window already reaches the newest entry");
    }

    #endregion
}
