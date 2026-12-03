namespace Drover.Native.Pages;

/// <summary>The bot editor's compact section for choosing a character, a picture, or generated options.</summary>
public sealed class LookSectionView : EditorPart
{
    #region Private Fields

    private readonly SegmentedControl way = new() { Label = "Look" };

    private readonly Avatar character = new() { Size = 96 };

    private readonly Avatar keptPicture = new() { Size = 96 };

    private readonly LookPicturePreview pendingPicture = new()
    {
        Width = Tokens.Number("DvAvatar96"),
        Height = Tokens.Number("DvAvatar96"),
    };

    private readonly TextBlock noPicture = Styles.Text("No picture yet", "DvTextSecondary");

    private readonly Button choose = new() { Content = "Choose a picture" };

    private readonly IconButton replace = new() { Icon = IconName.Edit, Label = "Replace picture" };

    private readonly IconButton remove = new() { Icon = IconName.Remove, Label = "Remove picture" };

    private readonly StackPanel pictureRow = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = Tokens.Number("DvSpace2"),
    };

    private readonly TextBlock notAllowed = Styles.Text(BotLookWords.GenerationNotAllowed, "DvTextSecondary");

    private readonly StackPanel missing = new() { Spacing = Tokens.Number("DvSpace1") };

    private readonly PlainButton madeWith = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Left,
        Ink = "DvText3",
        FontSize = Tokens.Number("DvText12"),
    };

    private readonly TextBlock madeWithWords = new()
    {
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
    };

    private readonly TextBlock madeWithOnly = Styles.Text(string.Empty, "DvTextCaption");

    private readonly Dialog modelChooser = new() { Title = "Choose an image model" };

    private readonly Select imageModels = new() { Label = "Model" };

    private readonly Field description = new() { Label = "Description" };

    private readonly Button generate = new() { Content = "Generate options" };

    private readonly TextBlock generating = Styles.Text("Generating options.", "DvTextSecondary");

    private readonly FlowPanel options = new() { Gap = Tokens.Number("DvSpace2") };

    private readonly Button use = new() { Content = "Use this picture", Kind = ButtonKind.Primary };

    private readonly StatusNote problem = new() { Kind = NoteKind.Danger };

    private readonly Button tryAgain = new() { Content = "Try again" };

    private readonly Dialog crop = new() { Title = "Crop the picture" };

    private readonly LookPicturePreview cropPreview = new()
    {
        Width = Tokens.Number("DvAvatar96") * 2.5,
        Height = Tokens.Number("DvAvatar96") * 2.5,
    };

    private readonly Slider zoom = new() { Minimum = 1, Maximum = 3, StepFrequency = 0.1, Value = 1 };

    private readonly Avatar animatedHead = new() { Size = 96 };

    private readonly StackPanel animationActions = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = Tokens.Number("DvSpace2"),
    };

    private readonly StackPanel animationEmpty = new() { Spacing = Tokens.Number("DvSpace2") };

    private readonly TextBlock noAnimation = Styles.Text("No animation yet", "DvTextSecondary");

    private readonly Button makeFromPicture = new() { Content = "Make from the picture" };

    private readonly Button describeCharacter = new() { Content = "Describe a character" };

    private readonly Field animationDescription = new() { Label = "Description" };

    private readonly TextBlock making = Styles.Text(string.Empty, "DvTextSecondary");

    private readonly Button stopAnimation = new() { Content = "Stop" };

    private readonly IconButton replaceAnimation = new() { Icon = IconName.Edit, Label = "Replace animation" };

    private readonly IconButton removeAnimation = new() { Icon = IconName.Remove, Label = "Remove animation" };

    private readonly StackPanel sheetInUse = new() { Spacing = Tokens.Number("DvSpace2") };

    private readonly FlowPanel stateTiles = new() { Gap = Tokens.Number("DvSpace2") };

    private readonly Disclosure states = new() { Title = "States" };

    private readonly Dialog previewDialog = new() { Title = "Check the animation" };

    private readonly FlowPanel previewTiles = new() { Gap = Tokens.Number("DvSpace2") };

    private readonly TextBlock reducedMotion = Styles.Text(
        "Motion is reduced on this device, so each state shows one frame.",
        "DvTextSecondary");

    private string? sheetKey;

    private string? previewKey;

    private byte[]? cropSource;

    private byte[]? cropped;

    #endregion

    #region Constructors

    public LookSectionView(BotEditorViewModel editor)
        : base(editor)
    {
        way.OnChanged(Quiet, Editor.LookPart.ChooseMode);
        description.OnChanged(Quiet, value =>
        {
            Editor.LookPart.Description = value;
            Editor.Notify();
        });
        animationDescription.OnChanged(Quiet, value =>
        {
            Editor.LookPart.Description = value;
            Editor.Notify();
        });
        choose.Click += (_, _) => _ = ChoosePicture();
        replace.Click += (_, _) => _ = ChoosePicture();
        remove.Click += (_, _) => Editor.LookPart.Remove();
        generate.Click += (_, _) => _ = Editor.LookPart.GenerateOptions();
        use.Click += (_, _) => _ = Editor.LookPart.UseSelected();
        describeCharacter.Click += (_, _) => _ = Editor.LookPart.DescribeCharacter();
        makeFromPicture.Click += (_, _) => _ = Editor.LookPart.StartFromPicture();
        stopAnimation.Click += (_, _) => _ = Editor.LookPart.StopAnimation();
        replaceAnimation.Click += (_, _) => _ = Editor.LookPart.StartFromPicture();
        removeAnimation.Click += (_, _) => _ = Editor.LookPart.RemoveAnimation();
        tryAgain.Click += (_, _) => _ = Editor.LookPart.TryAgain();
        zoom.ValueChanged += (_, _) => ShowCrop();
        AutomationProperties.SetName(zoom, "Zoom");
        AutomationProperties.SetName(cropPreview, $"{Editor.ShownName}'s picture");
        missing.Children.Add(Styles.Text(BotLookWords.MissingImageModel, "DvTextSecondary"));
        madeWithOnly.TextTrimming = TextTrimming.CharacterEllipsis;
        madeWithOnly.TextWrapping = TextWrapping.NoWrap;
        madeWith.Content = madeWithWords;
        madeWith.Click += (_, _) => modelChooser.Open = true;
        imageModels.OnChanged(Quiet, value =>
        {
            if (Editor.LookPart.ImageModels.FirstOrDefault(model => ModelValue(model) == value) is { } model)
            {
                Editor.LookPart.ChooseImageModel(model);
                modelChooser.Open = false;
            }
        });
        modelChooser.Body = imageModels;

        pictureRow.Children.Add(keptPicture);
        pictureRow.Children.Add(pendingPicture);
        pictureRow.Children.Add(noPicture);
        pictureRow.Children.Add(BotParts.Column("DvSpace1", replace, remove));

        animationEmpty.Children.Add(noAnimation);
        animationEmpty.Children.Add(animationDescription);
        animationEmpty.Children.Add(animationActions);
        animationActions.Children.Add(makeFromPicture);
        animationActions.Children.Add(describeCharacter);

        states.Body = stateTiles;
        sheetInUse.Children.Add(animatedHead);
        sheetInUse.Children.Add(BotParts.Column(
            "DvSpace1",
            states,
            Row("DvSpace2", replaceAnimation, removeAnimation)));
        states.MinWidth = Tokens.Number("DvTooltipWidth");

        var makingRow = Row("DvSpace2", making, stopAnimation);
        var animationPanel = BotParts.Column("DvSpace2", animationEmpty, makingRow, sheetInUse);
        previewDialog.Body = BotParts.Column("DvSpace3", previewTiles, reducedMotion);
        var previewDiscard = BotParts.Action("Discard", () => _ = Editor.LookPart.DiscardAnimation());
        var previewUse = new Button { Content = "Use this animation", Kind = ButtonKind.Primary };
        previewUse.Click += (_, _) => _ = Editor.LookPart.AcceptAnimation();
        previewDialog.Actions = Row("DvSpace2", previewDiscard, previewUse);
        previewDialog.Closed += () => _ = Editor.LookPart.DiscardAnimation();

        Parts.Add(way);
        Parts.Add(character);
        Parts.Add(pictureRow);
        Parts.Add(choose);
        Parts.Add(notAllowed);
        Parts.Add(missing);
        Parts.Add(madeWith);
        Parts.Add(madeWithOnly);
        Parts.Add(animationPanel);
        Parts.Add(description);
        Parts.Add(generate);
        Parts.Add(generating);
        Parts.Add(options);
        Parts.Add(use);
        Parts.Add(problem);
        Parts.Add(tryAgain);
        Beside(CropDialog());
        Beside(modelChooser);
        Beside(previewDialog);
    }

    #endregion

    #region Protected Methods

    protected override void Update()
    {
        var part = Editor.LookPart;
        _ = part.Load();
        way.Show(
            [
                new("character", "Character"),
                new("picture", "Picture"),
                new("generate", "Generate"),
                new(LookSectionViewModel.Animated, "Animated"),
            ],
            part.Mode);
        character.BotName = Editor.ShownName;
        character.Hue = Editor.Hue;
        character.Visibility = Shown(part.IsCharacter);

        var hasKept = Draft.Avatar.FileId is not null;
        keptPicture.BotName = Editor.ShownName;
        keptPicture.Hue = Editor.Hue;
        keptPicture.ImageUrl = Editor.PictureAddress;
        keptPicture.Visibility = Shown(part.IsPicture && hasKept && !part.HasPendingPicture);
        pendingPicture.Show(part.PendingPicture);
        AutomationProperties.SetName(pendingPicture, BotLookState.PictureName(Editor.ShownName, AvatarState.Rest));
        pendingPicture.Visibility = Shown(part.IsPicture && part.HasPendingPicture);
        noPicture.Visibility = Shown(part.IsPicture && !hasKept && !part.HasPendingPicture);
        replace.Visibility = Shown(part.IsPicture && (hasKept || part.HasPendingPicture));
        remove.Visibility = replace.Visibility;
        pictureRow.Visibility = Shown(part.IsPicture);
        choose.Visibility = Shown(part.IsPicture && !hasKept && !part.HasPendingPicture);

        notAllowed.Visibility = Shown(part.GenerationNotAllowed);
        missing.Visibility = Shown(part.MissingImageModel);
        missing.Children.Clear();
        missing.Children.Add(Styles.Text(BotLookWords.MissingImageModel, "DvTextSecondary"));
        foreach (var provider in part.ProvidersToAdd)
        {
            missing.Children.Add(new Link
            {
                Text = provider.DisplayName,
                Address = Addresses.AddModelConnection(provider.Kind),
            });
        }

        madeWithWords.Text = part.MadeWith ?? string.Empty;
        AutomationProperties.SetName(madeWith, part.MadeWith ?? "Choose an image model");
        madeWith.Visibility = Shown(part.CanChooseImageModel);
        madeWith.IsEnabled = !part.Generating && !part.MakingAnimation;
        madeWithOnly.Text = part.MadeWith ?? string.Empty;
        madeWithOnly.Visibility = Shown(
            (part.CanGenerate || part.CanDescribe) && !part.CanChooseImageModel && part.MadeWith is not null);
        // The server catalog is bounded by deployment discovery policy.
        imageModels.Options = [.. part.ImageModels.Select(model =>
            new SelectOption(ModelValue(model), $"{model.DisplayName} · {model.ConnectionName}"))];
        imageModels.Value = part.ImageModel is { } selected ? ModelValue(selected) : string.Empty;
        var canGenerate = part.CanGenerate;
        var canDescribe = part.CanDescribe;
        description.Visibility = Shown(canGenerate);
        animationDescription.Visibility = Shown(canDescribe);
        generate.Visibility = Shown(canGenerate);
        description.Show(part.Description);
        animationDescription.Show(part.Description);
        generate.IsEnabled = !part.Generating && part.Description.Trim().Length > 0;
        describeCharacter.IsEnabled = !part.Generating && part.Description.Trim().Length > 0;
        generating.Visibility = Shown((part.IsGenerate || part.IsAnimated) && part.Generating);
        options.Visibility = Shown((part.IsGenerate || part.IsAnimated) && part.Options.Count > 0 && !part.Generating);
        ShowOptions();
        use.Visibility = Shown((part.IsGenerate || part.IsAnimated) && part.SelectedOption is not null && !part.Generating);

        animationEmpty.Visibility = Shown(
            part.IsAnimated && !part.HasAnimation && !part.MakingAnimation && !part.PreviewOpen);
        makeFromPicture.Visibility = Shown(part.CanStartFromPicture);
        describeCharacter.Visibility = Shown(canDescribe);
        making.Text = part.MakingState is { } makingState ? $"Drawing the frames for {makingState}." : "Drawing the frames.";
        making.Visibility = stopAnimation.Visibility = Shown(part.MakingAnimation);
        animatedHead.BotName = Editor.ShownName;
        animatedHead.Hue = Editor.Hue;
        animatedHead.Sheet = part.AnimationSheet;
        animatedHead.SheetUrl = part.AnimationSheetAddress;
        animatedHead.State = AvatarState.Rest;
        animatedHead.Visibility = Shown(part.HasAnimation);
        replaceAnimation.Visibility = Shown(part.HasPicture);
        sheetInUse.Visibility = Shown(part.IsAnimated && part.HasAnimation && !part.MakingAnimation && !part.PreviewOpen);
        ShowSheetTiles();

        previewDialog.Open = part.PreviewOpen;
        reducedMotion.Visibility = Shown(Motion.IsReduced);
        ShowPreviewTiles();

        problem.Show(part.IsAnimated ? part.AnimationProblem : part.Problem);
        tryAgain.Visibility = Shown(
            ((part.IsGenerate && part.Problem is not null) || (part.IsAnimated && part.AnimationProblem is not null))
            && !part.Generating && !part.MakingAnimation);
    }

    #endregion

    #region Private Methods

    private async Task ChoosePicture()
    {
        var part = Editor.LookPart;
        if (part.Offer is not { } offer)
        {
            await part.Load();
            offer = part.Offer;
        }

        var picked = await PickedFiles.ChoosePicture();
        if (picked is null)
        {
            return;
        }

        var maxBytes = checked((int)(offer?.MaxFileBytes ?? 25 * 1024 * 1024));
        if (picked.Size > maxBytes)
        {
            part.Fail(FileWords.TooLarge(picked.Size, maxBytes));
            return;
        }

        await using var stream = await picked.OpenRead(maxBytes, CancellationToken.None);
        var source = await PastedPicture.Read(stream, picked.Size, maxBytes, CancellationToken.None);
        if (source is null)
        {
            part.Fail(FileWords.TooLarge(null, maxBytes));
            return;
        }

        cropSource = source;
        zoom.Value = 1;
        ShowCrop();
        crop.Open = cropped is not null;
        if (cropped is null)
        {
            part.Fail("Choose a PNG, JPEG, or WebP picture that can be read.");
        }
    }

    private Dialog CropDialog()
    {
        crop.Body = BotParts.Column(
            "DvSpace3",
            cropPreview,
            BotParts.Column("DvSpace1", Styles.Text("Zoom", "DvTextLabel"), zoom));
        var useCrop = new Button { Content = "Use picture", Kind = ButtonKind.Primary };
        useCrop.Click += (_, _) =>
        {
            if (cropped is { } picture)
            {
                Editor.LookPart.Hold(picture);
                crop.Open = false;
            }
        };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Tokens.Number("DvSpace2"),
        };
        actions.Children.Add(BotParts.Action("Cancel", () => crop.Open = false));
        actions.Children.Add(useCrop);
        crop.Actions = actions;
        return crop;
    }

    private void ShowCrop()
    {
        cropped = cropSource is { } source ? BotPictureCrop.Png(source, zoom.Value) : null;
        cropPreview.Show(cropped);
    }

    private void ShowSheetTiles()
    {
        var part = Editor.LookPart;
        var key = $"{part.AnimationSheetAddress}|{string.Join(',', BotLookStates.Run.Select(state => part.AnimationFrames(state).Count))}";
        if (string.Equals(key, sheetKey, StringComparison.Ordinal))
        {
            return;
        }

        sheetKey = key;
        stateTiles.Children.Clear();
        if (!part.HasAnimation)
        {
            return;
        }

        foreach (var name in BotLookStates.Run)
        {
            var frames = part.AnimationFrames(name);
            var head = new Avatar
            {
                Size = 96,
                BotName = Editor.ShownName,
                Hue = Editor.Hue,
                State = Enum.Parse<AvatarState>(name),
                Sheet = part.AnimationSheet,
                SheetUrl = part.AnimationSheetAddress,
            };
            AutomationProperties.SetName(head, $"{name}, {BotLookState.FramesName(frames.Count)}");
            var again = new IconButton { Icon = IconName.Play, Label = "Play again" };
            again.Click += (_, _) => head.Replay();
            stateTiles.Children.Add(BotParts.Column("DvSpace1", head, Styles.Text(name, "DvTextCaption"), again));
        }
    }

    private void ShowPreviewTiles()
    {
        var part = Editor.LookPart;
        var key = string.Join('|', part.AnimatedStates.Select(state =>
            $"{state.State}:{state.Frames.Count}:{string.Join(',', state.Frames.Select(frame => frame.Data.GetHashCode()))}:{state.Note}"));
        if (string.Equals(key, previewKey, StringComparison.Ordinal))
        {
            return;
        }

        previewKey = key;
        previewTiles.Children.Clear();
        if (part.AnimatedStates.Count == 0)
        {
            previewTiles.Children.Add(Styles.Text(
                part.MakingState is { } making ? $"Drawing the frames for {making}." : "Drawing the frames.",
                "DvTextSecondary"));
            return;
        }

        foreach (var state in part.AnimatedStates)
        {
            previewTiles.Children.Add(new AnimatedStateTile(state));
        }

        foreach (var missing in part.MissingAnimationStates)
        {
            previewTiles.Children.Add(Styles.Text($"Drawing the frames for {missing}.", "DvTextSecondary"));
        }
    }

    private void ShowOptions()
    {
        var part = Editor.LookPart;
        options.Children.Clear();
        for (var index = 0; index < part.Options.Count; index++)
        {
            var current = index;
            var option = new Button
            {
                Content = new LookPicturePreview
                {
                    Width = Tokens.Number("DvAvatar96") + Tokens.Number("DvSpace4"),
                    Height = Tokens.Number("DvAvatar96") + Tokens.Number("DvSpace4"),
                }.Showing(Convert.FromBase64String(part.Options[index].Data)),
                Kind = ButtonKind.Quiet,
            };
            AutomationProperties.SetName(option, $"Option {index + 1} of {part.Options.Count}");
            option.Click += (_, _) => part.Select(current);
            options.Children.Add(option);
        }
    }

    private static string ModelValue(BotLookModel model) => $"{model.ConnectionId}/{model.Model}";

    private static StackPanel Row(string gap, params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.Number(gap) };
        foreach (var child in children)
        {
            row.Children.Add(child);
        }

        return row;
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    #endregion
}

