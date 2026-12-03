namespace Drover.Engine.Bots;

/// <summary>
/// Cuts the background out of a bot's picture once, so every frame of an animated look moves the same head. A picture
/// that already has transparency keeps it. Otherwise the border is sampled all the way round, a smooth model of the
/// background (a flat colour, a gradient or a vignette) is fitted to it, and the background is grown inward from the
/// edges while pixels stay close to that model in perceived colour. A colour is never matched across the interior, so a
/// white shirt on a white wall keeps its shirt. The matte edge is softened over about two pixels, the colour of the old
/// background is taken out of edge pixels, and the picture is cropped to the subject. A border that is not one
/// background keeps the picture whole.
/// </summary>
internal static class PictureCutout
{
    #region Private Fields

    private static readonly float[] linearLight =
    [
        .. Enumerable.Range(0, 256).Select(value =>
        {
            var unit = value / 255f;
            return unit <= 0.04045f ? unit / 12.92f : MathF.Pow((unit + 0.055f) / 1.055f, 2.4f);
        }),
    ];

    #endregion

    #region Constants

    internal const double Tolerance = 9;

    private const double OwnColourShare = 0.5;

    private const int MinimumEdge = 12;

    private const long MaxPixels = 16_000_000;

    private const double MinimumBackgroundShare = 0.55;

    private const double TransparentBorderShare = 0.5;

    private const float MatteSigma = 0.9f;

    private const double SpeckShare = 0.01;

    private const int SpeckPixels = 12;

    private const double CutEdgeShare = 0.04;

    private const double FeatherShare = 0.07;

    private const double MixSlack = 22;

    private const int InteriorSearch = 3;

    #endregion

    #region Public Methods

    /// <summary>The cut-out of an encoded picture, or null when it cannot be read.</summary>
    public static PictureCut? Cut(ReadOnlyMemory<byte> encoded)
    {
        using var source = Decode(encoded);
        if (source is null)
        {
            return null;
        }

        var picture = new Pixels(source);
        if (picture.Width < MinimumEdge || picture.Height < MinimumEdge)
        {
            return picture.Whole(keptBackground: false);
        }

        if (picture.ShareOfTransparentBorder() >= TransparentBorderShare)
        {
            return picture.Crop(picture.AlphaAsMatte());
        }

        var border = picture.BorderSamples();
        var model = BackgroundRuns.FitBackground(border, picture.Width, picture.Height);
        if (model.InlierShare(border) < MinimumBackgroundShare)
        {
            return picture.Whole(keptBackground: true);
        }

        var background = picture.GrowBackground(model);
        picture.DropSpecks(background);
        if (background.All(isBackground => isBackground))
        {
            return picture.Whole(keptBackground: true);
        }

        var matte = picture.SoftMatte(background);
        picture.Defringe(matte, background, model);
        return picture.Crop(matte);
    }

    #endregion

    #region Decoding

