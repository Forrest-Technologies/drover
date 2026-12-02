namespace Drover.Presentation.Tests.ViewModels.Chat;

/// <summary>
/// The rows of the composer's model picker: every connected provider grouped under its own name, searched across
/// name, id and provider, and loaded in pages as the person scrolls, without a cap on how many models are offered.
/// </summary>
public sealed class ConversationModelPickerRowsTests
{
    #region Private Fields

    private static readonly Guid alphaConnection = new("0196f1a0-0000-7000-8000-0000000000a1");

    private static readonly Guid betaConnection = new("0196f1a0-0000-7000-8000-0000000000b1");

    private static readonly Guid gammaConnection = new("0196f1a0-0000-7000-8000-0000000000c1");

    #endregion

    #region Public Methods

    [Fact]
    public void Model_picker_groups_every_connected_provider_and_loads_further_items_on_scroll_without_paging_buttons()
    {
        var picker = new ModelPickerRows();
        picker.SetOptions(Options(), "Bot connection", null);

        picker.Shown.Should().NotBeEmpty();
        picker.Shown.Should().OnlyContain(row => row.Group == "Alpha");
        picker.HasMore.Should().BeTrue();

        List<string> previous = [.. picker.Shown.Select(row => row.Key)];
        while (picker.LoadMore())
        {
            picker.Shown.Take(previous.Count).Select(row => row.Key).Should().Equal(previous,
                "loading more appends rows instead of replacing or moving the ones already shown");
            previous = [.. picker.Shown.Select(row => row.Key)];
        }

        picker.HasMore.Should().BeFalse();
        picker.Shown.Select(row => row.Group).Distinct(StringComparer.Ordinal).Should().Equal("Alpha", "Beta", "Gamma");
        picker.Shown.Select(row => row.Option.Key).Should().OnlyHaveUniqueItems();
        foreach (var group in picker.Shown.GroupBy(row => row.Group))
        {
            picker.Shown.First(row => row.Group == group.Key).StartsGroup.Should().BeTrue(
                "each provider begins with its header");
            picker.Shown.Count(row => row.Group == group.Key && row.StartsGroup).Should().Be(1);
        }

        var native = Repository.NativeFiles(".cs").Single(file => file.Path == "Chat/ConversationModelPicker.cs").Text;
        native.Should().NotContain("More models");
        native.Should().NotContain("Previous models");
        native.Should().Contain("ViewChanged", "loading more follows the scroll, not a button");
    }

    [Fact]
    public void Model_picker_resets_the_page_when_the_search_narrows_and_clears_and_when_the_options_are_set_again()
    {
        var picker = new ModelPickerRows();
        picker.SetOptions(Options(), "Bot connection", null);

        picker.Query = "alpha-01";
        picker.Shown.Should().ContainSingle(row => row.Option.Value == "alpha-01");

        picker.Query = string.Empty;
        picker.Shown.Should().HaveCount(30);
        picker.Shown[0].Option.Value.Should().Be("alpha-01");
        picker.HasMore.Should().BeTrue();

        while (picker.LoadMore())
        {
            // Scroll to the end of the list.
        }

        picker.Shown.Should().HaveCount(63);
        picker.HasMore.Should().BeFalse();

        picker.SetOptions(Options(), "Bot connection", null);
        picker.Shown.Should().HaveCount(30);
        picker.HasMore.Should().BeTrue();
    }

    [Fact]
    public void Model_picker_rebuilds_once_when_the_options_are_set_again_and_not_when_a_page_is_appended()
    {
        var picker = new ModelPickerRows();
        picker.SetOptions(Options(), "Bot connection", null);
        var rebuilds = picker.RebuildCount;

        while (picker.LoadMore())
        {
            // Scroll to the end of the list.
        }

        picker.RebuildCount.Should().Be(rebuilds);

        picker.Query = "alpha";
        picker.RebuildCount.Should().Be(rebuilds + 1);

        // Opening again: the search box is cleared as part of setting the options, so only one rebuild happens.
        picker.SetOptions(Options(), "Bot connection", null);
        picker.RebuildCount.Should().Be(rebuilds + 2);
        picker.Query = string.Empty;
        picker.RebuildCount.Should().Be(rebuilds + 2);
    }

