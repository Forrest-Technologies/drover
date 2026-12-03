namespace Drover.Native.Controls;

/// <summary>
/// A bot's character: a head in the bot's hue with a visor, built from the parts in <see cref="BotLook"/>. The
/// visor is the state: dark at rest, a slow breath when thinking, steady when writing, a bright bar sweeping across
/// when a tool runs, a pale red when failed. Each state is also said in words, in the avatar's name. An animated
/// look is drawn with nothing behind it, clipped to the square of its frame, so the cut-out head stands on the
/// surface it is on. While the sheet is read the head draws nothing new (<see cref="AvatarFace.Holding"/>), so it
/// never shows the picture the cut-out was made from and then changes to the cut-out.
/// </summary>
public sealed class Avatar : ContentControl
{
    #region Private Fields

    private const int HueSteps = 12;

    private readonly AvatarCanvas canvas = new();

    private readonly Image picture = new() { Stretch = Stretch.UniformToFill };

    private readonly Border pictureFrame = new();

    private readonly Border sheetFrame = new();

    // The whole sheet as one picture, laid on a canvas at the place of the frame shown. A canvas gives its child the
    // size it asks for, so the part of the sheet outside the frame is not cut away by the layout, which a transform on
    // a child larger than its slot was (every frame but the first was drawn blank).
    private readonly Canvas sheetStrip = new();

    private readonly Image sheetImage = new() { Stretch = Stretch.Fill };

    private string? failedImageUrl;

    private string? failedSheetUrl;

    // The addresses asked of the picture cache, so one is asked once however often the avatar is updated, and the
    // pictures that came back for them.
    private string? requestedImageUrl;

    private string? requestedSheetUrl;

    private Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap? imageBitmap;

    private Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap? sheetBitmap;

    private AvatarSheetClock? sheetClock;

    private SpriteSheetPlayer? sheetPlayer;

    private double clippedEdge;

    private int sheetColumns;

    private int sheetRows;

    #endregion

    #region Constructors