    internal static SKBitmap? Decode(ReadOnlyMemory<byte> encoded)
    {
        using var data = SKData.CreateCopy(encoded.Span);
        using var codec = SKCodec.Create(data);
        if (codec is null
            || codec.Info.Width <= 0
            || codec.Info.Height <= 0
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            return null;
        }

        return SKBitmap.Decode(
            codec,
            new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
    }

    #endregion

    #region Colour

    internal static (float L, float A, float B) ToLab(byte red, byte green, byte blue)
    {
        var r = linearLight[red];
        var g = linearLight[green];
        var b = linearLight[blue];
        var x = ((0.4124564f * r) + (0.3575761f * g) + (0.1804375f * b)) / 0.95047f;
        var y = (0.2126729f * r) + (0.7151522f * g) + (0.0721750f * b);
        var z = ((0.0193339f * r) + (0.1191920f * g) + (0.9503041f * b)) / 1.08883f;
        var fx = LabCurve(x);
        var fy = LabCurve(y);
        var fz = LabCurve(z);
        return ((116f * fy) - 16f, 500f * (fx - fy), 200f * (fy - fz));
    }

    private static float LabCurve(float value) =>
        value > 0.008856f ? MathF.Cbrt(value) : (7.787f * value) + (16f / 116f);

    #endregion

    #region Nested Types

    /// <summary>A picture's pixels, its colour in perceptual form, and the steps that cut it.</summary>
    private sealed class Pixels
    {
        #region Private Fields

        private readonly byte[] rgba;

        private readonly float[] lab;

        #endregion

        #region Constructors

        public Pixels(SKBitmap source)
        {
            Width = source.Width;
            Height = source.Height;
            rgba = source.GetPixelSpan().ToArray();
            lab = SmoothedLab();
        }

        #endregion

        #region Properties

        public int Width { get; }

        public int Height { get; }

        #endregion

        #region Border

        public double ShareOfTransparentBorder()
        {
            var transparent = 0;
            var total = 0;
            foreach (var index in RingIndexes(1))
            {
                total++;
                if (rgba[(index * 4) + 3] < 128)
                {
                    transparent++;
                }
            }

            return total == 0 ? 0 : transparent / (double)total;
        }

        /// <summary>The outermost pixels, walked once round the picture, leaving out the transparent ones.</summary>
        public List<BorderSample> BorderSamples()
        {
            List<BorderSample> samples = [];
            foreach (var index in RingInOrder())
            {
                if (rgba[(index * 4) + 3] >= 128)
                {
                    samples.Add(new BorderSample(index % Width, index / Width, Lab(index)));
                }
            }

            return samples;
        }

        private IEnumerable<int> RingInOrder()
        {
            for (var x = 0; x < Width; x++)
            {
                yield return x;
            }

            for (var y = 1; y < Height; y++)
            {
                yield return (y * Width) + Width - 1;
            }

            for (var x = Width - 2; x >= 0; x--)
            {
                yield return ((Height - 1) * Width) + x;
            }

            for (var y = Height - 2; y > 0; y--)
            {
                yield return y * Width;
            }
        }

        private IEnumerable<int> RingIndexes(int width)
        {
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    if (x < width || y < width || x >= Width - width || y >= Height - width)
                    {
                        yield return (y * Width) + x;
                    }
                }
            }
        }

        #endregion

        #region Background

        /// <summary>True for every pixel that is background: close to the model and joined to the border.</summary>
        public bool[] GrowBackground(BackgroundModel model)
        {
            var count = Width * Height;
            var background = new bool[count];
            Queue<int> frontier = [];

            foreach (var index in RingIndexes(1))
            {
                if (IsBackgroundLike(index, model))
                {
                    background[index] = true;
                    frontier.Enqueue(index);
                }
            }

            while (frontier.Count > 0)
            {
                var index = frontier.Dequeue();
                foreach (var next in Neighbours(index))
                {
                    if (!background[next] && IsBackgroundLike(next, model))
                    {
                        background[next] = true;
                        frontier.Enqueue(next);
                    }
                }
            }

            return background;
        }

        /// <summary>Takes tiny leftover islands of the subject out, so grain does not widen the crop.</summary>
        public void DropSpecks(bool[] background)
        {
            var label = new int[background.Length];
            List<int> areas = [];
            var largest = 0;
            for (var start = 0; start < background.Length; start++)
            {
                if (background[start] || label[start] != 0)
                {
                    continue;
                }

                areas.Add(Flood(start, areas.Count + 1, background, label));
                largest = Math.Max(largest, areas[^1]);
            }

            var smallest = Math.Max(SpeckPixels, (int)(largest * SpeckShare));
            for (var index = 0; index < background.Length; index++)
            {
                if (!background[index] && areas[label[index] - 1] < smallest)
                {
                    background[index] = true;
                }
            }
        }

        private int Flood(int start, int number, bool[] background, int[] label)
        {
            var area = 0;
            Queue<int> frontier = [];
            label[start] = number;
            frontier.Enqueue(start);
            while (frontier.Count > 0)
            {
                var index = frontier.Dequeue();
                area++;
                foreach (var next in Neighbours(index))
                {
                    if (!background[next] && label[next] == 0)
                    {
                        label[next] = number;
                        frontier.Enqueue(next);
                    }
                }
            }

            return area;
        }

        /// <summary>
        /// A pixel is background when it is transparent already, or its smoothed colour is near the model, or its own
        /// colour is very near it. The own colour counts so the smoothing, which blends an edge's two sides, does not
        /// leave a rim of the old background around the subject.
        /// </summary>
        private bool IsBackgroundLike(int index, BackgroundModel model)
        {
            var (x, y) = (index % Width, index / Width);
            if (rgba[(index * 4) + 3] < 128 || model.Distance(Lab(index), x, y) <= model.Tolerance)
            {
                return true;
            }

            var own = ToLab(rgba[index * 4], rgba[(index * 4) + 1], rgba[(index * 4) + 2]);
            return model.Distance(own, x, y) <= PictureCutout.Tolerance * OwnColourShare;
        }

