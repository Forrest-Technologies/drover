namespace DroverHand.Native.Controls;

/// <summary>
/// The line of live work: a thin band of light in the theme's own color that travels around the outline of its
/// frame, in the frame's corner language, while a tool runs or a bot works. It lies over the frame, set out with
/// <see cref="Over"/> so its light has room, and moves only while <see cref="IsRunning"/> is set. With reduced motion
/// it does not travel: it lies still around the whole outline.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The cached shapes are released when the line leaves the screen or changes size, theme or role, not by its owner.")]
public sealed class TravelLine : SKCanvasElement
{
    #region Private Fields

    // A fading theme's line lies still around the whole outline at this share of its strength, with no bloom.
    private const double FadedShare = 0.6;

    // The line goes this many of its own lengths in one travel duration, as it did along the top edge.
    private const double LengthsPerTurn = 5;

    private static readonly TimeSpan frame = TimeSpan.FromMilliseconds(33);

    // One clock turns every running line, so they move together and the screen is asked for one frame, not one per line.
    private static readonly DispatcherTimer clock = new() { Interval = frame };

    private static readonly List<TravelLine> running = [];

    private static readonly System.Diagnostics.Stopwatch shared = System.Diagnostics.Stopwatch.StartNew();

    private readonly System.Diagnostics.Stopwatch elapsed = new();

    // The outline, its measure and the paint depend on the size, the theme and the role, not on the moment, so they
    // are made once and drawn from on every frame.
    private SKPath? outline;

    private SKPathMeasure? measure;

    private SKPaint? light;

    private SKPaint? still;

    #endregion

    #region Constructors

