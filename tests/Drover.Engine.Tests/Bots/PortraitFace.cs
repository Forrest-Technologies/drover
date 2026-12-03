namespace Drover.Engine.Tests.Bots;

/// <summary>
/// The face: ears, the head's shaded skin, eyes with irises and catchlights, brows, the nose with its shadow and lips.
/// The light comes from the upper left, so the right of the face is the shaded side.
/// </summary>
internal static class PortraitFace
{
    #region Private Fields

    private static readonly SKColor skinLight = new(241, 198, 166);

    private static readonly SKColor skinMid = new(219, 167, 135);

    private static readonly SKColor skinShade = new(176, 122, 96);

    private static readonly SKColor shadow = new(104, 60, 46);

    #endregion

    #region Constants

    private const float EyeY = 398;

    private const float EyeOffset = 60;

    private const float EyeHalfWidth = 33;

    #endregion

    #region Public Methods

    public static void Paint(SKCanvas canvas)
    {
        PaintEars(canvas);
        PaintSkin(canvas);
        PaintEyes(canvas);
        PaintBrows(canvas);
        PaintNose(canvas);
        PaintLips(canvas);
    }

    #endregion

    #region Head and Ears

    private static SKPath HeadPath()
    {
        using var pathDraft = new SKPathBuilder();
        pathDraft.MoveTo(384, 170);
        pathDraft.CubicTo(470, 170, 540, 230, 548, 320);
        pathDraft.CubicTo(554, 420, 530, 520, 480, 580);
        pathDraft.CubicTo(448, 618, 416, 634, 384, 634);
        pathDraft.CubicTo(352, 634, 320, 618, 288, 580);
        pathDraft.CubicTo(238, 520, 214, 420, 220, 320);
        pathDraft.CubicTo(228, 230, 298, 170, 384, 170);
        pathDraft.Close();
        var path = pathDraft.Detach();
        return path;
    }

    private static void PaintEars(SKCanvas canvas)
    {
        float[] sides = [-1, 1];
        foreach (var side in sides)
        {
            var centre = new SKPoint(PortraitHead.MiddleX + (side * 162), 428);
            PortraitHead.Glow(canvas, centre, new SKSize(25, 47), skinMid, 1.5f);
            PortraitHead.Glow(
                canvas,
                new SKPoint(centre.X + (side * 3), centre.Y + 4),
                new SKSize(11, 30),
                new SKColor(150, 92, 72, 170),
                6);
            PortraitHead.Glow(
                canvas,
                new SKPoint(centre.X - (side * 12), centre.Y),
                new SKSize(10, 40),
                new SKColor(90, 52, 40, 120),
                8);
        }
    }

    private static void PaintSkin(SKCanvas canvas)
    {
        using var head = HeadPath();
        using var shader = SKShader.CreateRadialGradient(
            new SKPoint(350, 350),
            340,
            [skinLight, skinMid, skinShade],
            [0f, 0.55f, 1f],
            SKShaderTileMode.Clamp);
        using var skin = PortraitHead.Shaded(shader);
        canvas.DrawPath(head, skin);

        canvas.Save();
        canvas.ClipPath(head, antialias: true);
        PortraitHead.Glow(canvas, new SKPoint(566, 410), new SKSize(110, 270), shadow.WithAlpha(110), 44);
        PortraitHead.Glow(canvas, new SKPoint(384, 660), new SKSize(210, 70), shadow.WithAlpha(110), 34);
        PortraitHead.Glow(canvas, new SKPoint(300, 500), new SKSize(60, 46), new SKColor(228, 120, 110, 60), 26);
        PortraitHead.Glow(canvas, new SKPoint(470, 500), new SKSize(56, 44), new SKColor(214, 110, 100, 46), 26);
        PortraitHead.Glow(canvas, new SKPoint(346, 262), new SKSize(96, 54), new SKColor(255, 238, 216, 84), 30);
        PortraitHead.Glow(canvas, new SKPoint(384, 440), new SKSize(40, 80), new SKColor(255, 232, 208, 34), 24);
        PortraitHead.Glow(canvas, new SKPoint(330, 440), new SKSize(40, 24), new SKColor(255, 236, 214, 40), 16);
        PaintPores(canvas);
        canvas.Restore();
    }

