namespace Drover.Engine.Tests.Bots;

/// <summary>The cut-out, the poses, the puppet and the sheet: the procedural pipeline that replaced a model call per frame.</summary>
public sealed class AnimatedLookImageTests
{
    #region Private Fields

    private static readonly SKColor wall = new(212, 222, 236);

    private static readonly string[] closedLoops =
    [
        BotLookStates.Thinking,
        BotLookStates.Writing,
        BotLookStates.Tool,
        BotLookStates.Waiting,
        BotLookStates.Failed,
        BotLookStates.Talking,
        BotLookStates.Yes,
        BotLookStates.No,
        BotLookStates.Excited,
        BotLookStates.Curious,
        BotLookStates.Sorry,
    ];

    #endregion

    #region Cut-out

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(9)]
    public void A_flat_background_with_noise_is_cut_away_and_the_head_stays(int noise)
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall, noise: noise));

        cut.KeptBackground.Should().BeFalse();
        HeadSurvives(cut);
        BackgroundGone(cut);
    }

    [Fact]
    public void A_gradient_background_with_noise_is_cut_away_and_the_head_stays()
    {
        using var cut = Cut(SyntheticHead.OnGradient(new SKColor(235, 240, 250), new SKColor(110, 130, 170), noise: 6));

        cut.KeptBackground.Should().BeFalse();
        HeadSurvives(cut);
        BackgroundGone(cut);
    }

    [Fact]
    public void A_vignette_background_is_cut_away_and_the_head_stays()
    {
        using var cut = Cut(SyntheticHead.OnVignette(new SKColor(240, 238, 230), new SKColor(120, 118, 112), noise: 4));

        cut.KeptBackground.Should().BeFalse();
        HeadSurvives(cut);
        BackgroundGone(cut);
    }

    [Fact]
    public void A_white_shirt_on_a_white_wall_keeps_its_shirt()
    {
        using var reference = Cut(SyntheticHead.OnTransparent());
        using var onWhite = Cut(SyntheticHead.OnFlat(new SKColor(250, 250, 250), new SKColor(220, 222, 229)));

        onWhite.KeptBackground.Should().BeFalse();
        Opaque(onWhite).Should().BeGreaterThan((int)(Opaque(reference) * 0.96), "the shirt is not matched as wall");
        Opaque(onWhite).Should().BeLessThan((int)(Opaque(reference) * 1.03));
        onWhite.Bitmap.Height.Should().BeInRange(reference.Bitmap.Height - 3, reference.Bitmap.Height + 3);
    }

    [Fact]
    public void A_picture_that_already_has_alpha_keeps_it()
    {
        var source = SyntheticHead.OnTransparent();
        using var original = SKBitmap.Decode(source);
        using var cut = Cut(source);

        cut.KeptBackground.Should().BeFalse();
        cut.Bitmap.GetPixel(0, 0).Alpha.Should().Be(0);
        cut.Bitmap.GetPixel(cut.Bitmap.Width / 2, cut.Bitmap.Height / 3).Alpha.Should().Be(255);
        Opaque(cut).Should().BeInRange(
            (int)(CountOpaque(original) * 0.9),
            CountOpaque(original),
            "only the soft cut edge of the shoulders is lost");
    }

    [Fact]
    public void An_uneven_border_keeps_the_picture_whole_and_says_so()
    {
        var source = SyntheticHead.FourCorners();
        using var cut = Cut(source);

        cut.KeptBackground.Should().BeTrue();
        cut.Bitmap.Width.Should().Be(64);
        cut.Bitmap.Height.Should().Be(64);
        cut.Bitmap.GetPixel(0, 0).Alpha.Should().Be(255);
        cut.Bitmap.GetPixel(63, 63).Alpha.Should().Be(255);
    }

    [Fact]
    public void A_cut_leaves_no_light_halo_on_a_dark_head()
    {
        using var cut = Cut(SyntheticHead.WithHeadColour(new SKColor(250, 250, 250), new SKColor(30, 30, 40)));

        cut.KeptBackground.Should().BeFalse();
        Brightest(cut).Should().BeLessThan(75, "edge pixels carry the head's colour, not the white wall's");
    }

    [Fact]
    public void A_cut_leaves_no_dark_fringe_on_a_light_head()
    {
        using var cut = Cut(SyntheticHead.WithHeadColour(new SKColor(20, 20, 30), new SKColor(235, 228, 215)));

        cut.KeptBackground.Should().BeFalse();
        Darkest(cut).Should().BeGreaterThan(170, "edge pixels carry the head's colour, not the dark wall's");
    }

    [Fact]
    public void The_cut_is_cropped_to_the_subject_and_its_matte_is_soft()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));

        cut.Bitmap.Width.Should().BeLessThan(SyntheticHead.Size);
        cut.Bitmap.Height.Should().BeLessThan(SyntheticHead.Size);
        var softPixels = Pixels(cut).Count(pixel => pixel.Alpha is > 8 and < 247);
        softPixels.Should().BeGreaterThan(40, "the edge is softened over about two pixels");
    }

    #endregion

    #region Poses

    [Fact]
    public void The_closed_loops_start_and_end_on_the_same_pose()
    {
        foreach (var state in closedLoops)
        {
            var poses = LookMotions.For(state).Sample(LookMotions.For(state).Frames);
            poses[0].IsCloseTo(poses[^1], 1e-9).Should().BeTrue($"{state} is a closed loop");
        }
    }

    [Fact]
    public void The_neutral_loops_start_on_the_neutral_pose()
    {
        foreach (var state in closedLoops.Where(state => state != BotLookStates.Failed))
        {
            LookMotions.For(state).Sample(8)[0].IsCloseTo(LookPose.Neutral).Should().BeTrue(state);
        }
    }

    [Fact]
    public void Rest_is_one_still_pose()
    {
        LookMotions.For(BotLookStates.Rest).Frames.Should().Be(1);
        LookMotions.For(BotLookStates.Rest).Sample(1).Should().ContainSingle().Which.IsCloseTo(LookPose.Neutral);
    }

    [Fact]
    public void Idle_settles_and_ends_on_its_hold_pose()
    {
        var poses = LookMotions.For(BotLookStates.Idle).Sample(8);

        poses[0].IsCloseTo(LookPose.Neutral).Should().BeTrue("Idle begins at the neutral pose");
        poses[^1].IsCloseTo(LookMotions.IdleHold).Should().BeTrue("Idle holds where it settles");
        poses[^1].Dy.Should().BeGreaterThan(0, "the head sinks a little");
        poses.Zip(poses.Skip(1), (before, after) => after.Dy - before.Dy)
            .Should().OnlyContain(step => step >= 0, "the settle never goes back up");
    }

    [Fact]
    public void Motion_is_eased_not_linear()
    {
        var poses = LookMotions.For(BotLookStates.Idle).Sample(8);
        var firstStep = poses[1].Dy - poses[0].Dy;
        var middleStep = poses[4].Dy - poses[3].Dy;

        firstStep.Should().BeLessThan(middleStep, "a cosine ease starts slowly");
    }

    [Fact]
    public void Every_state_has_the_frames_and_timing_the_note_sets_out()
    {
        (string State, int Frames, int Milliseconds)[] expected =
        [
            (BotLookStates.Rest, 1, 1000), (BotLookStates.Thinking, 10, 130), (BotLookStates.Writing, 8, 110),
            (BotLookStates.Tool, 8, 90), (BotLookStates.Waiting, 10, 200), (BotLookStates.Idle, 8, 160),
            (BotLookStates.Failed, 8, 140), (BotLookStates.Talking, 8, 90), (BotLookStates.Yes, 8, 80),
            (BotLookStates.No, 8, 80), (BotLookStates.Excited, 8, 70), (BotLookStates.Curious, 8, 110),
            (BotLookStates.Sorry, 8, 110),
        ];

        foreach (var (state, frames, milliseconds) in expected)
        {
            LookMotions.For(state).Frames.Should().Be(frames, state);
            LookMotions.For(state).Milliseconds.Should().Be(milliseconds, state);
        }

        BotLookStates.All.Should().BeEquivalentTo(expected.Select(entry => entry.State));
    }

    #endregion

    #region Frames

    [Fact]
    public void The_first_and_last_frame_of_a_closed_loop_are_the_same_picture()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));
        var head = SheetComposer.HeadFor(cut);
        var poses = LookMotions.For(BotLookStates.Thinking).Sample(10);

        using var first = LookPuppet.Render(cut, poses[0], 128, head);
        using var last = LookPuppet.Render(cut, poses[^1], 128, head);

        last.GetPixelSpan().SequenceEqual(first.GetPixelSpan()).Should().BeTrue("the loop's seam shows nothing");
    }

    [Fact]
    public void A_frame_is_the_same_every_time_it_is_drawn()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall, noise: 5));
        var head = SheetComposer.HeadFor(cut);
        var pose = LookMotions.For(BotLookStates.Waiting).Sample(10)[3];

        using var one = LookPuppet.Render(cut, pose, 192, head);
        using var two = LookPuppet.Render(cut, pose, 192, head);

        two.GetPixelSpan().SequenceEqual(one.GetPixelSpan()).Should().BeTrue();
    }

    [Fact]
    public void The_head_fills_about_84_percent_of_the_frame_and_stands_on_the_pivot()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));
        var frames = SheetComposer.RenderState(cut, BotLookStates.Rest, 1, 256);
        using var rest = SKBitmap.Decode(frames[0]);

        var (top, bottom) = Rows(rest);

        (bottom - top + 1).Should().BeInRange((int)(256 * 0.78), (int)(256 * 0.86));
        bottom.Should().BeLessThanOrEqualTo((int)(256 * 0.93));
        top.Should().BeGreaterThan(10);
    }

    [Fact]
    public void No_pose_of_any_state_touches_the_edge_of_its_frame()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));
        foreach (var state in BotLookStates.All)
        {
            foreach (var png in SheetComposer.RenderState(cut, state, LookMotions.For(state).Frames, 128))
            {
                using var frame = SKBitmap.Decode(png);
                EdgeRingIsClear(frame).Should().BeTrue($"a pose of {state} is cut off at the frame edge");
            }
        }
    }

    [Fact]
    public void A_wide_whole_picture_is_made_small_enough_to_stay_in_every_frame()
    {
        using var cut = Cut(SyntheticHead.FourCorners());
        foreach (var state in new[] { BotLookStates.Thinking, BotLookStates.Failed, BotLookStates.Excited })
        {
            foreach (var png in SheetComposer.RenderState(cut, state, LookMotions.For(state).Frames, 128))
            {
                using var frame = SKBitmap.Decode(png);
                EdgeRingIsClear(frame).Should().BeTrue(state);
            }
        }
    }

    [Fact]
    public void Failed_takes_a_fixed_fourteen_percent_red_cast_from_the_pictures_own_pixels()
    {
        LookMotions.For(BotLookStates.Failed).Sample(8).Should().OnlyContain(pose => Math.Abs(pose.Cast - 0.14) < 1e-9);
        LookMotions.For(BotLookStates.Rest).Sample(1).Should().OnlyContain(pose => pose.Cast == 0);

        using var cut = Cut(SyntheticHead.OnFlat(wall));
        var head = SheetComposer.HeadFor(cut);
        using var plain = LookPuppet.Render(cut, LookPose.Neutral, 128, head);
        using var cast = LookPuppet.Render(cut, LookPose.Neutral with { Cast = LookMotions.FailedCast }, 128, head);

        var before = plain.GetPixel(64, (int)(128 * 0.45));
        var after = cast.GetPixel(64, (int)(128 * 0.45));
        after.Red.Should().BeCloseTo((byte)Math.Round((before.Red * 0.86) + (0xC4 * 0.14)), 3);
        after.Green.Should().BeCloseTo((byte)Math.Round((before.Green * 0.86) + (0x52 * 0.14)), 3);
        after.Blue.Should().BeCloseTo((byte)Math.Round((before.Blue * 0.86) + (0x4A * 0.14)), 3);
        after.Alpha.Should().Be(before.Alpha, "the cast changes colour and never the shape");
    }

    [Fact]
    public void Sorry_is_slightly_paler_than_rest()
    {
        LookMotions.For(BotLookStates.Sorry).Sample(8).Max(pose => pose.Pale).Should().BeInRange(0.05, 0.15);

        using var cut = Cut(SyntheticHead.OnFlat(wall));
        var head = SheetComposer.HeadFor(cut);
        using var plain = LookPuppet.Render(cut, LookPose.Neutral, 128, head);
        using var pale = LookPuppet.Render(cut, LookPose.Neutral with { Pale = LookMotions.SorryPale }, 128, head);

        var before = plain.GetPixel(64, (int)(128 * 0.45));
        var after = pale.GetPixel(64, (int)(128 * 0.45));
        Brightness(after).Should().BeGreaterThan(Brightness(before));
        Brightness(after).Should().BeLessThan(Brightness(before) + 40);
    }

    #endregion

    #region Sheet

    [Fact]
    public void A_sheet_holds_every_state_and_every_frame_lies_inside_the_image()
    {
        using var cut = Cut(SyntheticHead.OnGradient(new SKColor(235, 240, 250), new SKColor(110, 130, 170)));

        var composed = SheetComposer.Compose(cut, BotLookStates.All, 256, 12, 10 * 1024 * 1024);

        composed.Should().NotBeNull();
        composed!.Sheet.States.Keys.Should().BeEquivalentTo(BotLookStates.All);
        using var image = SKBitmap.Decode(composed.Bytes);
        image.Width.Should().Be(composed.Width);
        image.Height.Should().Be(composed.Height);
        var columns = composed.Width / composed.Sheet.FrameWidth;
        var rows = composed.Height / composed.Sheet.FrameHeight;
        composed.Sheet.States.Values.SelectMany(frames => frames)
            .Should().OnlyContain(frame => frame.Frame >= 0 && frame.Frame < columns * rows);
        columns.Should().BeLessThanOrEqualTo(SheetComposer.Columns);
        SpriteSheetRules.Validate(composed.Sheet, composed.Width, composed.Height, 12, 256).Refusal.Should().BeNull();
    }

    [Fact]
    public void A_sheet_has_alpha_and_its_corner_pixels_are_transparent()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));

        var composed = SheetComposer.Compose(cut, BotLookStates.All, 256, 12, 10 * 1024 * 1024)!;

        using var image = SKBitmap.Decode(composed.Bytes);
        image.AlphaType.Should().NotBe(SKAlphaType.Opaque);
        var edge = composed.Sheet.FrameWidth;
        foreach (var frame in composed.Sheet.States.Values.SelectMany(frames => frames).DistinctBy(frame => frame.Frame))
        {
            var columns = composed.Width / edge;
            var left = (frame.Frame % columns) * edge;
            var top = (frame.Frame / columns) * edge;
            image.GetPixel(left, top).Alpha.Should().Be(0);
            image.GetPixel(left + edge - 1, top).Alpha.Should().Be(0);
            image.GetPixel(left, top + edge - 1).Alpha.Should().Be(0);
            image.GetPixel(left + edge - 1, top + edge - 1).Alpha.Should().Be(0);
        }
    }

    [Fact]
    public void The_largest_edge_that_fits_is_chosen_and_the_file_fits_its_limit()
    {
        using var cut = Cut(SyntheticHead.OnGradient(new SKColor(235, 240, 250), new SKColor(110, 130, 170), noise: 3));

        var roomy = SheetComposer.Compose(cut, BotLookStates.All, 256, 12, 10 * 1024 * 1024)!;
        roomy.Sheet.FrameWidth.Should().Be(256);
        roomy.Bytes.Length.Should().BeLessThanOrEqualTo(10 * 1024 * 1024);

        var capped = SheetComposer.Compose(cut, BotLookStates.All, 160, 12, 10 * 1024 * 1024)!;
        capped.Sheet.FrameWidth.Should().Be(160, "the deployment's frame edge allows no more");

        var tight = SheetComposer.Compose(cut, BotLookStates.All, 256, 12, roomy.Bytes.Length - 1);
        tight.Should().NotBeNull("a smaller edge fits where the largest does not");
        tight!.Sheet.FrameWidth.Should().BeLessThan(256);
        tight.Bytes.Length.Should().BeLessThanOrEqualTo(roomy.Bytes.Length - 1);

        SheetComposer.Compose(cut, BotLookStates.All, 256, 12, 1000).Should().BeNull("nothing fits a tiny limit");
    }

    [Fact]
    public void Each_state_has_no_more_frames_than_the_policy_allows()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));

        var composed = SheetComposer.Compose(cut, BotLookStates.All, 256, 5, 10 * 1024 * 1024)!;

        composed.Sheet.States.Values.Should().OnlyContain(frames => frames.Count <= 5);
        composed.Sheet.States[BotLookStates.Thinking].Should().HaveCount(5);
        composed.Sheet.States[BotLookStates.Rest].Should().HaveCount(1);
        SpriteSheetRules.Validate(composed.Sheet, composed.Width, composed.Height, 5, 256).Refusal.Should().BeNull();
    }

    [Fact]
    public void A_picture_drawn_more_than_once_is_written_once_and_described_each_time()
    {
        using var cut = Cut(SyntheticHead.OnFlat(wall));

        var composed = SheetComposer.Compose(cut, BotLookStates.All, 256, 12, 10 * 1024 * 1024)!;

        var described = composed.Sheet.States.Values.Sum(frames => frames.Count);
        var written = composed.Sheet.States.Values.SelectMany(frames => frames).Select(frame => frame.Frame).Distinct().Count();
        written.Should().BeLessThan(described);
        composed.Sheet.States[BotLookStates.Rest].Single().Frame.Should().Be(0);
        composed.Sheet.States[BotLookStates.Thinking][0].Frame.Should().Be(0, "its first frame is the resting picture");
        composed.Sheet.States[BotLookStates.Thinking][^1].Frame.Should().Be(0, "the loop ends on the same picture");
    }

    [Fact]
    public void The_same_picture_gives_the_same_sheet_every_time()
    {
        var source = SyntheticHead.OnGradient(new SKColor(235, 240, 250), new SKColor(110, 130, 170), noise: 5);
        using var one = Cut(source);
        using var two = Cut(source);

        var first = SheetComposer.Compose(one, BotLookStates.All, 256, 12, 10 * 1024 * 1024)!;
        var second = SheetComposer.Compose(two, BotLookStates.All, 256, 12, 10 * 1024 * 1024)!;

        second.Bytes.Should().Equal(first.Bytes);
        second.Sheet.States.Should().BeEquivalentTo(first.Sheet.States);
    }

    #endregion

    #region Visual Review

    [Fact]
    public void The_sheets_and_contact_strips_can_be_written_out_to_look_at()
    {
        var folder = Environment.GetEnvironmentVariable("DROVER_LOOK_SHEET_OUT");
        (string Name, byte[] Source)[] heads =
        [
            ("gradient", SyntheticHead.OnGradient(new SKColor(235, 240, 250), new SKColor(110, 130, 170), noise: 4)),
            ("plain", SyntheticHead.OnFlat(new SKColor(232, 226, 214))),
            ("dark-head", SyntheticHead.WithHeadColour(new SKColor(250, 250, 250), new SKColor(30, 30, 40))),
            ("light-head", SyntheticHead.WithHeadColour(new SKColor(20, 20, 30), new SKColor(235, 228, 215))),
        ];

        foreach (var (name, source) in heads)
        {
            using var cut = Cut(source);
            var composed = SheetComposer.Compose(cut, BotLookStates.All, 256, 12, 10 * 1024 * 1024)!;
            var strip = ContactStrip(cut, composed.Sheet.FrameWidth);
            composed.Bytes.Should().NotBeEmpty();
            strip.Should().NotBeEmpty();
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, $"sheet-{name}.png"), composed.Bytes);
                File.WriteAllBytes(Path.Combine(folder, $"strip-{name}.png"), strip);
                File.WriteAllBytes(Path.Combine(folder, $"cutout-{name}.png"), cut.Encode());
                var written = composed.Sheet.States.Values
                    .SelectMany(frames => frames)
                    .Select(frame => frame.Frame)
                    .Distinct()
                    .Count();
                File.WriteAllText(
                    Path.Combine(folder, $"sheet-{name}.txt"),
                    $"{composed.Width}x{composed.Height}, frame edge {composed.Sheet.FrameWidth}, {written} frames written, {composed.Bytes.Length} bytes\n");
            }
        }
    }

    #endregion

    #region Private Methods

    private static PictureCut Cut(byte[] source) => PictureCutout.Cut(source) ?? throw new InvalidOperationException();

    private static IEnumerable<SKColor> Pixels(PictureCut cut)
    {
        for (var y = 0; y < cut.Bitmap.Height; y++)
        {
            for (var x = 0; x < cut.Bitmap.Width; x++)
            {
                yield return cut.Bitmap.GetPixel(x, y);
            }
        }
    }

    private static int Opaque(PictureCut cut) => Pixels(cut).Count(pixel => pixel.Alpha >= 128);

    private static int CountOpaque(SKBitmap bitmap)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                count += bitmap.GetPixel(x, y).Alpha >= 128 ? 1 : 0;
            }
        }

        return count;
    }

    private static int Brightest(PictureCut cut) =>
        Pixels(cut).Where(pixel => pixel.Alpha >= 8).Max(pixel => Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue)));

    private static int Darkest(PictureCut cut) =>
        Pixels(cut).Where(pixel => pixel.Alpha >= 8).Min(pixel => Math.Min(pixel.Red, Math.Min(pixel.Green, pixel.Blue)));

    /// <summary>The head's own pixels stay opaque: the face is solid at the middle of the cut-out's upper half.</summary>
    private static void HeadSurvives(PictureCut cut)
    {
        var bitmap = cut.Bitmap;
        bitmap.GetPixel(bitmap.Width / 2, (int)(bitmap.Height * 0.3)).Alpha.Should().Be(255, "the face stays");
        bitmap.GetPixel(bitmap.Width / 2, (int)(bitmap.Height * 0.9)).Alpha.Should().Be(255, "the shirt stays");
        bitmap.GetPixel(bitmap.Width / 2, 1).Alpha.Should().BeGreaterThan(0, "the crop begins at the top of the hair");
    }

    /// <summary>Little of the wall survives: it has been cropped away and the corners are clear.</summary>
    private static void BackgroundGone(PictureCut cut)
    {
        var bitmap = cut.Bitmap;
        bitmap.GetPixel(0, 0).Alpha.Should().Be(0);
        bitmap.GetPixel(bitmap.Width - 1, 0).Alpha.Should().Be(0);
        var stray = Pixels(cut).Count(pixel => pixel.Alpha >= 128 && Math.Abs(pixel.Red - pixel.Blue) < 40
            && Math.Abs(pixel.Red - 212) < 30 && Math.Abs(pixel.Green - 222) < 30 && Math.Abs(pixel.Blue - 236) < 30);
        (stray / (double)(bitmap.Width * bitmap.Height)).Should().BeLessThan(0.01, "no wall is left inside the box");
        Opaque(cut).Should().BeLessThan((int)(bitmap.Width * bitmap.Height * 0.85));
    }

    private static (int Top, int Bottom) Rows(SKBitmap bitmap)
    {
        var top = bitmap.Height;
        var bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha >= 128)
                {
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                    break;
                }
            }
        }

        return (top, bottom);
    }

    private static bool EdgeRingIsClear(SKBitmap frame)
    {
        for (var index = 0; index < frame.Width; index++)
        {
            if (frame.GetPixel(index, 0).Alpha > 0 || frame.GetPixel(index, frame.Height - 1).Alpha > 0
                || frame.GetPixel(0, index).Alpha > 0 || frame.GetPixel(frame.Width - 1, index).Alpha > 0)
            {
                return false;
            }
        }

        return true;
    }

    private static int Brightness(SKColor colour) => colour.Red + colour.Green + colour.Blue;

    /// <summary>Every state's frames in a row, one row to a state, on a mid grey so the alpha shows.</summary>
    internal static byte[] ContactStrip(PictureCut cut, int edge)
    {
        var head = SheetComposer.HeadFor(cut);
        var cell = edge / 2;
        var widest = BotLookStates.All.Max(state => LookMotions.For(state).Frames);
        using var strip = new SKBitmap(widest * cell, BotLookStates.All.Count * cell, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(strip))
        {
            canvas.Clear(new SKColor(128, 128, 134));
            for (var row = 0; row < BotLookStates.All.Count; row++)
            {
                var poses = LookMotions.For(BotLookStates.All[row]).Sample(LookMotions.For(BotLookStates.All[row]).Frames);
                for (var column = 0; column < poses.Count; column++)
                {
                    using var frame = LookPuppet.Render(cut, poses[column], cell, head);
                    canvas.DrawBitmap(frame, new SKRect(column * cell, row * cell, (column + 1) * cell, (row + 1) * cell),
                        new SKSamplingOptions(SKFilterMode.Linear));
                }
            }

            canvas.Flush();
        }

        return SyntheticHead.Png(strip);
    }

    #endregion
}
