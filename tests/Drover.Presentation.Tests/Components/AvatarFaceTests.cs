namespace Drover.Presentation.Tests.Components;

/// <summary>
/// What an avatar draws while its sheet and its picture are read. A bot with an animated look never shows its
/// picture, which is the head with its backdrop, in place of the cut-out it is waiting for.
/// </summary>
public sealed class AvatarFaceTests
{
    #region Private Fields

    private const string Sheet = "https://files.test/sheet";

    private const string Picture = "https://files.test/picture";

    #endregion

    #region Public Methods

    [Fact]
    public void A_sheet_that_is_read_is_drawn()
    {
        Sources(sheetReady: true, pictureReady: true).Face.Should().Be(AvatarFace.Sheet);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_sheet_still_being_read_is_held_and_the_picture_never_stands_in_for_it(bool pictureReady)
    {
        var sources = Sources(sheetReady: false, pictureReady: pictureReady);

        sources.Face.Should().Be(AvatarFace.Holding);
        sources.WantsPicture.Should().BeFalse("the picture is not even asked for while the sheet decides");
    }

    [Fact]
    public void A_sheet_that_could_not_be_read_gives_way_to_the_picture()
    {
        var sources = Sources(sheetReady: false, pictureReady: true) with { FailedSheetAddress = Sheet };

        sources.WantsSheet.Should().BeFalse();
        sources.Face.Should().Be(AvatarFace.Picture);
    }

    [Fact]
    public void A_sheet_that_could_not_be_read_and_a_picture_still_being_read_show_the_character()
    {
        var sources = Sources(sheetReady: false, pictureReady: false) with { FailedSheetAddress = Sheet };

        sources.Face.Should().Be(AvatarFace.Character);
    }

    [Fact]
    public void A_bot_without_a_sheet_shows_its_picture_once_read_and_its_character_until_then()
    {
        var none = new AvatarSources(false, null, null, false, Picture, null, PictureReady: false);

        none.Face.Should().Be(AvatarFace.Character);
        (none with { PictureReady = true }).Face.Should().Be(AvatarFace.Picture);
        (none with { FailedPictureAddress = Picture, PictureReady = true }).Face.Should().Be(AvatarFace.Character);
    }

    [Fact]
    public void A_sheet_address_without_the_sheet_described_is_not_a_sheet()
    {
        var sources = Sources(sheetReady: true, pictureReady: true) with { HasSheet = false };

        sources.WantsSheet.Should().BeFalse();
        sources.Face.Should().Be(AvatarFace.Picture);
    }

    [Fact]
    public void A_bot_with_nothing_shows_its_character()
    {
        new AvatarSources(false, null, null, false, null, null, false).Face.Should().Be(AvatarFace.Character);
    }

    #endregion

    #region Private Methods

    private static AvatarSources Sources(bool sheetReady, bool pictureReady) =>
        new(true, Sheet, null, sheetReady, Picture, null, pictureReady);

    #endregion
}
