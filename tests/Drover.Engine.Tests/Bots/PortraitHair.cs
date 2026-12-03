namespace Drover.Engine.Tests.Bots;

/// <summary>
/// The hair: a side-parted cap drawn in a dark base, then a few hundred thin strands that sweep out from the parting,
/// a lit band of lighter strands where the light falls, a soft hairline and a few strands that escape the outline.
/// </summary>
internal static class PortraitHair
{
    #region Private Fields

    private static readonly SKPoint parting = new(440, 150);

    private static readonly SKColor[] strandColours =
    [
        new(26, 17, 12),
        new(44, 29, 20),
        new(64, 42, 28),
        new(88, 60, 38),
    ];

    #endregion

    #region Constants

    private const int Strands = 900;

    private const int Highlights = 170;

    private const int Flyaways = 26;

    #endregion

    #region Public Methods

    public static void Paint(SKCanvas canvas, Random random)
    {
        using var hair = HairPath();
        PaintBase(canvas, hair);
        canvas.Save();
        canvas.ClipPath(hair, antialias: true);
        PaintStrands(canvas, hair, random);
        PaintHighlights(canvas, hair, random);
        canvas.Restore();
        PaintHairline(canvas);
        PaintFlyaways(canvas, random);
    }

    #endregion

    #region Shape

    private static SKPath HairPath()
    {
        using var pathDraft = new SKPathBuilder();
        pathDraft.MoveTo(216, 382);
        pathDraft.CubicTo(188, 290, 240, 140, 392, 124);
        pathDraft.CubicTo(540, 132, 584, 290, 552, 382);
        pathDraft.LineTo(540, 382);
        pathDraft.CubicTo(546, 340, 536, 296, 500, 248);
        pathDraft.CubicTo(480, 222, 456, 208, 440, 208);
        pathDraft.CubicTo(380, 214, 296, 234, 250, 304);
        pathDraft.CubicTo(238, 332, 236, 358, 232, 382);
        pathDraft.Close();
        var path = pathDraft.Detach();
        return path;
    }