        private IEnumerable<int> Neighbours(int index)
        {
            var x = index % Width;
            var y = index / Width;
            if (x > 0)
            {
                yield return index - 1;
            }

            if (x < Width - 1)
            {
                yield return index + 1;
            }

            if (y > 0)
            {
                yield return index - Width;
            }

            if (y < Height - 1)
            {
                yield return index + Width;
            }
        }

        #endregion

        #region Matte

        /// <summary>The subject's alpha: eroded by a pixel so no background rides in, then softened over about two.</summary>
        public float[] SoftMatte(bool[] background)
        {
            var inner = new float[background.Length];
            for (var index = 0; index < inner.Length; index++)
            {
                inner[index] = !background[index] && Neighbours(index).All(next => !background[next]) ? 1f : 0f;
            }

            var soft = Blur(inner);
            for (var index = 0; index < soft.Length; index++)
            {
                soft[index] = background[index] ? 0f : soft[index] * (rgba[(index * 4) + 3] / 255f);
            }

            return soft;
        }

        public float[] AlphaAsMatte()
        {
            var matte = new float[Width * Height];
            for (var index = 0; index < matte.Length; index++)
            {
                matte[index] = rgba[(index * 4) + 3] / 255f;
            }

            return matte;
        }

        private float[] Blur(float[] source)
        {
            var kernel = GaussianKernel();
            var radius = kernel.Length / 2;
            var across = new float[source.Length];
            var result = new float[source.Length];
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var sum = 0f;
                    for (var step = -radius; step <= radius; step++)
                    {
                        sum += kernel[step + radius] * source[(y * Width) + Math.Clamp(x + step, 0, Width - 1)];
                    }

                    across[(y * Width) + x] = sum;
                }
            }

            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var sum = 0f;
                    for (var step = -radius; step <= radius; step++)
                    {
                        sum += kernel[step + radius] * across[(Math.Clamp(y + step, 0, Height - 1) * Width) + x];
                    }

                    result[(y * Width) + x] = sum;
                }
            }

            return result;
        }

        private static float[] GaussianKernel()
        {
            const int Radius = 2;
            var weights = new float[(Radius * 2) + 1];
            for (var step = -Radius; step <= Radius; step++)
            {
                weights[step + Radius] = MathF.Exp(-(step * step) / (2 * MatteSigma * MatteSigma));
            }

            var total = weights.Sum();
            return [.. weights.Select(weight => weight / total)];
        }

        #endregion

        #region Defringe

        /// <summary>
        /// Takes the old background's colour out of the matte's edge. An edge pixel that lies on the line between the
        /// background and the colour just inside it is a mix of the two, so it takes the inside colour. A pixel off
        /// that line, such as an outline, keeps its own colour.
        /// </summary>
        public void Defringe(float[] matte, bool[] background, BackgroundModel model)
        {
            var settled = (byte[])rgba.Clone();
            for (var index = 0; index < matte.Length; index++)
            {
                if (background[index] || matte[index] >= 0.999f)
                {
                    continue;
                }

                if (NearestInterior(index, matte) is { } inside)
                {
                    TakeInsideColour(settled, index, inside, model);
                }
            }

            Array.Copy(settled, rgba, settled.Length);
        }

        private void TakeInsideColour(byte[] settled, int index, int inside, BackgroundModel model)
        {
            var (br, bg, bb) = model.Colour(index % Width, index / Width);
            var offset = index * 4;
            var interior = inside * 4;
            var dr = rgba[interior] - br;
            var dg = rgba[interior + 1] - bg;
            var db = rgba[interior + 2] - bb;
            var span = (dr * dr) + (dg * dg) + (db * db);
            if (span < 144)
            {
                return;
            }

            var cr = rgba[offset] - br;
            var cg = rgba[offset + 1] - bg;
            var cb = rgba[offset + 2] - bb;
            var mix = ((cr * dr) + (cg * dg) + (cb * db)) / (double)span;
            var off = Math.Sqrt(
                Math.Pow(cr - (mix * dr), 2) + Math.Pow(cg - (mix * dg), 2) + Math.Pow(cb - (mix * db), 2));
            if (mix is > 0.02 and < 0.98 && off <= MixSlack)
            {
                settled[offset] = rgba[interior];
                settled[offset + 1] = rgba[interior + 1];
                settled[offset + 2] = rgba[interior + 2];
            }
        }

        private int? NearestInterior(int index, float[] matte)
        {
            var x = index % Width;
            var y = index / Width;
            int? best = null;
            var nearest = int.MaxValue;
            for (var dy = -InteriorSearch; dy <= InteriorSearch; dy++)
            {
                for (var dx = -InteriorSearch; dx <= InteriorSearch; dx++)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= Width || ny >= Height)
                    {
                        continue;
                    }

                    var distance = (dx * dx) + (dy * dy);
                    var candidate = (ny * Width) + nx;
                    if (matte[candidate] >= 0.999f && distance < nearest)
                    {
                        nearest = distance;
                        best = candidate;
                    }
                }
            }

            return best;
        }

        #endregion

        #region Crop

        public PictureCut Whole(bool keptBackground)
        {
            var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            rgba.AsSpan().CopyTo(bitmap.GetPixelSpan());
            return new PictureCut(bitmap, keptBackground);
        }

        /// <summary>The subject's box, written as one picture with the matte as its alpha.</summary>
        public PictureCut Crop(float[] matte)
        {
            var box = SubjectBox(matte);
            if (box is not { } found)
            {
                return Whole(keptBackground: true);
            }

            var width = found.Right - found.Left;
            var height = found.Bottom - found.Top;
            var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var target = bitmap.GetPixelSpan();
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var source = ((found.Top + y) * Width) + found.Left + x;
                    var offset = ((y * width) + x) * 4;
                    target[offset] = rgba[source * 4];
                    target[offset + 1] = rgba[(source * 4) + 1];
                    target[offset + 2] = rgba[(source * 4) + 2];
                    target[offset + 3] = (byte)Math.Round(Math.Clamp(matte[source], 0f, 1f) * 255f);
                }
            }

            FeatherCutEdges(target, width, height, TouchedEdges(matte, found));
            return new PictureCut(bitmap, keptBackground: false);
        }

        private (int Left, int Top, int Right, int Bottom)? SubjectBox(float[] matte)
        {
            var left = Width;
            var top = Height;
            var right = -1;
            var bottom = -1;
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    if (matte[(y * Width) + x] < 0.04f)
                    {
                        continue;
                    }

                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            }

            return right < left || bottom < top ? null : (left, top, right + 1, bottom + 1);
        }

        /// <summary>The sides of the box where the subject runs into the edge of the original picture.</summary>
        private CutEdges TouchedEdges(float[] matte, (int Left, int Top, int Right, int Bottom) box) =>
            new(
                box.Left == 0 && TouchesColumn(matte, 0),
                box.Right == Width && TouchesColumn(matte, Width - 1),
                box.Bottom == Height && TouchesRow(matte, Height - 1));

        private bool TouchesColumn(float[] matte, int x)
        {
            var solid = 0;
            for (var y = 0; y < Height; y++)
            {
                solid += matte[(y * Width) + x] > 0.5f ? 1 : 0;
            }

            return solid >= Height * CutEdgeShare;
        }

        private bool TouchesRow(float[] matte, int y)
        {
            var solid = 0;
            for (var x = 0; x < Width; x++)
            {
                solid += matte[(y * Width) + x] > 0.5f ? 1 : 0;
            }

            return solid >= Width * CutEdgeShare;
        }

        /// <summary>
        /// Fades an edge where a head and shoulders picture was cut off by its frame, so the cut does not show as a
        /// straight line when the head moves.
        /// </summary>
        private static void FeatherCutEdges(Span<byte> target, int width, int height, CutEdges edges)
        {
            var across = Math.Max(2, (int)(width * FeatherShare));
            var down = Math.Max(2, (int)(height * FeatherShare));
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var keep = 1f;
                    keep *= edges.Left ? Fade(x, across) : 1f;
                    keep *= edges.Right ? Fade(width - 1 - x, across) : 1f;
                    keep *= edges.Bottom ? Fade(height - 1 - y, down) : 1f;
                    var offset = (((y * width) + x) * 4) + 3;
                    target[offset] = (byte)Math.Round(target[offset] * keep);
                }
            }
        }

        private static float Fade(int distance, int band)
        {
            if (distance >= band)
            {
                return 1f;
            }

            var unit = (distance + 1f) / (band + 1f);
            return unit * unit * (3f - (2f * unit));
        }

        #endregion

        #region Colour Access

        private (float L, float A, float B) Lab(int index) => (lab[index * 3], lab[(index * 3) + 1], lab[(index * 3) + 2]);

        /// <summary>Every pixel's colour as the mean of the opaque pixels around it, so grain does not read as an edge.</summary>
        private float[] SmoothedLab()
        {
            var raw = new float[Width * Height * 3];
            for (var index = 0; index < Width * Height; index++)
            {
                var (l, a, b) = ToLab(rgba[index * 4], rgba[(index * 4) + 1], rgba[(index * 4) + 2]);
                raw[index * 3] = l;
                raw[(index * 3) + 1] = a;
                raw[(index * 3) + 2] = b;
            }

            var smooth = new float[raw.Length];
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    MeanAround(raw, smooth, x, y);
                }
            }

            return smooth;
        }

        private void MeanAround(float[] raw, float[] smooth, int x, int y)
        {
            var sum = (L: 0f, A: 0f, B: 0f);
            var count = 0;
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= Width || ny >= Height)
                    {
                        continue;
                    }

                    var near = (ny * Width) + nx;
                    if (rgba[(near * 4) + 3] < 128 && (dx != 0 || dy != 0))
                    {
                        continue;
                    }

                    sum = (sum.L + raw[near * 3], sum.A + raw[(near * 3) + 1], sum.B + raw[(near * 3) + 2]);
                    count++;
                }
            }

            var index = (y * Width) + x;
            smooth[index * 3] = sum.L / count;
            smooth[(index * 3) + 1] = sum.A / count;
            smooth[(index * 3) + 2] = sum.B / count;
        }

        #endregion
    }

    private readonly record struct CutEdges(bool Left, bool Right, bool Bottom);

    #endregion
}