    private static void PaintPores(SKCanvas canvas)
    {
        var random = new Random(17);
        for (var pore = 0; pore < 900; pore++)
        {
            var x = 230 + (float)(random.NextDouble() * 310);
            var y = 200 + (float)(random.NextDouble() * 430);
            var dark = random.Next(3) > 0;
            using var dot = PortraitHead.Fill(
                dark ? shadow.WithAlpha((byte)random.Next(10, 28)) : new SKColor(255, 236, 216, 16),
                0.6f);
            canvas.DrawCircle(x, y, 0.8f + (float)random.NextDouble(), dot);
        }
    }

    #endregion

    #region Eyes and Brows

    private static void PaintEyes(SKCanvas canvas)
    {
        float[] sides = [-1, 1];
        foreach (var side in sides)
        {
            PaintEye(canvas, PortraitHead.MiddleX + (side * EyeOffset), side);
        }
    }

    private static void PaintEye(SKCanvas canvas, float x, float side)
    {
        PortraitHead.Glow(canvas, new SKPoint(x, EyeY - 8), new SKSize(46, 26), shadow.WithAlpha(70), 14);
        PortraitHead.Glow(canvas, new SKPoint(x, EyeY + 26), new SKSize(36, 8), shadow.WithAlpha(46), 8);
        using var opening = EyeOpening(x);
        canvas.Save();
        canvas.ClipPath(opening, antialias: true);
        PaintEyeball(canvas, x, side);
        canvas.Restore();
        PaintLids(canvas, x);
    }

    private static SKPath EyeOpening(float x)
    {
        using var pathDraft = new SKPathBuilder();
        pathDraft.MoveTo(x - EyeHalfWidth, EyeY + 3);
        pathDraft.CubicTo(x - 18, EyeY - 21, x + 18, EyeY - 23, x + EyeHalfWidth, EyeY + 2);
        pathDraft.CubicTo(x + 16, EyeY + 17, x - 16, EyeY + 17, x - EyeHalfWidth, EyeY + 3);
        pathDraft.Close();
        var path = pathDraft.Detach();
        return path;
    }

    private static void PaintEyeball(SKCanvas canvas, float x, float side)
    {
        using var white = SKShader.CreateLinearGradient(
            new SKPoint(0, EyeY - 22),
            new SKPoint(0, EyeY + 17),
            [new SKColor(226, 218, 214), new SKColor(252, 249, 246), new SKColor(230, 220, 216)],
            [0f, 0.45f, 1f],
            SKShaderTileMode.Clamp);
        using var sclera = PortraitHead.Shaded(white);
        canvas.DrawRect(x - 40, EyeY - 30, 80, 60, sclera);
        var iris = new SKPoint(x + (side * -3), EyeY - 1);
        PaintIris(canvas, iris);
        using var pupil = PortraitHead.Fill(new SKColor(14, 10, 10));
        canvas.DrawCircle(iris, 6.6f, pupil);
        using var catchlight = PortraitHead.Fill(new SKColor(255, 255, 255, 245));
        canvas.DrawCircle(iris.X - 5, iris.Y - 5, 3.7f, catchlight);
        using var bounce = PortraitHead.Fill(new SKColor(255, 255, 255, 110));
        canvas.DrawCircle(iris.X + 5, iris.Y + 5.5f, 1.9f, bounce);
        PortraitHead.Glow(canvas, new SKPoint(x, EyeY - 14), new SKSize(40, 9), new SKColor(60, 36, 28, 150), 5);
    }

