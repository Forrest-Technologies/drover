namespace Drover.Presentation.ViewModels;

/// <summary>The space's phone connection: which provider calls, whether its key is stored, and what the last test said.</summary>
public sealed class PhoneConnectionViewModel(DroverApi api, SessionState session, ILogger<PhoneConnectionViewModel> logger)
{
    #region Private Fields

    private Guid? loadedSpace;

    #endregion

    #region Properties

    public PhoneConnectionViewResponse? State { get; private set; }

    public PhoneConnectionResponse? Connection => State?.Connection;

    public bool PhoneCallsAllowed => State?.PhoneCallsAllowed is true;

    public IReadOnlyList<PhoneConnectionKindResponse> Kinds => State?.Kinds ?? [];

    public PhoneConnectionKindResponse? Provider => Kinds.FirstOrDefault(kind => kind.Kind == Kind);

    public string Kind { get; private set; } = string.Empty;

    public bool CanEdit => State is not null && loadedSpace is not null
        && session.Space is { Role: "owner" or "admin" } space && space.Id == loadedSpace
        && PhoneCallsAllowed;

    public bool CanConfigure => CanEdit && Connection is null && Kinds.Count > 0;

    public bool CanTest => CanEdit && Connection is not null;

    public bool CanReplaceKey => CanEdit && Connection is not null;

    public string? KeyHint => Provider?.KeyHint;

    public string Key { get; set; } = string.Empty;

    public string NewKey { get; set; } = string.Empty;

    public bool Editing { get; private set; }

    public bool Replacing { get; private set; }

    public bool ConfirmingDisconnect { get; private set; }

    public bool Busy { get; private set; }

    public string? BusyWords { get; private set; }

    public string? LoadProblem { get; private set; }

    public string? Problem { get; private set; }

    public string? TestMessage { get; private set; }

    #endregion

    #region Public Methods

    public async Task Load()
    {
        if (session.Space is not { } space || Busy)
        {
            return;
        }

        loadedSpace = space.Id;
        State = null;
        LoadProblem = null;
        try
        {
            var state = await api.GetPhoneConnection(space.Id);
            if (session.Space?.Id == space.Id && loadedSpace == space.Id)
            {
                State = state;
                Kind = state.Connection?.Kind ?? state.Kinds.FirstOrDefault()?.Kind ?? string.Empty;
            }
        }
        catch (Exception failure) when (Failures.IsReportable(failure))
        {
            logger.LogWarning("The phone connection could not be loaded ({ExceptionType})", failure.GetType().Name);
            LoadProblem = Failures.Sentence(failure, "Check that the server is running.");
        }
    }

    public void OpenConnect()
    {
        if (!CanConfigure || Busy)
        {
            return;
        }

        Editing = true;
        Key = string.Empty;
        Kind = Connection?.Kind ?? Kinds.FirstOrDefault()?.Kind ?? string.Empty;
        Problem = null;
    }

    public void ChooseKind(string kind)
    {
        if (!Editing || Busy || Kind == kind || State?.Kinds.Any(option => option.Kind == kind) is not true)
        {
            return;
        }

        Kind = kind;
        Key = string.Empty;
        Problem = null;
    }

    public Task ConnectAndTest() => !CanConfigure || !Editing
        ? Task.CompletedTask
        : Change("Testing the phone connection.", async space =>
        {
            var saved = await api.SetPhoneConnection(space, new SetPhoneConnectionRequest(Kind, KeyOrNull(Key)));
            SetConnection(saved);

            if (session.Space?.Id == space && await TestConnection(space))
            {
                CloseConnect();
            }
        });

    public Task Test() => !CanTest
        ? Task.CompletedTask
        : Change("Testing the phone connection.", space => TestConnection(space));

    public Task OpenReplacement()
    {
        if (CanReplaceKey && !Busy)
        {
            Problem = null;
            NewKey = string.Empty;
            Replacing = true;
        }

        return Task.CompletedTask;
    }

    public Task ReplaceKey() => !CanReplaceKey || !Replacing
        ? Task.CompletedTask
        : Change("Saving the new key.", async space =>
        {
            SetConnection(await api.ReplacePhoneConnectionKey(space, new ReplacePhoneKeyRequest(NewKey.Trim())));
            NewKey = string.Empty;
            Replacing = false;
        });

    public Task OpenDisconnect()
    {
        if (CanEdit && Connection is not null && !Busy)
        {
            Problem = null;
            ConfirmingDisconnect = true;
        }

        return Task.CompletedTask;
    }

    public Task Disconnect() => !ConfirmingDisconnect
        ? Task.CompletedTask
        : Change("Disconnecting the phone connection.", async space =>
        {
            await api.DisconnectPhoneConnection(space);
            SetConnection(null);
            ConfirmingDisconnect = false;
        });

    public void CloseConnect()
    {
        if (Editing)
        {
            Editing = false;
            Key = string.Empty;
            Problem = null;
        }
    }

    public void CloseReplacement()
    {
        if (Replacing)
        {
            Replacing = false;
            NewKey = string.Empty;
            Problem = null;
        }
    }

    public void CloseDisconnect()
    {
        if (ConfirmingDisconnect)
        {
            ConfirmingDisconnect = false;
            Problem = null;
        }
    }

    #endregion

    #region Private Methods

    private async Task Change(string words, Func<Guid, Task> work)
    {
        if (!CanEdit || Busy || loadedSpace is not { } space)
        {
            return;
        }

        Busy = true;
        BusyWords = words;
        Problem = null;
        try
        {
            await work(space);
        }
        catch (Exception failure) when (Failures.IsReportable(failure))
        {
            logger.LogWarning("The phone connection request failed ({ExceptionType})", failure.GetType().Name);
            Problem = Failures.Sentence(failure, "Check that the server is running.");
        }
        finally
        {
            BusyWords = null;
            Busy = false;
        }
    }

    private async Task<bool> TestConnection(Guid space)
    {
        TestMessage = null;
        var result = await api.TestPhoneConnection(space);
        SetConnection(result.Connection);

        if (result.Succeeded)
        {
            TestMessage = result.Message;
        }
        else
        {
            Problem = result.Message;
        }

        return result.Succeeded;
    }

    private void SetConnection(PhoneConnectionResponse? connection)
    {
        if (State is { } state)
        {
            State = state with { Connection = connection };
            TestMessage = null;
        }
    }

    private static string? KeyOrNull(string input) => string.IsNullOrWhiteSpace(input) ? null : input.Trim();

    #endregion
}