    public TravelLine()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Loaded += (_, _) => Update();
        Unloaded += (_, _) =>
        {
            Stop();
            Release();
        };
        ActualThemeChanged += (_, _) => Rebuild();
        SizeChanged += (_, _) => Rebuild();
    }

    static TravelLine() => clock.Tick += (_, _) => TickAll();

    #endregion

    #region Properties

    public static readonly DependencyProperty IsRunningProperty =
        Dp.Register<TravelLine, bool>(nameof(IsRunning), false, line => line.Update());

    public static readonly DependencyProperty RoleProperty =
        Dp.Register<TravelLine, FacetRole>(nameof(Role), FacetRole.Frame, line => line.Rebuild());

    public static readonly DependencyProperty CutProperty =
        Dp.Register<TravelLine, double>(nameof(Cut), double.NaN, line => line.Rebuild());

    /// <summary>True while the work runs. The line is not drawn at all otherwise.</summary>
    public bool IsRunning
    {
        get => (bool)GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    /// <summary>The role of the frame the line goes around, which decides the size of its corners.</summary>
    public FacetRole Role
    {
        get => (FacetRole)GetValue(RoleProperty);
        set => SetValue(RoleProperty, value);
    }

    /// <summary>The cut of the frame the line goes around, when the frame sets its own. Not a number otherwise.</summary>
    public double Cut
    {
        get => (double)GetValue(CutProperty);
        set => SetValue(CutProperty, value);
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// The margin that lays the line on the edge of a frame with this padding, with room outside it for the light.
    /// </summary>
    public static Thickness Over(Thickness padding)
    {
        var bloom = Bloom;
        return new(-padding.Left - bloom, -padding.Top - bloom, -padding.Right - bloom, -padding.Bottom - bloom);
    }

    #endregion

    #region Private Methods

    private static double Bloom => Tokens.Number("DvBloomIon");

    protected override void RenderOverride(SKCanvas canvas, Size area)
    {
        if (!IsRunning)
        {
            return;
        }

        EnsureShapes(area);
        if (outline is null || measure is null || light is null || still is null)
        {
            return;
        }

        if (Motion.Fades)
        {
            // One fade up to a line that lies still around the whole outline, and no light around it.
            var fade = Math.Min(1, elapsed.Elapsed.TotalMilliseconds / Motion.FadeTime.TotalMilliseconds);
            still.Color = still.Color.WithAlpha((byte)(255 * FadedShare * fade));
            canvas.DrawPath(outline, still);
            return;
        }

        if (!Motion.Loops)
        {
            canvas.DrawPath(outline, light);
            return;
        }

        using var piece = Piece(measure, area);
        canvas.DrawPath(piece, light);
    }

    // Makes what a frame draws from, when there is none for this size, theme and role.
    private void EnsureShapes(Size area)
    {
        if (outline is not null)
        {
            return;
        }

        outline = Outline(area);
        if (outline is null)
        {
            return;
        }

        var color = Tokens.Color(this, "DvEmber").ToSkia();
        measure = new SKPathMeasure(outline, true);
        light = Paint(color, glow: true);
        still = Paint(color, glow: false);
    }

    // What was made for another size, theme or role is let go, and made again by the next frame.
    private void Rebuild()
    {
        Release();
        Invalidate();
    }

    private void Release()
    {
        outline?.Dispose();
        measure?.Dispose();
        light?.Dispose();
        still?.Dispose();
        (outline, measure, light, still) = (null, null, null, null);
    }

    // The frame's outline, inside the room left for the light, or nothing while the frame has no size.
    private SKPath? Outline(Size area)
    {
        var bloom = Bloom;
        var (width, height) = (area.Width - (2 * bloom), area.Height - (2 * bloom));
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var cut = double.IsNaN(Cut) ? FrameOutline.CutOf(Role) : Cut;
        var corners = FrameOutline.Of(
            ThemeTokens.Current.Shape.Corners, width, height, Tokens.Number("DvTravelLine") / 2, cut, FrameOutline.RadiusOf(Role));
        using var builder = new SKPathBuilder();
        builder.AddPoly([.. corners.Select(corner => new SKPoint((float)(corner.X + bloom), (float)(corner.Y + bloom)))], true);
        return builder.Detach();
    }

    // The stretch of the outline the line covers now. It keeps the length it had on the top edge, a share of the
    // frame's width, and its speed, so it goes around a larger frame in a longer time.
    private SKPath Piece(SKPathMeasure measure, Size area)
    {
        var around = measure.Length;
        var length = (float)Math.Min(around, (area.Width - (2 * Bloom)) * Tokens.Number("DvTravelWidth"));
        var turns = shared.Elapsed.TotalMilliseconds / Tokens.Number("DvDurTravel");
        var start = (float)(turns * LengthsPerTurn * length % around);
        using var piece = new SKPathBuilder();
        measure.GetSegment(start, start + length, piece, true);
        if (start + length > around)
        {
            measure.GetSegment(0, start + length - around, piece, true);
        }

        return piece.Detach();
    }

    private static SKPaint Paint(SKColor color, bool glow)
    {
        var bloom = (float)Bloom / 2;
        return new()
        {
            Color = color,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)Tokens.Number("DvTravelLine"),
            StrokeJoin = SKStrokeJoin.Miter,
            IsAntialias = true,
            ImageFilter = glow ? SKImageFilter.CreateDropShadow(0, 0, bloom, bloom, color) : null,
        };
    }

    private static void TickAll()
    {
        foreach (var line in running.ToArray())
        {
            line.Tick();
        }
    }

    // A fading theme's line has one fade to show, and it leaves the clock with it. A looping line goes on while it runs.
    private void Tick()
    {
        Invalidate();
        if (Motion.Fades && elapsed.Elapsed >= Motion.FadeTime)
        {
            Stop();
        }
    }

    private void Stop()
    {
        running.Remove(this);
        if (running.Count is 0)
        {
            clock.Stop();
        }
    }

    private void Update()
    {
        if (IsRunning && !Motion.IsReduced)
        {
            elapsed.Restart();
            if (!running.Contains(this))
            {
                running.Add(this);
            }

            clock.Start();
        }
        else
        {
            Stop();
        }

        Invalidate();
    }

    #endregion
}
