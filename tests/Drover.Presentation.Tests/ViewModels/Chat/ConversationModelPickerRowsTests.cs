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
