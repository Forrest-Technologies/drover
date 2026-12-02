namespace Drover.Presentation.ViewModels;

/// <summary>The four ways to choose a bot's look, held in the draft until the editor's save.</summary>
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

    private AnimatedLookPreviewBody? preview;

    private Func<Task>? cancelMaking;

    private string? makingState;

    private string? animationProblem;

    private bool previewOpen;

    private bool startingAnimation;

    private byte[]? animationPicture;

    private Guid? animationFileId;

    #endregion

    #region Properties

    public const string Character = "character";

    public const string Picture = "picture";

    public const string Generate = "generate";

    public const string Animated = "animated";

    public string Mode { get; private set; } = Character;

    public bool IsCharacter => Mode == Character;

    public bool IsPicture => Mode == Picture;

    public bool IsGenerate => Mode == Generate;

    public bool IsAnimated => Mode == Animated;

    private bool GenerationReady => Offer is { GenerationAllowed: true, HasImageModel: true };

    /// <summary>Whether the description field and the generate button are shown.</summary>
    public bool CanGenerate => IsGenerate && GenerationReady;

    /// <summary>Whether the description field and the Describe a character button are shown.</summary>
    public bool CanDescribe => IsAnimated && GenerationReady;

    /// <summary>Whether the section says that no model in the space makes images.</summary>
    public bool MissingImageModel => (IsGenerate || IsAnimated) && Offer is { GenerationAllowed: true, HasImageModel: false };

    /// <summary>Whether the section says that the server does not allow generating pictures.</summary>
    public bool GenerationNotAllowed => (IsGenerate || IsAnimated) && Offer is { GenerationAllowed: false };

    public bool HasPicture => editor.Draft?.Avatar.FileId is not null || pending is not null;

    public bool HasAnimation => editor.Draft?.Avatar is { SheetFileId: not null, Sheet: not null };

    public SpriteSheetBody? AnimationSheet => editor.Draft?.Avatar.Sheet;

    public string? AnimationSheetAddress =>
        editor.Draft?.Avatar.SheetFileId is { } sheet ? api.FileAddress(editor.SpaceId, sheet) : null;

    public bool CanStartFromPicture => IsAnimated && HasPicture && GenerationReady && !MakingAnimation;

    public bool MakingAnimation => startingAnimation || makingState is not null;

    public string? MakingState => makingState;

    public bool PreviewOpen => previewOpen;

    public string? PreviewId => preview?.Id;

    public string? AnimationProblem => animationProblem;

    public IReadOnlyList<AnimatedLookStatePreview> AnimatedStates => preview?.States ?? [];

    public IReadOnlyList<string> MissingAnimationStates => preview?.MissingStates ?? [];

    public BotLookOffer? Offer { get; private set; }

    public IReadOnlyList<BotLookModel> ImageModels => Offer?.ImageModels ?? [];

    public BotLookModel? ImageModel { get; private set; }

    public string? MadeWith => ImageModel is { } model ? $"Made with {model.DisplayName}" : null;

    public bool CanChooseImageModel => (CanGenerate || CanDescribe) && ImageModels.Count > 1;

    public IReadOnlyList<BotLookProvider> ProvidersToAdd => MissingImageModel ? Offer?.Providers ?? [] : [];

    public string Description { get; set; } = string.Empty;

    public bool Generating { get; private set; }

    public string? Problem { get; private set; }

    public IReadOnlyList<GeneratedBotLookOption> Options { get; private set; } = [];

    public int? SelectedOption { get; private set; }

    public bool HasPendingPicture => pending is not null;

    public byte[]? PendingPicture => pending;

    public bool Dirty => HasPendingPicture;

    public string Summary => HasAnimation ? "Animated" : HasPicture ? "Picture" : "Character";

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
        _ = cancelMaking?.Invoke();
        cancelMaking = null;
        makingState = null;
        startingAnimation = false;
        animationProblem = null;
        preview = null;
        previewOpen = false;
        animationPicture = null;
        animationFileId = null;
        Mode = HasAnimation ? Animated : HasPicture ? Picture : Character;
    }

    public void ChooseMode(string mode)
    {
        if (Mode == Animated && mode != Animated)
        {
            _ = DiscardAnimation();
        }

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
        _ = DiscardAnimation();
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
        if (IsAnimated && AnimationProblem is not null)
        {
            await StartAnimation(animationPicture, animationFileId);
            return;
        }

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

    public async Task UseSelected()
    {
        if (SelectedOption is not { } selected
            || selected < 0
            || selected >= Options.Count)
        {
            return;
        }

        var picture = Convert.FromBase64String(Options[selected].Data);
        if (IsAnimated)
        {
            await StartAnimation(picture, null);
            return;
        }

        Hold(picture);
        Mode = Picture;
        editor.Notify();
    }

    /// <summary>Makes every frame for a bot picture already kept or held in the draft.</summary>
    public Task StartFromPicture() =>
        HasPicture ? StartAnimation(pending, pending is null ? editor.Draft?.Avatar.FileId : null) : Task.CompletedTask;

    /// <summary>Asks the image model for picture options from the description.</summary>
    public Task DescribeCharacter() => GenerateOptions();

    public async Task MakeAgain(string state)
    {
        if (preview is null || MakingAnimation)
        {
            return;
        }

        using var work = new CancellationTokenSource();
        cancelMaking = work.CancelAsync;
        var token = work.Token;
        makingState = state;
        animationProblem = null;
        editor.Notify();
        try
        {
            preview = await api.GenerateBotAnimationState(
                editor.SpaceId,
                editor.BotId,
                preview.Id,
                state,
                token);
        }
        catch (OperationCanceledException exception)
        {
            logger.LogDebug(exception, "Making {State} again was stopped", state);
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The frames for {State} could not be made again", state);
            animationProblem = Failures.Sentence(exception);
        }
        finally
        {
            cancelMaking = null;
            makingState = null;
            editor.Notify();
        }
    }

    public async Task StopAnimation()
    {
        if (cancelMaking is { } cancel)
        {
            await cancel();
        }

        cancelMaking = null;
        var id = preview?.Id;
        startingAnimation = false;
        makingState = null;
        animationProblem = null;
        animationPicture = null;
        animationFileId = null;
        preview = null;
        previewOpen = false;
        editor.Notify();
        if (id is not null)
        {
            await DiscardPreview(id);
        }
    }

    public async Task AcceptAnimation()
    {
        if (preview is null)
        {
            return;
        }

        try
        {
            var kept = await api.AcceptBotAnimation(editor.SpaceId, editor.BotId, preview.Id);
            editor.Edit(draft => draft.Avatar = kept.Avatar);
            preview = null;
            previewOpen = false;
            animationProblem = null;
            animationPicture = null;
            animationFileId = null;
            Mode = Animated;
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The animation could not be kept");
            animationProblem = Failures.Sentence(exception);
        }

        editor.Notify();
    }

    public async Task DiscardAnimation()
    {
        if (cancelMaking is { } cancel)
        {
            await cancel();
        }

        cancelMaking = null;
        makingState = null;
        startingAnimation = false;
        var id = preview?.Id;
        preview = null;
        previewOpen = false;
        animationProblem = null;
        animationPicture = null;
        animationFileId = null;
        editor.Notify();
        if (id is not null)
        {
            await DiscardPreview(id);
        }
    }

    public async Task RemoveAnimation()
    {
        try
        {
            await api.RemoveBotAnimation(editor.SpaceId, editor.BotId);
            editor.Edit(draft => draft.Avatar = draft.Avatar with { SheetFileId = null, Sheet = null });
            preview = null;
            previewOpen = false;
            animationProblem = null;
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The animation could not be removed");
            animationProblem = Failures.Sentence(exception);
        }

        editor.Notify();
    }

    public IReadOnlyList<SpriteFrameBody> AnimationFrames(string state) =>
        AnimationSheet is { } sheet && sheet.States.TryGetValue(BotLookStates.FallbackFor(state), out var frames)
            ? frames
            : [];

    #endregion

    #region Private Methods

    private async Task StartAnimation(byte[]? picture, Guid? fileId)
    {
        if (!GenerationReady || MakingAnimation)
        {
            return;
        }

        if (preview is { } old)
        {
            await DiscardPreview(old.Id);
        }

        preview = null;
        previewOpen = false;
        animationProblem = null;
        animationPicture = picture;
        animationFileId = fileId;
        startingAnimation = true;
        using var work = new CancellationTokenSource();
        cancelMaking = work.CancelAsync;
        var token = work.Token;
        editor.Notify();
        try
        {
            preview = await api.StartBotAnimation(
                editor.SpaceId,
                editor.BotId,
                new StartAnimatedLookRequest(
                    Description,
                    picture is null ? null : Convert.ToBase64String(picture),
                    fileId)
                {
                    ConnectionId = ImageModel?.ConnectionId,
                    Model = ImageModel?.Model,
                },
                token);
            editor.Notify();
            while (preview is { } current
                && (current.MissingStates.Count > 0 || MissingExpressionStates(current)))
            {
                var state = current.MissingStates.Count > 0 ? current.MissingStates[0] : NextState(current);
                makingState = state;
                editor.Notify();
                preview = await api.GenerateBotAnimationState(
                    editor.SpaceId,
                    editor.BotId,
                    current.Id,
                    state,
                    token);
                editor.Notify();
            }

            previewOpen = true;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogDebug(exception, "Making the animation frames was stopped");
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The animation frames could not be made");
            animationProblem = Failures.Sentence(exception);
            previewOpen = preview?.States.Count > 0;
        }
        finally
        {
            cancelMaking = null;
            startingAnimation = false;
            makingState = null;
            editor.Notify();
        }
    }

    private static bool MissingExpressionStates(AnimatedLookPreviewBody shown) =>
        BotLookStates.All.Any(candidate => shown.States.All(state => state.State != candidate));

    private static string NextState(AnimatedLookPreviewBody shown)
    {
        foreach (var candidate in BotLookStates.All)
        {
            if (shown.States.All(state => state.State != candidate))
            {
                return candidate;
            }
        }

        return BotLookStates.Rest;
    }

    private async Task DiscardPreview(string id)
    {
        try
        {
            await api.DiscardBotAnimation(editor.SpaceId, editor.BotId, id);
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(exception, "The animation preview could not be discarded");
        }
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
