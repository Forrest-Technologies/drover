namespace Drover.Native.Controls;

/// <summary>
/// A bot's character: a head in the bot's hue with a visor, built from the parts in <see cref="BotLook"/>. The
/// visor is the state: dark at rest, a slow breath when thinking, steady when writing, a bright bar sweeping across
/// when a tool runs, a pale red when failed. Each state is also said in words, in the avatar's name.
/// </summary>
public sealed class Avatar : ContentControl
{
    #region Private Fields

    private const int HueSteps = 12;

    private readonly AvatarCanvas canvas = new();

    private readonly Image picture = new() { Stretch = Stretch.UniformToFill };

    private readonly Border pictureFrame = new();

    private readonly Border sheetFrame = new();

    // The sheet is many frames wide and tall, and the frame shows one of them. A canvas lets it keep its whole size:
    // a child larger than its place in any other panel is clipped to that place, and the clip moves with the sheet,
    // so every frame but the first would be drawn empty.
    private readonly Canvas sheetArea = new();

    private readonly Image sheetImage = new() { Stretch = Stretch.Fill };

    private readonly TranslateTransform sheetShift = new();

    private string? failedImageUrl;

    private string? failedSheetUrl;

    private string? loadedSheetUrl;

    private string? loadedImageUrl;

    private string? readingImageUrl;

    private string? readingSheetUrl;

    private AvatarSheetClock? sheetClock;

    private SpriteSheetPlayer? sheetPlayer;

    private int sheetColumns;

    private int sheetRows;

    private bool sheetCutOut;

    private bool pictureCutOut;

    #endregion

    #region Constructors

    public Avatar()
    {
        IsTabStop = false;
        Content = canvas;
        pictureFrame.Child = picture;
        Pill.Round(pictureFrame);
        sheetArea.Children.Add(sheetImage);
        sheetFrame.Child = sheetArea;
        sheetFrame.Clip = new RectangleGeometry { Rect = new Rect(0, 0, Tokens.Number("DvAvatar32"), Tokens.Number("DvAvatar32")) };
        sheetImage.RenderTransform = sheetShift;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Loaded += (_, _) => Update();
        Unloaded += (_, _) =>
        {
            canvas.StopMoving();
            StopSheet();
        };
        ActualThemeChanged += (_, _) => Update();
        Update();
    }

    #endregion

    #region Properties

    public static readonly DependencyProperty BotNameProperty = Dp.Register<Avatar, string>(nameof(BotName), string.Empty, avatar => avatar.Update());

    public static readonly DependencyProperty HueProperty = Dp.Register<Avatar, int>(nameof(Hue), 0, avatar => avatar.Update());

    public static readonly DependencyProperty SeedProperty = Dp.Register<Avatar, uint?>(nameof(Seed), null, avatar => avatar.Update());

    public static readonly DependencyProperty SizeProperty = Dp.Register<Avatar, int>(nameof(Size), 32, avatar => avatar.Update());

    public static readonly DependencyProperty ImageUrlProperty = Dp.Register<Avatar, string?>(nameof(ImageUrl), null, avatar => avatar.Update());

    public static readonly DependencyProperty SheetUrlProperty = Dp.Register<Avatar, string?>(nameof(SheetUrl), null, avatar => avatar.Update());

    public static readonly DependencyProperty SheetProperty = Dp.Register<Avatar, SpriteSheetBody?>(nameof(Sheet), null, avatar => avatar.Update());

    public static readonly DependencyProperty StateProperty =
        Dp.Register<Avatar, AvatarState>(nameof(State), AvatarState.Rest, avatar => avatar.Update());

    /// <summary>The bot's name. It is the avatar's accessible name. Named so because every element already has a <c>Name</c>.</summary>
    public string BotName
    {
        get => (string)GetValue(BotNameProperty);
        set => SetValue(BotNameProperty, value);
    }

