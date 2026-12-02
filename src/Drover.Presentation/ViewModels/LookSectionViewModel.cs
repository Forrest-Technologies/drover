namespace Drover.Presentation.ViewModels;

/// <summary>The three ways to choose a bot's look, held in the draft until the editor's save.</summary>
public sealed class LookSectionViewModel(
    BotEditorViewModel editor,
    DroverApi api,
    ILogger<BotEditorViewModel> logger)
{
    #region Private Fields

    private Guid? uploaded;

    private byte[]? pending;

    private byte[]? uploadedBytes;

    private BotAvatarBody? avatarBeforeUpload;

    private bool loaded;

    #endregion

    #region Properties

    public const string Character = "character";

    public const string Picture = "picture";

    public const string Generate = "generate";

    public string Mode { get; private set; } = Character;

    public bool IsCharacter => Mode == Character;

    public bool IsPicture => Mode == Picture;

    public bool IsGenerate => Mode == Generate;

    /// <summary>Whether the description field and the generate button are shown.</summary>
    public bool CanGenerate => IsGenerate && Offer is { GenerationAllowed: true, HasImageModel: true };

    /// <summary>Whether the section says that no model in the space makes images.</summary>
    public bool MissingImageModel => IsGenerate && Offer is { GenerationAllowed: true, HasImageModel: false };

    /// <summary>Whether the section says that the server does not allow generating pictures.</summary>
    public bool GenerationNotAllowed => IsGenerate && Offer is { GenerationAllowed: false };

    public BotLookOffer? Offer { get; private set; }

    public IReadOnlyList<BotLookModel> ImageModels => Offer?.ImageModels ?? [];

    public BotLookModel? ImageModel { get; private set; }

    public string? MadeWith => ImageModel is { } model ? $"Made with {model.DisplayName}" : null;

    public bool CanChooseImageModel => CanGenerate && ImageModels.Count > 1;

    public IReadOnlyList<BotLookProvider> ProvidersToAdd => MissingImageModel ? Offer?.Providers ?? [] : [];

    public string Description { get; set; } = string.Empty;

    public bool Generating { get; private set; }

    public string? Problem { get; private set; }

    public IReadOnlyList<GeneratedBotLookOption> Options { get; private set; } = [];

    public int? SelectedOption { get; private set; }

    public bool HasPendingPicture => pending is not null;

    public byte[]? PendingPicture => pending;

    public bool Dirty => HasPendingPicture;

    public string Summary => editor.Draft?.Avatar.FileId is not null || pending is not null ? "Picture" : "Character";

    #endregion

    #region Public Methods

    public async Task Load()
    {
        if (loaded || editor.IsNew)
        {
            return;
        }

        loaded = true;
        try
        {
            Offer = await api.GetBotLookOptions(editor.SpaceId, editor.BotId);
            ImageModel = ImageModels.Count > 0 ? ImageModels[0] : null;
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The bot look options could not be loaded");
            Problem = Failures.Sentence(exception, "Check that the server is running.");
        }

        editor.Notify();
    }

    public void ChooseImageModel(BotLookModel model)
    {
        if (ImageModels.Contains(model) && !Generating)
        {
            ImageModel = model;
            editor.Notify();
        }
    }

    public void Reset()
    {
        pending = null;
        uploaded = null;
        uploadedBytes = null;
        avatarBeforeUpload = null;
        loaded = false;
        Offer = null;
        ImageModel = null;
        Options = [];
        SelectedOption = null;
        Problem = null;
        Mode = editor.Draft?.Avatar.FileId is null ? Character : Picture;
    }

    public void ChooseMode(string mode)
    {
        Mode = mode;
        if (mode == Character)
        {
            pending = null;
            SelectedOption = null;
            editor.Edit(draft => draft.Avatar = new BotAvatarBody(null, null));
        }
        else
        {
            editor.Notify();
        }
    }

    public void Hold(byte[] picture)
    {
        pending = picture;
        SelectedOption = null;
        Problem = null;
        editor.Notify();
    }

    public void Remove()
    {
        pending = null;
        SelectedOption = null;
        editor.Edit(draft => draft.Avatar = new BotAvatarBody(null, null));
    }

    public void Fail(string sentence)
    {
        Problem = sentence;
        editor.Notify();
    }

    public async Task GenerateOptions()
    {
        if (Generating)
        {
            return;
        }

        Generating = true;
        Problem = null;
        Options = [];
        SelectedOption = null;
        editor.Notify();
        try
        {
            var count = Offer?.MaxOptions >= 4 ? 4 : Offer?.MaxOptions ?? 4;
            var generated = await api.GenerateBotLookOptions(
                editor.SpaceId,
                editor.BotId,
                new GenerateBotLookRequest(Description, count)
                {
                    ConnectionId = ImageModel?.ConnectionId,
                    Model = ImageModel?.Model,
                });
            Options = generated.Options;
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The bot look options could not be generated");
            Problem = Failures.Sentence(exception);
        }
        finally
        {
            Generating = false;
            editor.Notify();
        }
    }

    public async Task TryAgain()
    {
        if (Offer is null)
        {
            loaded = false;
            await Load();
            return;
        }

        await GenerateOptions();
    }

    public void Select(int index)
    {
        SelectedOption = index;
        editor.Notify();
    }

    public void UseSelected()
    {
        if (SelectedOption is not { } selected
            || selected < 0
            || selected >= Options.Count)
        {
            return;
        }

        Hold(Convert.FromBase64String(Options[selected].Data));
        Mode = Picture;
        editor.Notify();
    }

    public async Task PrepareSave()
    {
        if (pending is not { } bytes)
        {
            return;
        }

        await using var content = new MemoryStream(bytes, writable: false);
        var file = await api.UploadBotPicture(
            editor.SpaceId,
            editor.BotId,
            "bot-picture.png",
            content,
            bytes.Length);
        avatarBeforeUpload = editor.Draft!.Avatar;
        uploaded = file.Id;
        uploadedBytes = bytes;
        editor.Draft!.Avatar = new BotAvatarBody(null, file.Id);
        pending = null;
    }

    public void Keep()
    {
        uploaded = null;
        uploadedBytes = null;
        avatarBeforeUpload = null;
    }

    public async Task RollBack()
    {
        if (uploaded is { } fileId)
        {
            await api.RemoveUnkeptBotPicture(editor.SpaceId, editor.BotId, fileId);
            pending = uploadedBytes;
            editor.Draft!.Avatar = avatarBeforeUpload ?? editor.Draft.Avatar;
            uploaded = null;
            uploadedBytes = null;
            avatarBeforeUpload = null;
        }
    }

    #endregion
}