/// <summary>One sampled pixel of a picture's border and its colour in perceptual form.</summary>
internal readonly record struct BorderSample(int X, int Y, (float L, float A, float B) Lab);

/// <summary>A cut-out head: its pixels cropped to the subject, with alpha, and whether the background was kept.</summary>
internal sealed class PictureCut(SKBitmap bitmap, bool keptBackground) : IDisposable
{
    #region Properties

    public SKBitmap Bitmap => bitmap;

    /// <summary>True when the border was not one background, so the whole picture is kept.</summary>
    public bool KeptBackground => keptBackground;

    #endregion

    #region Public Methods

    /// <summary>A cut-out read back from the PNG it was written as, or null when it cannot be read.</summary>
    public static PictureCut? FromPng(ReadOnlyMemory<byte> png, bool keptBackground) =>
        PictureCutout.Decode(png) is { } bitmap ? new PictureCut(bitmap, keptBackground) : null;

    public byte[] Encode()
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    public void Dispose() => bitmap.Dispose();

    #endregion
}

/// <summary>
/// Finds the background along a picture's border. The border is cut into runs wherever its colour jumps, so a subject
/// that runs off the picture, such as shoulders, is a run of its own beside the runs of the background. The longest
/// run is taken as background, and any other run that matches the model fitted to it joins it.
/// </summary>
internal static class BackgroundRuns
{
    #region Constants

