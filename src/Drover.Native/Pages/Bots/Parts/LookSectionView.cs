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
        choose.Click += (_, _) => _ = ChoosePicture();
        replace.Click += (_, _) => _ = ChoosePicture();
        remove.Click += (_, _) => Editor.LookPart.Remove();
        generate.Click += (_, _) => _ = Editor.LookPart.GenerateOptions();
        use.Click += (_, _) => Editor.LookPart.UseSelected();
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

        Parts.Add(way);
        Parts.Add(character);
        Parts.Add(pictureRow);
        Parts.Add(choose);
        Parts.Add(notAllowed);
        Parts.Add(missing);
        Parts.Add(madeWith);
        Parts.Add(madeWithOnly);
        Parts.Add(description);
        Parts.Add(generate);
        Parts.Add(generating);
        Parts.Add(options);
        Parts.Add(use);
        Parts.Add(problem);
        Parts.Add(tryAgain);
        Beside(CropDialog());
        Beside(modelChooser);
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
        madeWith.IsEnabled = !part.Generating;
        madeWithOnly.Text = part.MadeWith ?? string.Empty;
        madeWithOnly.Visibility = Shown(part.CanGenerate && !part.CanChooseImageModel && part.MadeWith is not null);
        // The server catalog is bounded by deployment discovery policy.
        imageModels.Options = [.. part.ImageModels.Select(model =>
            new SelectOption(ModelValue(model), $"{model.DisplayName} · {model.ConnectionName}"))];
        imageModels.Value = part.ImageModel is { } selected ? ModelValue(selected) : string.Empty;
        var canGenerate = part.CanGenerate;
        description.Visibility = generate.Visibility = Shown(canGenerate);
        description.Show(part.Description);
        generate.IsEnabled = !part.Generating && part.Description.Trim().Length > 0;
        generating.Visibility = Shown(part.IsGenerate && part.Generating);
        options.Visibility = Shown(part.IsGenerate && part.Options.Count > 0 && !part.Generating);
        ShowOptions();
        use.Visibility = Shown(part.IsGenerate && part.SelectedOption is not null && !part.Generating);
        problem.Show(part.Problem);
        tryAgain.Visibility = Shown(
            part.IsGenerate && part.Problem is not null && !part.Generating);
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

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    #endregion
}

internal sealed class LookPicturePreview : SKCanvasElement
{
    #region Private Fields

    private static readonly SKSamplingOptions sampling = new(SKCubicResampler.Mitchell);

    private SKBitmap? bitmap;

    #endregion

    #region Public Methods

    public void Show(byte[]? bytes)
    {
        bitmap?.Dispose();
        bitmap = bytes is null ? null : SKBitmap.Decode(bytes);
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
}