    public Avatar()
    {
        IsTabStop = false;
        Content = canvas;
        pictureFrame.Child = picture;
        Pill.Round(pictureFrame);
        sheetStrip.Children.Add(sheetImage);
        sheetFrame.Child = sheetStrip;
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

    public static readonly DependencyProperty ShapeProperty =
        Dp.Register<Avatar, AvatarShape>(nameof(Shape), AvatarShape.Square, avatar => avatar.Update());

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

    /// <summary>
    /// An uploaded picture, shown in place of the character. A bot with an animated look never shows it: set
    /// <see cref="SheetUrl"/> and <see cref="Sheet"/> first, so the picture is not asked for in the moment before the
    /// sheet is known.
    /// </summary>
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

    /// <summary>
    /// How an animated look is cut. <see cref="AvatarShape.Square"/>, the default, draws the cut-out on whatever is behind
    /// it, clipped to the square of its frame. <see cref="AvatarShape.Circle"/> sets it on a plate in a circle. A
    /// picture and the character keep their own shapes.
    /// </summary>
    public AvatarShape Shape
    {
        get => (AvatarShape)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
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

        var sources = Sources();
        if (sources.WantsSheet && SheetUrl is { } sheetAddress)
        {
            AskForSheet(sheetAddress);
            sources = Sources();
        }
        else if (sources.WantsPicture && ImageUrl is { } pictureAddress)
        {
            AskForPicture(pictureAddress);
            sources = Sources();
        }

        switch (sources.Face)
        {
            case AvatarFace.Sheet when Sheet is { } sheet:
                ShowSheet(sheet);
                break;
            case AvatarFace.Holding:
                HoldForSheet();
                break;
            case AvatarFace.Picture:
                ShowPicture();
                break;
            default:
                ShowCharacter();
                break;
        }
    }

    // What the avatar was given, and what of it is read. The sheet and the picture are read once however often this runs.
    private AvatarSources Sources() => new(
        Sheet is not null,
        SheetUrl,
        failedSheetUrl,
        sheetBitmap is not null && string.Equals(requestedSheetUrl, SheetUrl, StringComparison.Ordinal),
        ImageUrl,
        failedImageUrl,
        imageBitmap is not null && string.Equals(requestedImageUrl, ImageUrl, StringComparison.Ordinal));

    // A bot with an animated look whose sheet is still being read draws nothing new: not its picture, which is the head
    // with its backdrop, and not the character. A head already drawn from an earlier sheet stays as it was, still.
    private void HoldForSheet()
    {
        StopSheet();
        canvas.StopMoving();
        if (!ReferenceEquals(Content, sheetFrame))
        {
            Content = null;
        }
    }

    private void ShowPicture()
    {
        StopSheet();
        picture.Source = imageBitmap;
        pictureFrame.Background = Tokens.Brush(this, "DvBg2");
        var ring = BotLookState.RingToken(State);
        pictureFrame.BorderBrush = ring is null ? null : Tokens.Brush(this, ring);
        pictureFrame.BorderThickness = State is AvatarState.Rest ? new(0) : new(2);
        Content = pictureFrame;
        canvas.StopMoving();
    }

    private void ShowCharacter()
    {
        StopSheet();
        picture.Source = null;
        Content = canvas;
        canvas.Show(BotLook.From(Seed ?? BotLook.SeedFrom(BotName, Hue)), ((Hue % HueSteps) + HueSteps) % HueSteps, Size, State);
    }

    // The picture and the sheet are read through the app's client by the picture cache, never given to the image
    // control as an address. The character shows until the picture is there, and stays if it cannot be read.
    private void AskForPicture(string address)
    {
        if (string.Equals(requestedImageUrl, address, StringComparison.Ordinal))
        {
            return;
        }

        requestedImageUrl = address;
        imageBitmap = null;
        _ = LoadPicture(address);
    }

    private async Task LoadPicture(string address)
    {
        var bitmap = await AvatarPictures.Get(address);
        if (!string.Equals(requestedImageUrl, address, StringComparison.Ordinal))
        {
            return;
        }

        if (bitmap is null)
        {
            failedImageUrl = address;
            requestedImageUrl = null;
        }
        else
        {
            imageBitmap = bitmap;
        }

        Update();
    }

    private void AskForSheet(string address)
    {
        if (string.Equals(requestedSheetUrl, address, StringComparison.Ordinal))
        {
            return;
        }

        requestedSheetUrl = address;
        sheetBitmap = null;
        _ = LoadSheet(address);
    }

    private async Task LoadSheet(string address)
    {
        var bitmap = await AvatarPictures.Get(address);
        if (!string.Equals(requestedSheetUrl, address, StringComparison.Ordinal))
        {
            return;
        }

        if (bitmap is null)
        {
            failedSheetUrl = address;
            requestedSheetUrl = null;
        }
        else
        {
            sheetBitmap = bitmap;
            sheetImage.Source = bitmap;
        }

        Update();
    }

    private void ShowSheet(SpriteSheetBody sheet)
    {
        var edge = Tokens.Number($"DvAvatar{Size}");
        sheetFrame.Width = sheetFrame.Height = edge;

        // No plate and no circle: the cut-out stands on the surface behind it, and only the square of the frame shows.
        // The clip is always the frame's square, because an element clips to a rectangle only. A circle is the plate's
        // rounded edge, which holds a head that sits inside the frame.
        var circle = Shape is AvatarShape.Circle;
        sheetFrame.Background = circle ? Tokens.Brush(this, "DvBg2") : null;
        sheetFrame.CornerRadius = new(circle ? edge / 2 : 0);
        if (clippedEdge != edge)
        {
            sheetFrame.Clip = new RectangleGeometry { Rect = new Rect(0, 0, edge, edge) };
            clippedEdge = edge;
        }

        SizeSheet(sheet, edge);

        // A property change that leaves the state, the sheet's frames, the size and the motion setting as they were does
        // not start the loop over, so a redraw of the screen around the head never makes it jump. A sheet read again
        // from the server with the same frames is the same sheet.
        if (sheetPlayer is null || !sheetPlayer.Plays(sheet))
        {
            sheetPlayer = new SpriteSheetPlayer(sheet);
        }

        sheetPlayer.ShowIfChanged(State, Motion.IsReduced, Size);

        sheetClock ??= new AvatarSheetClock(Tick);
        if (sheetPlayer.Moves)
        {
            sheetClock.Start();
        }
        else
        {
            sheetClock.Stop();
        }

        ShowSheetFrame();
        Content = sheetFrame;
        canvas.StopMoving();
    }

    // The clock says how long it really was since its last tick, so a busy interface drops frames and does not slow
    // the loop down.
    private void Tick(TimeSpan elapsed)
    {
        if (sheetPlayer?.Advance(elapsed) is true)
        {
            ShowSheetFrame();
        }

        if (sheetPlayer is { Moves: false })
        {
            sheetClock?.Stop();
        }
    }

    private void SizeSheet(SpriteSheetBody sheet, double edge)
    {
        if (sheetBitmap is not { } bitmap)
        {
            return;
        }

        sheetColumns = Math.Max(1, bitmap.PixelWidth / Math.Max(1, sheet.FrameWidth));
        sheetRows = Math.Max(1, bitmap.PixelHeight / Math.Max(1, sheet.FrameHeight));
        sheetImage.Width = edge * sheetColumns;
        sheetImage.Height = edge * sheetRows;
    }

    private void ShowSheetFrame()
    {
        if (sheetPlayer?.CurrentFrame is not { } frame || sheetColumns <= 0)
        {
            return;
        }

        var edge = Tokens.Number($"DvAvatar{Size}");
        var (left, top) = SpriteSheetPlayer.SheetOrigin(frame.Frame, sheetColumns, edge);
        Canvas.SetLeft(sheetImage, left);
        Canvas.SetTop(sheetImage, top);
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