    private const double JumpTolerance = 6;

    private const int Window = 8;

    private const double NoiseShare = 5;


    private const double JoinShare = 0.7;

    private const int Rounds = 3;

    #endregion

    #region Public Methods

    public static BackgroundModel FitBackground(IReadOnlyList<BorderSample> ring, int width, int height)
    {
        var runs = Split(ring);
        if (runs.Count == 0)
        {
            return BackgroundModel.Fit(ring, width, height);
        }

        var accepted = new HashSet<int> { runs.IndexOf(runs.MaxBy(run => run.Count)!) };
        var model = BackgroundModel.Fit(Flatten(runs, accepted), width, height);
        for (var round = 0; round < Rounds; round++)
        {
            var joined = false;
            for (var index = 0; index < runs.Count; index++)
            {
                if (!accepted.Contains(index) && Matches(model, runs[index]))
                {
                    accepted.Add(index);
                    joined = true;
                }
            }

            if (!joined)
            {
                break;
            }

            model = BackgroundModel.Fit(Flatten(runs, accepted), width, height);
        }

        model.WidenForGrain(Flatten(runs, accepted));
        return model;
    }

    #endregion

    #region Private Methods

    /// <summary>
    /// Cuts the ring into runs where the mean colour of the few samples before a place differs from the mean of the
    /// few after it by more than a jump. Means, not single samples, so grain does not cut a background into pieces.
    /// </summary>
    private static List<List<BorderSample>> Split(IReadOnlyList<BorderSample> ring)
    {
        var count = ring.Count;
        var jump = new double[count];
        for (var index = 0; index < count; index++)
        {
            jump[index] = Jump(ring, index);
        }

        var tolerance = Math.Max(JumpTolerance, NoiseShare * Grain(ring));

        List<List<BorderSample>> runs = [];
        List<BorderSample> current = [];
        for (var index = 0; index < count; index++)
        {
            if (index > 0 && Breaks(ring, jump, index, tolerance))
            {
                runs.Add(current);
                current = [];
            }

            current.Add(ring[index]);
        }

        runs.Add(current);
        if (runs.Count > 1 && !Breaks(ring, jump, 0, tolerance))
        {
            runs[0].InsertRange(0, runs[^1]);
            runs.RemoveAt(runs.Count - 1);
        }

        return runs;
    }