/// <summary>
/// One state of an animation preview. It plays the state's frames with the player and the timing the bot's head uses:
/// the state's own frame time, Idle holding its last frame, Rest its one frame, and the rest looping.
/// </summary>
internal sealed class AnimatedStateTile : StackPanel
{
    #region Private Fields

    private readonly IReadOnlyList<SKBitmap> frames;

    private readonly LookPicturePreview preview = new()
    {
        Width = Tokens.Number("DvAvatar96"),
        Height = Tokens.Number("DvAvatar96"),
    };

    private readonly AvatarSheetClock clock;

    private readonly SpriteSheetPlayer player;

    private readonly AvatarState state;

    #endregion

    #region Constructors

    public AnimatedStateTile(AnimatedLookStatePreview made)
    {
        Orientation = Orientation.Vertical;
        Spacing = Tokens.Number("DvSpace1");
        frames = [.. made.Frames.Select(frame => SKBitmap.Decode(Convert.FromBase64String(frame.Data))).OfType<SKBitmap>()];
        state = Enum.Parse<AvatarState>(made.State);
        player = new SpriteSheetPlayer(made.ToSheet());
        clock = new AvatarSheetClock(Next);
        AutomationProperties.SetName(this, $"{made.State}, {BotLookState.FramesName(frames.Count)}");
        Children.Add(preview);
        Children.Add(Styles.Text(made.State, "DvTextCaption"));
        if (made.Note is { } note)
        {
            Children.Add(Styles.Text(note, "DvTextSecondary"));
        }

        var again = new IconButton { Icon = IconName.Play, Label = "Play again" };
        again.Click += (_, _) => Restart();
        Children.Add(again);
        Unloaded += (_, _) => clock.Stop();
        Restart();
    }