    private static void PaintBase(SKCanvas canvas, SKPath hair)
    {
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(220, 130),
            new SKPoint(570, 420),
            [new SKColor(96, 66, 42), new SKColor(52, 34, 24), new SKColor(28, 18, 14)],
            [0f, 0.5f, 1f],
            SKShaderTileMode.Clamp);
        using var paint = PortraitHead.Shaded(shader);
        canvas.DrawPath(hair, paint);
    }

    #endregion

    #region Strands

    private static void PaintStrands(SKCanvas canvas, SKPath hair, Random random)
    {
        var bounds = hair.Bounds;
        for (var count = 0; count < Strands; count++)
        {
            var point = PointIn(hair, bounds, random);
            var colour = strandColours[random.Next(strandColours.Length)].WithAlpha((byte)random.Next(70, 170));
            DrawStrand(canvas, point, colour, (float)(1 + (random.NextDouble() * 1.4)), random.Next(46, 96), random);
        }
    }

    private static void PaintHighlights(SKCanvas canvas, SKPath hair, Random random)
    {
        var sheen = new SKPoint(330, 190);
        var bounds = hair.Bounds;
        for (var count = 0; count < Highlights;)
        {
            var point = PointIn(hair, bounds, random);
            if (SKPoint.Distance(point, sheen) > 120)
            {
                continue;
            }

            var colour = new SKColor(188, 142, 92, (byte)random.Next(50, 110));
            DrawStrand(canvas, point, colour, (float)(1 + (random.NextDouble() * 0.8)), random.Next(40, 80), random);
            count++;
        }
    }

    private static SKPoint PointIn(SKPath hair, SKRect bounds, Random random)
    {
        while (true)
        {
            var point = new SKPoint(
                bounds.Left + ((float)random.NextDouble() * bounds.Width),
                bounds.Top + ((float)random.NextDouble() * bounds.Height));
            if (hair.Contains(point.X, point.Y))
            {
                return point;
            }
        }
    }

    /// <summary>A strand runs away from the parting and bends down with the weight of the hair.</summary>
    private static void DrawStrand(SKCanvas canvas, SKPoint start, SKColor colour, float width, int length, Random random)
    {
        var away = new SKPoint(start.X - parting.X, start.Y - parting.Y);
        var leaning = new SKPoint(away.X, away.Y + 90);
        var size = Math.Max(1, leaning.Length);
        var direction = new SKPoint(leaning.X / size, leaning.Y / size);
        var wobble = (float)((random.NextDouble() - 0.5) * 16);
        var end = new SKPoint(start.X + (direction.X * length), start.Y + (direction.Y * length) + (length * 0.22f));
        var control = new SKPoint(
            ((start.X + end.X) / 2) - (direction.Y * wobble),
            ((start.Y + end.Y) / 2) + (direction.X * wobble));
        using var pathDraft = new SKPathBuilder();
        pathDraft.MoveTo(start);
        pathDraft.QuadTo(control, end);
        using var path = pathDraft.Detach();
        using var paint = PortraitHead.Line(colour, width);
        canvas.DrawPath(path, paint);
    }

    #endregion

    #region Edge

    private static void PaintHairline(SKCanvas canvas)
    {
        using var lineDraft = new SKPathBuilder();
        lineDraft.MoveTo(540, 382);
        lineDraft.CubicTo(546, 340, 536, 296, 500, 248);
        lineDraft.CubicTo(480, 222, 456, 208, 440, 208);
        lineDraft.CubicTo(380, 214, 296, 234, 250, 304);
        lineDraft.CubicTo(238, 332, 236, 358, 232, 382);
        using var line = lineDraft.Detach();
        using var soft = PortraitHead.Line(new SKColor(46, 28, 20, 140), 6, 3);
        canvas.DrawPath(line, soft);
        PortraitHead.Glow(canvas, new SKPoint(384, 226), new SKSize(150, 16), new SKColor(60, 34, 24, 70), 10);
    }

    private static void PaintFlyaways(SKCanvas canvas, Random random)
    {
        using var outlineDraft = new SKPathBuilder();
        outlineDraft.MoveTo(216, 382);
        outlineDraft.CubicTo(188, 290, 240, 140, 392, 124);
        outlineDraft.CubicTo(540, 132, 584, 290, 552, 382);
        using var outline = outlineDraft.Detach();
        using var measure = new SKPathMeasure(outline);
        var centre = new SKPoint(PortraitHead.MiddleX, 330);
        for (var count = 0; count < Flyaways; count++)
        {
            measure.GetPositionAndTangent((float)(random.NextDouble() * measure.Length), out var at, out var tangent);
            var normal = new SKPoint(-tangent.Y, tangent.X);
            if (Dot(normal, new SKPoint(at.X - centre.X, at.Y - centre.Y)) < 0)
            {
                normal = new SKPoint(-normal.X, -normal.Y);
            }

            var reach = 7 + (float)(random.NextDouble() * 14);
            var bend = (float)((random.NextDouble() - 0.5) * 14);
            using var strandDraft = new SKPathBuilder();
            strandDraft.MoveTo(at.X - (normal.X * 4), at.Y - (normal.Y * 4));
            strandDraft.QuadTo(
                at.X + (normal.X * reach * 0.5f) + (tangent.X * bend),
                at.Y + (normal.Y * reach * 0.5f) + (tangent.Y * bend),
                at.X + (normal.X * reach),
                at.Y + (normal.Y * reach));
            using var strand = strandDraft.Detach();
            using var paint = PortraitHead.Line(new SKColor(52, 34, 24, (byte)random.Next(60, 120)), 0.9f);
            canvas.DrawPath(strand, paint);
        }
    }

    private static float Dot(SKPoint one, SKPoint other) => (one.X * other.X) + (one.Y * other.Y);

    #endregion
}