    /// <summary>How much the border's colour wavers from one sample to the next on its own: grain, not an edge.</summary>
    private static double Grain(IReadOnlyList<BorderSample> ring)
    {
        var steps = new double[ring.Count];
        for (var index = 0; index < ring.Count; index++)
        {
            var (before, after) = (ring[index].Lab, ring[(index + 1) % ring.Count].Lab);
            var (l, a, b) = (before.L - after.L, before.A - after.A, before.B - after.B);
            steps[index] = Math.Sqrt((l * l) + (a * a) + (b * b));
        }

        return steps.Order().ElementAt(steps.Length / 2);
    }

    private static double Jump(IReadOnlyList<BorderSample> ring, int index)
    {
        var count = ring.Count;
        (double L, double A, double B) before = (0, 0, 0);
        (double L, double A, double B) after = (0, 0, 0);
        var span = Math.Min(Window, count / 2);
        for (var step = 1; step <= span; step++)
        {
            var behind = ring[((index - step) % count + count) % count].Lab;
            var ahead = ring[(index + step - 1) % count].Lab;
            before = (before.L + behind.L, before.A + behind.A, before.B + behind.B);
            after = (after.L + ahead.L, after.A + ahead.A, after.B + ahead.B);
        }

        var (l, a, b) = (before.L - after.L, before.A - after.A, before.B - after.B);
        return span == 0 ? 0 : Math.Sqrt((l * l) + (a * a) + (b * b)) / span;
    }

    /// <summary>A break is where the windowed jump is over the tolerance and is the biggest of its neighbours.</summary>
    private static bool Breaks(IReadOnlyList<BorderSample> ring, double[] jump, int index, double tolerance)
    {
        var count = ring.Count;
        var before = ring[((index - 1) % count + count) % count];
        var after = ring[index];
        if (Math.Abs(before.X - after.X) + Math.Abs(before.Y - after.Y) > 2)
        {
            return true;
        }

        var peak = jump[index] > tolerance;
        for (var near = 1; near < Window && peak; near++)
        {
            peak &= jump[index] >= jump[((index - near) % count + count) % count]
                && jump[index] > jump[(index + near) % count];
        }

        return peak;
    }

    private static bool Matches(BackgroundModel model, List<BorderSample> run) =>
        run.Count(sample => model.Distance(sample.Lab, sample.X, sample.Y) <= model.Tolerance)
        >= run.Count * JoinShare;

    private static List<BorderSample> Flatten(List<List<BorderSample>> runs, HashSet<int> accepted) =>
        [.. accepted.Order().SelectMany(index => runs[index])];

    #endregion
}

/// <summary>
/// A smooth model of a picture's background fitted to its border: each of L, a and b is a quadratic in the pixel's
/// place, so a flat colour, a gradient and a vignette are all one background. Border pixels of the subject, where it
/// runs off the picture, are outliers the fit leaves out.
/// </summary>
internal sealed class BackgroundModel
{
    #region Private Fields

    private const double GrainReach = 2.2;

    private const double WholeSpan = 0.9;

    private const double SlopeSpan = 0.5;

    private const int Terms = 6;

    private const int QuadraticSamples = 200;

    private const int LinearSamples = 80;

    private const int Passes = 6;