    private static void PaintIris(SKCanvas canvas, SKPoint centre)
    {
        using var shader = SKShader.CreateRadialGradient(
            centre,
            15,
            [new SKColor(166, 122, 66), new SKColor(112, 80, 42), new SKColor(54, 38, 26)],
            [0f, 0.62f, 1f],
            SKShaderTileMode.Clamp);
        using var iris = PortraitHead.Shaded(shader);
        canvas.DrawCircle(centre, 15, iris);
        var random = new Random(31 + (int)centre.X);
        for (var streak = 0; streak < 30; streak++)
        {
            var angle = random.NextDouble() * Math.PI * 2;
            var near = 7 + (random.NextDouble() * 2);
            var far = 12 + (random.NextDouble() * 3);
            var lighter = random.Next(2) == 0;
            using var line = PortraitHead.Line(
                lighter ? new SKColor(214, 170, 104, 70) : new SKColor(40, 26, 18, 80),
                0.9f);
            canvas.DrawLine(
                centre.X + (float)(Math.Cos(angle) * near),
                centre.Y + (float)(Math.Sin(angle) * near),
                centre.X + (float)(Math.Cos(angle) * far),
                centre.Y + (float)(Math.Sin(angle) * far),
                line);
        }

        using var limbal = PortraitHead.Line(new SKColor(24, 16, 12, 190), 2.2f);
        canvas.DrawCircle(centre, 14.4f, limbal);
    }

    private static void PaintLids(SKCanvas canvas, float x)
    {
        using var upperDraft = new SKPathBuilder();
        upperDraft.MoveTo(x - EyeHalfWidth, EyeY + 3);
        upperDraft.CubicTo(x - 18, EyeY - 21, x + 18, EyeY - 23, x + EyeHalfWidth, EyeY + 2);
        using var upper = upperDraft.Detach();
        using var lash = PortraitHead.Line(new SKColor(38, 24, 20), 3.8f);
        canvas.DrawPath(upper, lash);

        using var lowerDraft = new SKPathBuilder();
        lowerDraft.MoveTo(x - EyeHalfWidth + 4, EyeY + 7);
        lowerDraft.CubicTo(x - 14, EyeY + 20, x + 14, EyeY + 20, x + EyeHalfWidth - 3, EyeY + 5);
        using var lower = lowerDraft.Detach();
        using var lowerLid = PortraitHead.Line(new SKColor(146, 92, 78, 150), 1.5f, 0.6f);
        canvas.DrawPath(lower, lowerLid);

        using var creaseDraft = new SKPathBuilder();
        creaseDraft.MoveTo(x - 30, EyeY - 14);
        creaseDraft.CubicTo(x - 14, EyeY - 35, x + 16, EyeY - 37, x + 32, EyeY - 12);
        using var crease = creaseDraft.Detach();
        using var fold = PortraitHead.Line(new SKColor(148, 94, 76, 150), 2.2f, 1);
        canvas.DrawPath(crease, fold);
    }

    private static void PaintBrows(SKCanvas canvas)
    {
        float[] sides = [-1, 1];
        foreach (var side in sides)
        {
            PaintBrow(canvas, PortraitHead.MiddleX + (side * EyeOffset), side);
        }
    }

    private static void PaintBrow(SKCanvas canvas, float x, float side)
    {
        float X(float outward) => x + (side * outward);
        const float Top = EyeY - 14;
        using var shapeDraft = new SKPathBuilder();
        shapeDraft.MoveTo(X(-42), Top - 24);
        shapeDraft.CubicTo(X(-20), Top - 44, X(22), Top - 50, X(50), Top - 28);
        shapeDraft.CubicTo(X(24), Top - 40, X(-16), Top - 34, X(-42), Top - 10);
        shapeDraft.Close();
        using var shape = shapeDraft.Detach();
        using var browBase = PortraitHead.Fill(new SKColor(72, 48, 34, 230), 0.9f);
        canvas.DrawPath(shape, browBase);

        var random = new Random(53 + (int)x);
        for (var hair = 0; hair < 46; hair++)
        {
            var along = random.NextDouble();
            var px = X((float)(-40 + (along * 88)));
            var py = (float)(Top - 22 - (Math.Sin(along * Math.PI) * 20) + (random.NextDouble() * 10 - 4) + (along * 6));
            using var stroke = PortraitHead.Line(new SKColor(46, 30, 22, 150), 1.3f);
            canvas.DrawLine(px, py, px + (side * 5), py - 3 - (float)(random.NextDouble() * 3), stroke);
        }
    }

    #endregion

    #region Nose and Lips