    [Fact]
    public void Model_picker_is_last_tracks_the_row_by_its_key_across_rebuilds()
    {
        var picker = new ModelPickerRows();
        picker.SetOptions(Options(), "Bot connection", null);
        var last = picker.Shown[^1];

        picker.IsLast(last).Should().BeTrue();

        picker.Query = "zzz-no-match";
        picker.Shown.Should().BeEmpty();
        picker.IsLast(last).Should().BeFalse();

        picker.Query = string.Empty;
        picker.SetOptions(Options(), "Bot connection", null);
        picker.IsLast(last).Should().BeTrue("the row's key survives the rebuild even though the instance does not");
    }

    [Fact]
    public void Model_picker_loads_the_next_page_from_keyboard_focus_without_gating_on_the_scroll_offset()
    {
        var native = Repository.NativeFiles(".cs").Single(file => file.Path == "Chat/ConversationModelPicker.cs").Text;
        var start = native.IndexOf("GotFocus", StringComparison.Ordinal);
        var end = native.IndexOf("};", start, StringComparison.Ordinal);
        var focus = native[start..end];

        focus.Should().Contain("LoadMore()");
        focus.Should().NotContain("VerticalOffset");
        focus.Should().NotContain("Extend(");
    }

    [Fact]
    public void Model_picker_shows_recent_models_first_and_keeps_them_apart_from_a_provider_of_the_same_name()
    {
        var trap = Guid.NewGuid();
        var offered = Options().Append(new ModelOption("trap-1", "Recent trap", trap, "Recent models")).ToArray();
        var recent = offered.First(option => option.Value == "beta-1");
        var picker = new ModelPickerRows();
        picker.SetOptions(offered, "Bot connection", () => [recent]);

        picker.Shown[0].Should().BeEquivalentTo(new ModelPickerRow(recent, "Recent models", "Beta", true, true));
        picker.Shown[0].GroupKey.Should().Be("recent");

        while (picker.LoadMore())
        {
            // Scroll to the end of the list.
        }

        var recentGroup = picker.Shown.Where(row => row.Recent).ToList();
        var providerGroup = picker.Shown.Where(row => !row.Recent && row.Group == "Recent models").ToList();
        providerGroup.Should().ContainSingle("a provider named like the recent group gets its own header");
        providerGroup[0].StartsGroup.Should().BeTrue();
        providerGroup[0].GroupKey.Should().NotBe(recentGroup[0].GroupKey);
        picker.Shown.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count().Should().Be(picker.Shown.Count);

        picker.Query = "beta";
        picker.Shown.Should().NotContain(row => row.Recent);
    }

    [Fact]
    public void Model_picker_search_filters_across_all_providers_past_first_thirty_models()
    {
        var picker = new ModelPickerRows();
        picker.SetOptions(Options(), "Bot connection", null);

        picker.Query = "beta";

        picker.Shown.Should().NotBeEmpty();
        picker.Shown.Should().OnlyContain(row => row.Group == "Beta",
            "the search reaches the provider past the first thirty models, not only what the first page shows");

        picker.Query = "alpha-59";

        picker.Shown.Should().ContainSingle(row => row.Option.Value == "alpha-59" && row.Group == "Alpha");

        picker.Query = "gamma one";

        picker.Shown.Should().ContainSingle(row => row.Option.Value == "gamma-1" && row.Group == "Gamma");
    }

    #endregion

    #region Private Methods

    private static List<ModelOption> Options()
    {
        List<ModelOption> options = [];
        for (var index = 1; index <= 60; index++)
        {
            options.Add(new ModelOption($"alpha-{index:D2}", $"Alpha {index:D2}", alphaConnection, "Alpha"));
        }

        options.Add(new ModelOption("beta-1", "Beta One", betaConnection, "Beta"));
        options.Add(new ModelOption("beta-2", "Beta Two", betaConnection, "Beta"));
        options.Add(new ModelOption("gamma-1", "Gamma One", gammaConnection, "Gamma"));
        return options;
    }

    #endregion
}
