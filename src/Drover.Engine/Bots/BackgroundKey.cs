namespace Drover.Engine.Bots;

/// <summary>
/// Takes a flat background out of a picture, leaving only what stands in front of it. The background colour is read
/// from the picture's own border, so it does not matter which colour the model was asked for or how exactly it drew
/// it. Only pixels joined to the border are removed, so a part of the character in a similar colour stays. The edge
/// is softened and the background colour is taken back out of it, so no coloured line is left around the character.
/// </summary>
internal static class BackgroundKey
{
    #region Constants

    // A head and shoulders runs off the bottom of its picture, so part of the border is the character. The background
    // must still be most of it.
    private const double UniformShare = 0.6;

    private const int MaxDistanceFromKey = 130;

    private const double AlreadyClearShare = 0.5;

    private const byte ClearAlpha = 16;

    #endregion

    #region Public Methods

    /// <summary>
    /// True when the picture now has a clear background: one that was removed here, or one it already had. False when
    /// the border is not one flat colour, and then the picture is left exactly as it was.
    /// </summary>
    /// <remarks>
    /// <c>key</c> is the colour the picture was asked to be drawn on, chosen to be unlike the character. The border
    /// must then be near that colour, so a model that drew scenery instead is caught; the match is wide enough for
    /// an uneven fill, and pockets of the colour the character encloses are removed too. Without a key the picture
    /// is someone's own, and only a close match joined to the border is taken, because its background may be close
    /// to the character.
    /// </remarks>
    public static bool Remove(SKBitmap bitmap, SKColor? key)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        if (width < 4 || height < 4)
        {
            return false;
        }

        var pixels = bitmap.Pixels;
        var border = Border(pixels, width, height);
        if (border.Count(colour => colour.Alpha < ClearAlpha) >= border.Count * AlreadyClearShare)
        {
            return true;
        }

        var background = Median(border);
        var keyed = key is not null;
        var solid = keyed ? 80 : 28;
        var reach = keyed ? 170 : 64;
        if (key is { } asked && Distance(background, asked) > MaxDistanceFromKey)
        {
            return false;
        }

        if (border.Count(colour => Distance(colour, background) <= solid) < border.Count * UniformShare)
        {
            return false;
        }

        var removed = Flood(pixels, width, height, background, solid);
        if (keyed)
        {
            for (var index = 0; index < pixels.Length; index++)
            {
                removed[index] |= Distance(pixels[index], background) <= solid / 2;
            }
        }

        Soften(pixels, removed, width, height, background, solid, reach);
        bitmap.Pixels = pixels;
        return true;
    }

    public static int Distance(SKColor left, SKColor right)
    {
        var red = left.Red - right.Red;
        var green = left.Green - right.Green;
        var blue = left.Blue - right.Blue;
        return (int)Math.Sqrt((red * red) + (green * green) + (blue * blue));
    }

    #endregion

    #region Private Methods

    private static List<SKColor> Border(SKColor[] pixels, int width, int height)
    {
        List<SKColor> border = [];
        for (var x = 0; x < width; x++)
        {
            border.Add(pixels[x]);
            border.Add(pixels[((height - 1) * width) + x]);
        }

        for (var y = 1; y < height - 1; y++)
        {
            border.Add(pixels[y * width]);
            border.Add(pixels[(y * width) + width - 1]);
        }

        return border;
    }

    private static SKColor Median(List<SKColor> colours)
    {
        var red = colours.Select(colour => colour.Red).Order().ElementAt(colours.Count / 2);
        var green = colours.Select(colour => colour.Green).Order().ElementAt(colours.Count / 2);
        var blue = colours.Select(colour => colour.Blue).Order().ElementAt(colours.Count / 2);
        return new SKColor(red, green, blue);
    }

    private static bool[] Flood(SKColor[] pixels, int width, int height, SKColor background, int solid)
    {
        var removed = new bool[pixels.Length];
        Queue<int> open = new();

        void Visit(int index)
        {
            if (!removed[index] && Distance(pixels[index], background) <= solid)
            {
                removed[index] = true;
                open.Enqueue(index);
            }
        }

        for (var x = 0; x < width; x++)
        {
            Visit(x);
            Visit(((height - 1) * width) + x);
        }

        for (var y = 0; y < height; y++)
        {
            Visit(y * width);
            Visit((y * width) + width - 1);
        }

        while (open.TryDequeue(out var index))
        {
            var x = index % width;
            var y = index / width;
            if (x > 0)
            {
                Visit(index - 1);
            }

            if (x < width - 1)
            {
                Visit(index + 1);
            }

            if (y > 0)
            {
                Visit(index - width);
            }

            if (y < height - 1)
            {
                Visit(index + width);
            }
        }

        return removed;
    }

    private static void Soften(
        SKColor[] pixels,
        bool[] removed,
        int width,
        int height,
        SKColor background,
        int solid,
        int reach)
    {
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = (y * width) + x;
                if (removed[index])
                {
                    pixels[index] = SKColors.Transparent;
                }
                else if (TouchesRemoved(removed, width, height, x, y))
                {
                    pixels[index] = Unmix(pixels[index], background, solid, reach);
                }
            }
        }
    }

    private static bool TouchesRemoved(bool[] removed, int width, int height, int x, int y) =>
        (x > 0 && removed[(y * width) + x - 1])
        || (x < width - 1 && removed[(y * width) + x + 1])
        || (y > 0 && removed[((y - 1) * width) + x])
        || (y < height - 1 && removed[((y + 1) * width) + x]);

    // An edge pixel is the character's colour mixed with the background's. The share of character in it is its
    // opacity, and taking the background's share back out leaves the character's own colour.
    private static SKColor Unmix(SKColor colour, SKColor background, int solid, int reach)
    {
        var share = Math.Clamp((Distance(colour, background) - solid) / (double)(reach - solid), 0, 1);
        if (share >= 1)
        {
            return colour;
        }

        if (share < 0.06)
        {
            return SKColors.Transparent;
        }

        byte Own(byte mixed, byte behind) =>
            (byte)Math.Clamp((mixed - ((1 - share) * behind)) / share, 0, 255);

        return new SKColor(
            Own(colour.Red, background.Red),
            Own(colour.Green, background.Green),
            Own(colour.Blue, background.Blue),
            (byte)(share * colour.Alpha));
    }

    #endregion
}