    private static void PaintNose(SKCanvas canvas)
    {
        using var bridgeDraft = new SKPathBuilder();
        bridgeDraft.MoveTo(404, 382);
        bridgeDraft.CubicTo(410, 420, 414, 460, 416, 496);
        using var bridge = bridgeDraft.Detach();
        using var side = PortraitHead.Line(shadow.WithAlpha(60), 16, 9);
        canvas.DrawPath(bridge, side);
        PortraitHead.Glow(canvas, new SKPoint(382, 440), new SKSize(10, 52), new SKColor(255, 232, 208, 46), 9);
        PortraitHead.Glow(canvas, new SKPoint(381, 500), new SKSize(17, 15), new SKColor(255, 230, 205, 90), 8);
        PortraitHead.Glow(canvas, new SKPoint(384, 540), new SKSize(44, 11), shadow.WithAlpha(100), 8);

        float[] sides = [-1, 1];
        foreach (var wing in sides)
        {
            var x = PortraitHead.MiddleX + (wing * 21);
            PortraitHead.Glow(canvas, new SKPoint(x, 524), new SKSize(9, 5.5f), new SKColor(80, 40, 32, 190), 1.6f);
            using var curveDraft = new SKPathBuilder();
            curveDraft.MoveTo(PortraitHead.MiddleX + (wing * 33), 498);
            curveDraft.CubicTo(
                PortraitHead.MiddleX + (wing * 40),
                510,
                PortraitHead.MiddleX + (wing * 36),
                530,
                PortraitHead.MiddleX + (wing * 20),
                538);
            using var curve = curveDraft.Detach();
            using var edge = PortraitHead.Line(shadow.WithAlpha(120), 3, 2);
            canvas.DrawPath(curve, edge);
        }
    }

    private static void PaintLips(SKCanvas canvas)
    {
        using var upperDraft = new SKPathBuilder();
        upperDraft.MoveTo(330, 586);
        upperDraft.CubicTo(352, 574, 366, 565, 384, 572);
        upperDraft.CubicTo(402, 565, 416, 574, 438, 586);
        upperDraft.CubicTo(418, 592, 400, 590, 384, 590);
        upperDraft.CubicTo(368, 590, 350, 592, 330, 586);
        upperDraft.Close();
        using var upper = upperDraft.Detach();
        using var lowerDraft = new SKPathBuilder();
        lowerDraft.MoveTo(330, 587);
        lowerDraft.CubicTo(350, 593, 368, 591, 384, 591);
        lowerDraft.CubicTo(400, 591, 418, 593, 438, 587);
        lowerDraft.CubicTo(426, 612, 404, 622, 384, 622);
        lowerDraft.CubicTo(364, 622, 342, 612, 330, 587);
        lowerDraft.Close();
        using var lower = lowerDraft.Detach();

        PortraitHead.Glow(canvas, new SKPoint(384, 634), new SKSize(36, 9), shadow.WithAlpha(90), 6);
        using var upperPaint = PortraitHead.Fill(new SKColor(166, 90, 86));
        canvas.DrawPath(upper, upperPaint);
        using var lowerShader = SKShader.CreateLinearGradient(
            new SKPoint(0, 590),
            new SKPoint(0, 622),
            [new SKColor(178, 98, 92), new SKColor(200, 118, 108)],
            SKShaderTileMode.Clamp);
        using var lowerPaint = PortraitHead.Shaded(lowerShader);
        canvas.DrawPath(lower, lowerPaint);
        PortraitHead.Glow(canvas, new SKPoint(382, 606), new SKSize(22, 5.5f), new SKColor(255, 240, 232, 90), 4);

        using var partingDraft = new SKPathBuilder();
        partingDraft.MoveTo(328, 585);
        partingDraft.CubicTo(350, 592, 368, 591, 384, 591);
        partingDraft.CubicTo(400, 591, 418, 592, 440, 585);
        using var parting = partingDraft.Detach();
        using var line = PortraitHead.Line(new SKColor(104, 52, 50), 2.8f, 0.5f);
        canvas.DrawPath(parting, line);
        PortraitHead.Glow(canvas, new SKPoint(324, 584), new SKSize(7, 7), shadow.WithAlpha(90), 3);
        PortraitHead.Glow(canvas, new SKPoint(444, 584), new SKSize(7, 7), shadow.WithAlpha(110), 3);
    }

    #endregion
}
