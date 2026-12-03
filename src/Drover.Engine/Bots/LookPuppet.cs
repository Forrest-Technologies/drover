namespace Drover.Engine.Bots;

/// <summary>
/// Moves one cut-out head through the poses of <see cref="LookMotions"/> and draws each as a frame. The head fills
/// about 84 percent of the frame's height, its neck pivot is at the middle of the frame and 92 percent of the way down,
/// and the rest is room to move. A pose is drawn from the source at twice the frame's size and reduced, so edges stay
/// clean. The same cut-out and pose always give the same pixels.
/// </summary>
internal static class LookPuppet
{
    #region Private Fields

    private static readonly SKSamplingOptions enlarge = new(SKCubicResampler.Mitchell);

    private static readonly SKSamplingOptions reduce = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    #endregion

    #region Constants

    public const double PivotAcross = 0.5;

    public const double PivotDown = 0.92;

    public const double HeadHeight = 0.84;

    private const int Supersample = 2;

    private const double EdgeRoom = 0.01;

    private const double SmallestHead = 0.3;

    private const int OutlineGrid = 24;

    private const float OutlineAlpha = 0.05f;

    #endregion

    #region Public Methods

    /// <summary>
    /// The share of the frame's height the head fills: 84 percent, or less when a wide picture would leave the
    /// frame in some pose of some state.
    /// </summary>
    public static double FitHead(PictureCut cut, IEnumerable<LookPose> poses)
    {
        var height = cut.Bitmap.Height;
        var outline = OutlinePoints(cut.Bitmap);
        var head = HeadHeight;
        foreach (var pose in poses)
        {
            var radians = pose.Degrees * Math.PI / 180;
            var (cos, sin) = (Math.Cos(radians), Math.Sin(radians));
            foreach (var (px, py) in outline)
            {
                var x = px / height * pose.WidthFactor;
                var y = py / height * pose.HeightFactor;
                head = Math.Min(head, Limit((x * cos) - (y * sin), PivotAcross + pose.Dx));
                head = Math.Min(head, Limit((x * sin) + (y * cos), PivotDown + pose.Dy));
            }
        }

        return Math.Max(SmallestHead, head);
    }

    /// <summary>One frame: the cut-out in a pose, drawn at <paramref name="edge"/> pixels square.</summary>
    public static SKBitmap Render(PictureCut cut, LookPose pose, int edge, double head)
    {
        var size = edge * Supersample;
        using var large = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(large))
        {
            canvas.Clear(SKColors.Transparent);
            DrawHead(canvas, cut.Bitmap, pose, size, head);
            canvas.Flush();
        }

        var frame = new SKBitmap(new SKImageInfo(edge, edge, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(frame))
        {
            canvas.Clear(SKColors.Transparent);
            using var enlarged = SKImage.FromBitmap(large);
            canvas.DrawImage(enlarged, new SKRect(0, 0, edge, edge), reduce);
            canvas.Flush();
        }

        return frame;
    }

    #endregion

    #region Drawing

    private static void DrawHead(SKCanvas canvas, SKBitmap source, LookPose pose, int size, double head)
    {
        var pivotX = (float)(size * PivotAcross);
        var pivotY = (float)(size * PivotDown);
        var tall = (float)(size * head);
        var wide = tall * source.Width / source.Height;
        using var image = SKImage.FromBitmap(source);
        using var paint = new SKPaint { IsAntialias = true };
        using var tint = Tint(pose);
        paint.ColorFilter = tint;

        canvas.Save();
        canvas.Translate((float)(pose.Dx * size), (float)(pose.Dy * size));
        canvas.RotateDegrees((float)pose.Degrees, pivotX, pivotY);
        canvas.Scale((float)pose.WidthFactor, (float)pose.HeightFactor, pivotX, pivotY);
        canvas.DrawImage(image, new SKRect(pivotX - (wide / 2), pivotY - tall, pivotX + (wide / 2), pivotY), enlarge, paint);
        canvas.Restore();
    }

    /// <summary>The cast and the paleness, made of the picture's own pixels and never of a theme colour.</summary>
    private static SKColorFilter? Tint(LookPose pose)
    {
        if (pose.Cast > 0)
        {
            var red = new SKColor(LookMotions.FailureRed, LookMotions.FailureGreen, LookMotions.FailureBlue, Level(pose.Cast));
            return SKColorFilter.CreateBlendMode(red, SKBlendMode.SrcATop);
        }

        return pose.Pale > 0
            ? SKColorFilter.CreateBlendMode(new SKColor(255, 255, 255, Level(pose.Pale)), SKBlendMode.SrcATop)
            : null;
    }

    private static byte Level(double share) => (byte)Math.Round(Math.Clamp(share, 0, 1) * 255);

    #endregion

    #region Fitting

    /// <summary>The corners of every coarse cell of the cut-out that holds picture, in pixels from its pivot.</summary>
    private static List<(double X, double Y)> OutlinePoints(SKBitmap bitmap)
    {
        List<(double X, double Y)> points = [];
        var cellWidth = bitmap.Width / (double)OutlineGrid;
        var cellHeight = bitmap.Height / (double)OutlineGrid;
        for (var row = 0; row < OutlineGrid; row++)
        {
            for (var column = 0; column < OutlineGrid; column++)
            {
                if (!HoldsPicture(bitmap, column, row, cellWidth, cellHeight))
                {
                    continue;
                }

                foreach (var (cx, cy) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
                {
                    points.Add((((column + cx) * cellWidth) - (bitmap.Width / 2.0), ((row + cy) * cellHeight) - bitmap.Height));
                }
            }
        }

        return points;
    }

    private static bool HoldsPicture(SKBitmap bitmap, int column, int row, double cellWidth, double cellHeight)
    {
        var left = (int)(column * cellWidth);
        var top = (int)(row * cellHeight);
        var right = Math.Min(bitmap.Width, (int)Math.Ceiling((column + 1) * cellWidth));
        var bottom = Math.Min(bitmap.Height, (int)Math.Ceiling((row + 1) * cellHeight));
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha / 255f >= OutlineAlpha)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The largest head height (a share of the frame) that keeps a point, a share of that height from the pivot, inside
    /// the frame once the pose has moved it: the point's offset from the pivot grows with the head, the pose's own
    /// move does not.
    /// </summary>
    private static double Limit(double offset, double center)
    {
        if (Math.Abs(offset) < 1e-9)
        {
            return double.MaxValue;
        }

        var bound = offset > 0 ? 1 - EdgeRoom : EdgeRoom;
        return (bound - center) / offset;
    }

    #endregion
}