    /// <summary>The identity hue, one of twelve fixed steps. Any number is folded into range. The head carries it.</summary>
    public int Hue
    {
        get => (int)GetValue(HueProperty);
        set => SetValue(HueProperty, value);
    }

    /// <summary>What picks the character's parts. The same seed always gives the same character.</summary>
    public uint? Seed
    {
        get => (uint?)GetValue(SeedProperty);
        set => SetValue(SeedProperty, value);
    }

    /// <summary>The edge length in pixels: 20, 24, 32, 48, or 96.</summary>
    public int Size
    {
        get => (int)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>An uploaded picture, shown in place of the character.</summary>
    public string? ImageUrl
    {
        get => (string?)GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    /// <summary>The animated sheet as a picture: the frames of every state of the bot's look.</summary>
    public string? SheetUrl
    {
        get => (string?)GetValue(SheetUrlProperty);
        set => SetValue(SheetUrlProperty, value);
    }

    /// <summary>The frame size and timing of the sheet at <see cref="SheetUrl"/>.</summary>
    public SpriteSheetBody? Sheet
    {
        get => (SpriteSheetBody?)GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    public AvatarState State
    {
        get => (AvatarState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    #endregion

    #region Public Methods

    /// <summary>Starts the state's loop again from its first frame, as a preview tile's Play again does.</summary>
    public void Replay()
    {
        if (Sheet is not null && sheetPlayer is not null)
        {
            sheetPlayer.Show(State, Motion.IsReduced, Size);
            ShowSheetFrame();
            if (sheetPlayer.Moves)
            {
                sheetClock?.Start();
            }
            else
            {
                sheetClock?.Stop();
            }
        }
    }

    #endregion

    #region Overrides

    protected override AutomationPeer OnCreateAutomationPeer() => new RolePeer(this, AutomationControlType.Image);

    #endregion

    #region Private Methods

    private void Update()
    {
        Width = Height = Tokens.Number($"DvAvatar{Size}");
        AutomationProperties.SetName(this, AccessibleName());

        if (Sheet is { } sheet
            && BotLookState.CanShowSheet(SheetUrl, failedSheetUrl)
            && SheetUrl is { } sheetAddress)
        {
            ShowSheet(sheet, sheetAddress);
            return;
        }

        StopSheet();
        if (BotLookState.CanShowPicture(ImageUrl, failedImageUrl) && ImageUrl is { } address)
        {
            ShowPicture(address);
            pictureFrame.Background = pictureCutOut ? null : Tokens.Brush(this, "DvBg2");
            var ring = BotLookState.RingToken(State);
            pictureFrame.BorderBrush = ring is null ? null : Tokens.Brush(this, ring);
            pictureFrame.BorderThickness = State is AvatarState.Rest ? new(0) : new(2);
            Content = pictureFrame;
            canvas.StopMoving();
            return;
        }

        picture.Source = null;
        loadedImageUrl = null;
        Content = canvas;
        canvas.Show(BotLook.From(Seed ?? BotLook.SeedFrom(BotName, Hue)), ((Hue % HueSteps) + HueSteps) % HueSteps, Size, State);
    }

    private void ShowSheet(SpriteSheetBody sheet, string address)
    {
        if (!string.Equals(SheetUrl, loadedSheetUrl, StringComparison.Ordinal))
        {
            sheetColumns = 0;
            sheetRows = 0;
            loadedSheetUrl = null;
            sheetImage.Source = null;
            if (AvatarPictures.Find(address) is { } read)
            {
                loadedSheetUrl = address;
                sheetImage.Source = read.Source;
                sheetCutOut = read.CutOut;
            }
            else if (!string.Equals(readingSheetUrl, address, StringComparison.Ordinal))
            {
                readingSheetUrl = address;
                Read(address, sheet: true);
            }
        }

        // A cut-out head stands on whatever is behind it. A sheet with a background is a disc, as a picture is.
        sheetFrame.Width = sheetFrame.Height = Tokens.Number($"DvAvatar{Size}");
        sheetFrame.Background = sheetCutOut ? null : Tokens.Brush(this, "DvBg2");
        sheetFrame.CornerRadius = new(sheetCutOut ? 0 : Tokens.Number($"DvAvatar{Size}") / 2);
        sheetFrame.Clip = new RectangleGeometry { Rect = new Rect(0, 0, Tokens.Number($"DvAvatar{Size}"), Tokens.Number($"DvAvatar{Size}")) };
        SizeSheet();
        sheetPlayer = new SpriteSheetPlayer(sheet);
        sheetPlayer.Show(State, Motion.IsReduced, Size);
        sheetClock ??= new AvatarSheetClock(() =>
        {
            if (sheetPlayer?.Advance(AvatarSheetClock.Frame) is true)
            {
                ShowSheetFrame();
            }

            if (sheetPlayer is { Moves: false })
            {
                sheetClock?.Stop();
            }
        });
        if (sheetPlayer.Moves)
        {
            sheetClock?.Start();
        }
        else
        {
            sheetClock?.Stop();
        }

        ShowSheetFrame();
        Content = sheetFrame;
        canvas.StopMoving();
    }

    // The frame stays empty for the moment a picture is first read; a picture read before is shown at once.
    private void ShowPicture(string address)
    {
        if (string.Equals(loadedImageUrl, address, StringComparison.Ordinal))
        {
            return;
        }

        picture.Source = null;
        loadedImageUrl = null;
        if (AvatarPictures.Find(address) is { } read)
        {
            loadedImageUrl = address;
            picture.Source = read.Source;
            pictureCutOut = read.CutOut;
        }
        else if (!string.Equals(readingImageUrl, address, StringComparison.Ordinal))
        {
            readingImageUrl = address;
            Read(address, sheet: false);
        }
    }

    // A picture that cannot be read leaves the character, as a picture that fails to load always has.
    private async void Read(string address, bool sheet)
    {
        var read = await AvatarPictures.Read(address);
        if (sheet)
        {
            readingSheetUrl = null;
            failedSheetUrl = read is null && string.Equals(SheetUrl, address, StringComparison.Ordinal) ? address : failedSheetUrl;
        }
        else
        {
            readingImageUrl = null;
            failedImageUrl = read is null && string.Equals(ImageUrl, address, StringComparison.Ordinal) ? address : failedImageUrl;
        }

        Update();
    }

    private void SizeSheet()
    {
        if (Sheet is not { } sheet || sheetImage.Source is not Microsoft.UI.Xaml.Media.Imaging.BitmapSource image)
        {
            return;
        }

        sheetColumns = Math.Max(1, image.PixelWidth / Math.Max(1, sheet.FrameWidth));
        sheetRows = Math.Max(1, image.PixelHeight / Math.Max(1, sheet.FrameHeight));
        sheetImage.Width = Tokens.Number($"DvAvatar{Size}") * sheetColumns;
        sheetImage.Height = Tokens.Number($"DvAvatar{Size}") * sheetRows;
        ShowSheetFrame();
    }

    private void ShowSheetFrame()
    {
        if (sheetPlayer?.CurrentFrame is not { } frame || sheetColumns <= 0)
        {
            return;
        }

        var edge = Tokens.Number($"DvAvatar{Size}");
        sheetShift.X = -(frame.Frame % sheetColumns) * edge;
        sheetShift.Y = -(frame.Frame / sheetColumns) * edge;
    }

    private void StopSheet()
    {
        sheetClock?.Stop();
    }

    private string AccessibleName() => Sheet is not null && BotLookState.CanShowSheet(SheetUrl, failedSheetUrl)
        ? BotLookState.SheetName(BotName, State)
        : BotLookState.CanShowPicture(ImageUrl, failedImageUrl)
            ? BotLookState.PictureName(BotName, State)
            : BotLookState.CharacterName(BotName, State);

    #endregion
}