    #endregion

    #region Private Methods

    private void Restart()
    {
        if (frames.Count == 0)
        {
            return;
        }

        player.Show(state, Motion.IsReduced, (int)Tokens.Number("DvAvatar96"));
        Draw();
        if (player.Moves)
        {
            clock.Start();
        }
        else
        {
            clock.Stop();
        }
    }

    private void Next(TimeSpan elapsed)
    {
        if (player.Advance(elapsed))
        {
            Draw();
        }

        if (!player.Moves)
        {
            clock.Stop();
        }
    }

    private void Draw()
    {
        if (player.CurrentFrame is { } frame && frame.Frame < frames.Count)
        {
            preview.Show(frames[frame.Frame]);
        }
    }

    #endregion
}

internal sealed class LookPicturePreview : SKCanvasElement
{
    #region Private Fields

    private static readonly SKSamplingOptions sampling = new(SKCubicResampler.Mitchell);

    private SKBitmap? bitmap;

    // A picture decoded here is disposed with it. One a tile lent for its frames is the tile's.
    private bool owns;

    #endregion

    #region Public Methods

    public void Show(byte[]? bytes)
    {
        Release();
        bitmap = bytes is null ? null : SKBitmap.Decode(bytes);
        owns = bitmap is not null;
        Invalidate();
    }

    /// <summary>Draws a bitmap that stays the caller's, as each frame of a tile that plays its frames in turn.</summary>
    public void Show(SKBitmap? lent)
    {
        Release();
        bitmap = lent;
        owns = false;
        Invalidate();
    }

    public LookPicturePreview Showing(byte[] bytes)
    {
        Show(bytes);
        return this;
    }

    #endregion

    #region Drawing

    protected override void RenderOverride(SKCanvas canvas, Size area)
    {
        if (bitmap is not { } image)
        {
            return;
        }

        var destination = new SKRect(0, 0, (float)area.Width, (float)area.Height);
        canvas.DrawBitmap(image, destination, sampling);
    }

    #endregion

    #region Private Methods

    private void Release()
    {
        if (owns)
        {
            bitmap?.Dispose();
        }
    }

    #endregion
}
