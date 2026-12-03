namespace Drover.Engine.Tests.Bots;

/// <summary>
/// The fixture the browser check shows the finished animated look with: a synthetic portrait, run through the real
/// cut-out, puppet and sheet composer under the default self-hosted rules. The portrait is test-only and is never shipped.
/// </summary>
public sealed class AnimatedLookFixtureTests
{
    #region Private Fields

    private static readonly JsonSerializerOptions api = new(JsonSerializerDefaults.Web);

    #endregion

    #region Constants

    private const string OutputVariable = "DROVER_LOOK_FIXTURE_OUT";

    #endregion

    #region Portrait

    [Fact]
    public void The_portrait_is_drawn_the_same_every_time()
    {
        var first = PortraitHead.Jpeg();
        var second = PortraitHead.Jpeg();

        second.Should().Equal(first);
        first.Take(2).Should().Equal(0xFF, 0xD8);
        first.Length.Should().BeGreaterThan(40 * 1024, "a drawn face with grain and strands is not a flat picture");
    }

    [Fact]
    public void The_portrait_is_cut_out_with_the_head_kept()
    {
        using var cut = PictureCutout.Cut(PortraitHead.Jpeg()) ?? throw new InvalidOperationException();

        cut.KeptBackground.Should().BeFalse();
        var bitmap = cut.Bitmap;
        bitmap.GetPixel(0, 0).Alpha.Should().Be(0, "the backdrop is gone");
        bitmap.GetPixel(bitmap.Width / 2, (int)(bitmap.Height * 0.3)).Alpha.Should().Be(255, "the face stays");
        bitmap.GetPixel(bitmap.Width / 2, (int)(bitmap.Height * 0.85)).Alpha.Should().Be(255, "the shirt stays");
    }

    #endregion

    #region Writing the Fixture

    /// <summary>
    /// A no-op unless DROVER_LOOK_FIXTURE_OUT names a folder. When it does, the portrait goes through the pipeline and the
    /// folder receives headshot.jpg, cutout.png, sheet.png, sheet.json (the body the API returns) and strip.png. The
    /// browser check reads that folder through DROVER_LOOK_FIXTURE_DIR.
    /// </summary>
    [Fact]
    public void The_fixture_for_the_browser_check_is_written_only_when_a_folder_is_named()
    {
        var folder = Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        var headshot = PortraitHead.Jpeg();
        using var found = PictureCutout.Cut(headshot) ?? throw new InvalidOperationException();
        found.KeptBackground.Should().BeFalse();
        var cutout = found.Encode();
        using var cut = PictureCut.FromPng(cutout, found.KeptBackground) ?? throw new InvalidOperationException();
        var composed = SheetComposer.Compose(
            cut,
            BotLookStates.All,
            DeploymentPolicy.SelfHostedMaxLookFrameEdgePixels,
            DeploymentPolicy.SelfHostedMaxLookFramesPerState,
            DeploymentPolicy.SelfHostedMaxFileBytes) ?? throw new InvalidOperationException();

        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "headshot.jpg"), headshot);
        File.WriteAllBytes(Path.Combine(folder, "cutout.png"), cutout);
        File.WriteAllBytes(Path.Combine(folder, "sheet.png"), composed.Bytes);
        File.WriteAllText(Path.Combine(folder, "sheet.json"), JsonSerializer.Serialize(composed.Sheet.ToBody(), api));
        File.WriteAllBytes(
            Path.Combine(folder, "strip.png"),
            AnimatedLookImageTests.ContactStrip(cut, composed.Sheet.FrameWidth));
        composed.Sheet.FrameWidth.Should().BeGreaterThan(0);
    }

    #endregion
}