    private readonly double[][] coefficients;

    private readonly int width;

    private readonly int height;

    #endregion

    #region Constructors

    private BackgroundModel(double[][] coefficients, int width, int height)
    {
        this.coefficients = coefficients;
        this.width = width;
        this.height = height;
    }

    #endregion

    #region Properties

    /// <summary>
    /// How far a pixel's colour may be from the model and still be background. It is the base tolerance, widened by
    /// twice the grain of the picture's border, so a noisy picture is not mistaken for one with a subject everywhere.
    /// </summary>
    public double Tolerance { get; set; } = PictureCutout.Tolerance;

    #endregion

    #region Public Methods

    public static BackgroundModel Fit(IReadOnlyList<BorderSample> samples, int width, int height)
    {
        var model = new BackgroundModel([[0], [0], [0]], width, height);
        var terms = TermsFor(samples, width, height);
        if (samples.Count < 1)
        {
            return model;
        }

        var start = Median(samples);
        var weights = Reweigh(samples, sample => Distance(sample.Lab, start));
        for (var pass = 0; pass < Passes; pass++)
        {
            model = new BackgroundModel(
                [Solve(samples, weights, 0, width, height, terms), Solve(samples, weights, 1, width, height, terms),
                    Solve(samples, weights, 2, width, height, terms)],
                width,
                height);
            weights = Reweigh(samples, sample => model.Distance(sample.Lab, sample.X, sample.Y));
        }

        return model;
    }

    /// <summary>
    /// Widens the tolerance to twice the typical distance of the background's own samples from the model, so grain
    /// does not read as subject. A clean picture has none, and the base tolerance stands.
    /// </summary>
    public void WidenForGrain(IReadOnlyList<BorderSample> background)
    {
        if (background.Count == 0)
        {
            return;
        }

        var typical = background.Select(sample => Distance(sample.Lab, sample.X, sample.Y)).Order()
            .ElementAt(background.Count / 2);
        Tolerance = Math.Max(PictureCutout.Tolerance, GrainReach * typical);
    }

    /// <summary>The share of the border's samples that sit within the tolerance of the model.</summary>
    public double InlierShare(IReadOnlyList<BorderSample> samples) =>
        samples.Count == 0
            ? 0
            : samples.Count(sample => Distance(sample.Lab, sample.X, sample.Y) <= Tolerance)
                / (double)samples.Count;

    public (float L, float A, float B) Lab(int x, int y)
    {
        var terms = Basis(x, y);
        return ((float)Evaluate(0, terms), (float)Evaluate(1, terms), (float)Evaluate(2, terms));
    }

    /// <summary>The model's colour at a place, as sRGB bytes.</summary>
    public (int R, int G, int B) Colour(int x, int y)
    {
        var (l, a, b) = Lab(x, y);
        return FromLab(l, a, b);
    }

    public double Distance((float L, float A, float B) colour, int x, int y) => Distance(colour, Lab(x, y));

    #endregion

    #region Fitting

    /// <summary>
    /// How many terms of the quadratic the samples can carry. A curve is only trusted where the samples go all the way
    /// round the picture, and a slope where they cross most of it, because a model fitted to one arc and used far from
    /// it can run off.
    /// </summary>
    private static int TermsFor(IReadOnlyList<BorderSample> samples, int width, int height)
    {
        if (samples.Count < 1)
        {
            return 1;
        }

        var across = (samples.Max(sample => sample.X) - samples.Min(sample => sample.X)) / (double)Math.Max(1, width - 1);
        var down = (samples.Max(sample => sample.Y) - samples.Min(sample => sample.Y)) / (double)Math.Max(1, height - 1);
        return samples.Count >= QuadraticSamples && across >= WholeSpan && down >= WholeSpan ? Terms
            : samples.Count >= LinearSamples && Math.Max(across, down) >= SlopeSpan ? 3
            : 1;
    }

    private static (float L, float A, float B) Median(IReadOnlyList<BorderSample> samples)
    {
        float Middle(Func<BorderSample, float> channel)
        {
            var ordered = samples.Select(channel).Order().ToArray();
            return ordered[ordered.Length / 2];
        }

        return (Middle(sample => sample.Lab.L), Middle(sample => sample.Lab.A), Middle(sample => sample.Lab.B));
    }

