namespace Drover.Engine.Tests.Bots;

/// <summary>The jacket and shirt that run off the bottom of the portrait, the neck and open chest, and the collar.</summary>
internal static class PortraitBody
{
    #region Constants

    private const float Lift = 44;

    private const float Bottom = PortraitHead.Height + Lift + 60;

    private const float NeckHalfWidth = 82;

    #endregion

    #region Public Methods

    /// <summary>The body is drawn lower than the face needs and lifted, so the shoulders sit close under the jaw.</summary>
    public static void Paint(SKCanvas canvas)
    {
        canvas.Save();
        canvas.Translate(0, -Lift);
        PaintShirt(canvas);
        PaintJacket(canvas);
        PaintNeck(canvas);
        PaintCollar(canvas);
        canvas.Restore();
    }

    #endregion

    #region Clothes

    private static void PaintShirt(SKCanvas canvas)
    {
        using var draft = new SKPathBuilder();
        draft.MoveTo(290, 700);
        draft.LineTo(478, 700);
        draft.LineTo(PortraitHead.MiddleX, Bottom);
        draft.Close();
        using var path = draft.Detach();
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 700),
            new SKPoint(0, 1000),
            [new SKColor(240, 242, 246), new SKColor(194, 199, 210)],
            SKShaderTileMode.Clamp);
        using var cloth = PortraitHead.Shaded(shader);
        canvas.DrawPath(path, cloth);
        using var placket = PortraitHead.Line(new SKColor(120, 128, 144, 90), 3, 2);
        canvas.DrawLine(PortraitHead.MiddleX, 840, PortraitHead.MiddleX, Bottom, placket);
    }

    private static void PaintJacket(SKCanvas canvas)
    {
        using var path = JacketPath();
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(60, 720),
            new SKPoint(720, 1000),
            [new SKColor(70, 80, 102), new SKColor(36, 42, 58), new SKColor(24, 28, 40)],
            [0f, 0.6f, 1f],
            SKShaderTileMode.Clamp);
        using var cloth = PortraitHead.Shaded(shader);
        canvas.DrawPath(path, cloth);

        canvas.Save();
        canvas.ClipPath(path, antialias: true);
        PortraitHead.Glow(canvas, new SKPoint(170, 810), new SKSize(160, 60), new SKColor(150, 164, 196, 80), 30);
        PortraitHead.Glow(canvas, new SKPoint(640, 960), new SKSize(180, 80), new SKColor(8, 10, 18, 120), 30);
        canvas.Restore();

        using var edge = PortraitHead.Line(new SKColor(10, 12, 20, 160), 3, 1.5f);
        canvas.DrawLine(310, 700, PortraitHead.MiddleX, 960, edge);
        canvas.DrawLine(458, 700, PortraitHead.MiddleX, 960, edge);
    }

    /// <summary>The shoulders and the jacket's V, with the shirt showing in it.</summary>
    private static SKPath JacketPath()
    {
        using var draft = new SKPathBuilder();
        draft.MoveTo(-60, Bottom);
        draft.LineTo(-60, 900);
        draft.CubicTo(-10, 812, 120, 776, 244, 750);
        draft.CubicTo(284, 742, 304, 726, 310, 700);
        draft.LineTo(PortraitHead.MiddleX, 960);
        draft.LineTo(458, 700);
        draft.CubicTo(464, 726, 484, 742, 524, 750);
        draft.CubicTo(648, 776, 778, 812, 828, 900);
        draft.LineTo(828, Bottom);
        draft.Close();
        return draft.Detach();
    }

    #endregion

    #region Neck and Collar

    /// <summary>The neck runs up under the jaw and opens into the V of the chest between the collar.</summary>
    private static SKPath NeckPath()
    {
        var middle = PortraitHead.MiddleX;
        using var draft = new SKPathBuilder();
        draft.MoveTo(middle - NeckHalfWidth + 4, 520);
        draft.CubicTo(middle - NeckHalfWidth, 600, middle - NeckHalfWidth - 2, 680, middle - NeckHalfWidth - 6, 724);
        draft.LineTo(middle, 842);
        draft.LineTo(middle + NeckHalfWidth + 6, 724);
        draft.CubicTo(middle + NeckHalfWidth + 2, 680, middle + NeckHalfWidth, 600, middle + NeckHalfWidth - 4, 520);
        draft.Close();
        return draft.Detach();
    }

    private static void PaintNeck(SKCanvas canvas)
    {
        using var path = NeckPath();
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(300, 560),
            new SKPoint(470, 760),
            [new SKColor(216, 162, 130), new SKColor(184, 130, 102)],
            SKShaderTileMode.Clamp);
        using var skin = PortraitHead.Shaded(shader);
        canvas.DrawPath(path, skin);

        canvas.Save();
        canvas.ClipPath(path, antialias: true);
        PortraitHead.Glow(canvas, new SKPoint(PortraitHead.MiddleX, 640), new SKSize(130, 74), new SKColor(84, 46, 36, 160), 28);
        PortraitHead.Glow(canvas, new SKPoint(458, 720), new SKSize(34, 100), new SKColor(84, 46, 36, 80), 20);
        PortraitHead.Glow(canvas, new SKPoint(PortraitHead.MiddleX, 770), new SKSize(40, 20), new SKColor(255, 226, 200, 50), 12);
        canvas.Restore();
    }

    private static void PaintCollar(SKCanvas canvas)
    {
        float[] sides = [-1, 1];
        foreach (var side in sides)
        {
            using var wing = CollarWing(side);
            using var shader = SKShader.CreateLinearGradient(
                new SKPoint(PortraitHead.MiddleX + (side * 130), 640),
                new SKPoint(PortraitHead.MiddleX + (side * 30), 820),
                [new SKColor(252, 252, 254), new SKColor(208, 213, 224)],
                SKShaderTileMode.Clamp);
            using var cloth = PortraitHead.Shaded(shader);
            canvas.DrawPath(wing, cloth);
            using var seam = PortraitHead.Line(new SKColor(150, 158, 174, 200), 1.6f);
            canvas.DrawPath(wing, seam);
            using var inner = PortraitHead.Line(new SKColor(70, 50, 44, 90), 6, 4);
            canvas.DrawLine(
                PortraitHead.MiddleX + (side * (NeckHalfWidth - 8)),
                660,
                PortraitHead.MiddleX + (side * 14),
                836,
                inner);
        }
    }

    private static SKPath CollarWing(float side)
    {
        float X(float offset) => PortraitHead.MiddleX + (side * offset);
        using var draft = new SKPathBuilder();
        draft.MoveTo(X(NeckHalfWidth + 6), 640);
        draft.CubicTo(X(NeckHalfWidth + 12), 690, X(NeckHalfWidth + 26), 736, X(NeckHalfWidth + 62), 780);
        draft.LineTo(X(10), 848);
        draft.CubicTo(X(16), 790, X(40), 724, X(NeckHalfWidth - 14), 660);
        draft.Close();
        return draft.Detach();
    }

    #endregion
}
