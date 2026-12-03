namespace Drover.Engine.Tests.Bots;

/// <summary>The in-memory previews of animated looks: whose they are, how long they last, and how many are held.</summary>
public sealed class AnimatedLookPreviewsTests
{
    #region Private Fields

    private readonly FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));

    #endregion

    #region Public Methods

    [Fact]
    public void Adding_a_state_to_a_preview_that_was_replaced_meanwhile_says_so_and_throws_nothing()
    {
        var previews = new AnimatedLookPreviews(time);
        var spaceId = Guid.CreateVersion7();
        var botId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();
        var first = Start(previews, spaceId, botId, userId);
        var second = Start(previews, spaceId, botId, userId);

        previews.SetState(first.Id, new(BotLookStates.Rest, [[1]], 1000)).Should().BeNull("the person started again, which replaced it");
        previews.SetState(second.Id, new(BotLookStates.Rest, [[1]], 1000)).Should().NotBeNull();
        previews.Find(spaceId, botId, userId, first.Id).Should().BeNull();
    }

    [Fact]
    public void A_preview_is_only_found_by_the_person_and_bot_it_was_made_for_and_expires()
    {
        var previews = new AnimatedLookPreviews(time);
        var spaceId = Guid.CreateVersion7();
        var botId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();
        var preview = Start(previews, spaceId, botId, userId);

        previews.Find(spaceId, botId, userId, preview.Id).Should().NotBeNull();
        previews.Find(spaceId, botId, Guid.CreateVersion7(), preview.Id).Should().BeNull("another person");
        previews.Find(spaceId, Guid.CreateVersion7(), userId, preview.Id).Should().BeNull("another bot");
        previews.Find(Guid.CreateVersion7(), botId, userId, preview.Id).Should().BeNull("another space");

        time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        previews.Find(spaceId, botId, userId, preview.Id).Should().BeNull();
    }

    [Fact]
    public void The_number_of_previews_held_is_bounded_and_the_newest_is_kept()
    {
        var previews = new AnimatedLookPreviews(time);
        var spaceId = Guid.CreateVersion7();
        List<AnimatedLookPreview> made = [];
        for (var index = 0; index < AnimatedLookPreviews.MostPreviews + 5; index++)
        {
            made.Add(Start(previews, spaceId, Guid.CreateVersion7(), Guid.CreateVersion7()));
            time.Advance(TimeSpan.FromSeconds(1));
        }

        made.Count(preview => previews.Find(preview.SpaceId, preview.BotId, preview.UserId, preview.Id) is not null)
            .Should().Be(AnimatedLookPreviews.MostPreviews);
        var newest = made[^1];
        previews.Find(newest.SpaceId, newest.BotId, newest.UserId, newest.Id).Should().NotBeNull();
        var oldest = made[0];
        previews.Find(oldest.SpaceId, oldest.BotId, oldest.UserId, oldest.Id).Should().BeNull();
    }

    #endregion

    #region Private Methods

    private static AnimatedLookPreview Start(AnimatedLookPreviews previews, Guid spaceId, Guid botId, Guid userId) =>
        previews.Start(spaceId, botId, userId, [1, 2, 3], null, 64, [4, 5, 6], keptBackground: false);

    #endregion
}