    private static double[] Reweigh(IReadOnlyList<BorderSample> samples, Func<BorderSample, double> residual)
    {
        var errors = samples.Select(residual).ToArray();
        var scale = Math.Max(2.0, 1.4826 * errors.Order().ElementAt(errors.Length / 2));
        var limit = 4.685 * scale;
        return
        [
            .. errors.Select(error =>
            {
                if (error >= limit)
                {
                    return 0.0;
                }

                var unit = error / limit;
                return (1 - (unit * unit)) * (1 - (unit * unit));
            }),
        ];
    }

    private static double[] Solve(
        IReadOnlyList<BorderSample> samples,
        double[] weights,
        int channel,
        int width,
        int height,
        int termCount)
    {
        var matrix = new double[Terms, Terms + 1];
        for (var index = 0; index < samples.Count; index++)
        {
            var sample = samples[index];
            var terms = Basis(sample.X, sample.Y, width, height);
            var value = channel switch { 0 => sample.Lab.L, 1 => sample.Lab.A, _ => sample.Lab.B };
            for (var row = 0; row < Terms; row++)
            {
                for (var column = 0; column < Terms; column++)
                {
                    matrix[row, column] += weights[index] * terms[row] * terms[column];
                }

                matrix[row, Terms] += weights[index] * terms[row] * value;
            }
        }

        for (var row = 0; row < Terms; row++)
        {
            matrix[row, row] += row < termCount ? 1e-6 : 1e6;
        }

        return GaussJordan(matrix);
    }

    private static double[] GaussJordan(double[,] matrix)
    {
        for (var column = 0; column < Terms; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < Terms; row++)
            {
                if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column]))
                {
                    pivot = row;
                }
            }

            for (var swap = 0; swap <= Terms; swap++)
            {
                (matrix[column, swap], matrix[pivot, swap]) = (matrix[pivot, swap], matrix[column, swap]);
            }

            for (var row = 0; row < Terms; row++)
            {
                if (row == column)
                {
                    continue;
                }

                var factor = matrix[row, column] / matrix[column, column];
                for (var other = column; other <= Terms; other++)
                {
                    matrix[row, other] -= factor * matrix[column, other];
                }
            }
        }

        return [.. Enumerable.Range(0, Terms).Select(row => matrix[row, Terms] / matrix[row, row])];
    }

    #endregion

    #region Model Arithmetic

    private double[] Basis(int x, int y) => Basis(x, y, width, height);

    private static double[] Basis(int x, int y, int width, int height)
    {
        var u = (2.0 * x / Math.Max(1, width - 1)) - 1;
        var v = (2.0 * y / Math.Max(1, height - 1)) - 1;
        return [1, u, v, u * u, u * v, v * v];
    }

    private double Evaluate(int channel, double[] terms)
    {
        var values = coefficients[channel];
        var sum = 0.0;
        for (var term = 0; term < Math.Min(values.Length, terms.Length); term++)
        {
            sum += values[term] * terms[term];
        }

        return sum;
    }

    private static double Distance((float L, float A, float B) left, (float L, float A, float B) right)
    {
        var l = left.L - right.L;
        var a = left.A - right.A;
        var b = left.B - right.B;
        return Math.Sqrt((l * l) + (a * a) + (b * b));
    }

    private static (int R, int G, int B) FromLab(float l, float a, float b)
    {
        var fy = (l + 16f) / 116f;
        var fx = fy + (a / 500f);
        var fz = fy - (b / 200f);
        var x = 0.95047f * Inverse(fx);
        var y = Inverse(fy);
        var z = 1.08883f * Inverse(fz);
        var r = (3.2404542f * x) - (1.5371385f * y) - (0.4985314f * z);
        var g = (-0.9692660f * x) + (1.8760108f * y) + (0.0415560f * z);
        var blue = (0.0556434f * x) - (0.2040259f * y) + (1.0572252f * z);
        return (Gamma(r), Gamma(g), Gamma(blue));
    }

    private static float Inverse(float value) =>
        value * value * value > 0.008856f ? value * value * value : (value - (16f / 116f)) / 7.787f;

    private static int Gamma(float linear)
    {
        var clamped = Math.Clamp(linear, 0f, 1f);
        var encoded = clamped <= 0.0031308f ? 12.92f * clamped : (1.055f * MathF.Pow(clamped, 1f / 2.4f)) - 0.055f;
        return (int)Math.Round(Math.Clamp(encoded, 0f, 1f) * 255f);
    }

    #endregion
}
