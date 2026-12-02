namespace Drover.Native.Pages;

/// <summary>The phone connection section of the Voice page: which provider calls, whether its key is stored, and whether it works.</summary>
internal sealed class PhoneConnectionSection : Grid
{
    #region Private Fields

    private readonly PhoneConnectionViewModel model;

    private readonly TextBlock details = Styles.Text(null, "DvTextSecondary");

    private readonly TextBlock testedAt = Styles.Text(null, "DvTextSecondary");

    private readonly StatusNote sectionProblem = new() { Kind = NoteKind.Danger };

    private readonly StatusNote testResult = new() { Kind = NoteKind.Ok };

    private readonly TextBlock busy = PageParts.Waiting(string.Empty);

    private readonly Select provider = new() { Label = "Provider" };

    private readonly TextBlock providerHint = Styles.Text(null, "DvTextSecondary");

    private readonly TextBlock storageNote = Styles.Text("The key is stored encrypted and is never shown again.", "DvTextSecondary");

    private readonly Field key;

    private readonly Field newKey;

    private readonly Sheet connect;

    private readonly Dialog replacement;

    private readonly Dialog disconnect;

    private readonly StatusNote connectProblem = new() { Kind = NoteKind.Danger };

    private readonly StatusNote replaceProblem = new() { Kind = NoteKind.Danger };

    private readonly StatusNote disconnectProblem = new() { Kind = NoteKind.Danger };

    private readonly TextBlock connectBusy = PageParts.Waiting(string.Empty);

    private readonly TextBlock replaceBusy = PageParts.Waiting(string.Empty);

    private readonly TextBlock disconnectBusy = PageParts.Waiting(string.Empty);

    private readonly Button connectButton;

    private readonly Button test;

    private readonly Button replace;

    private readonly Button remove;

    private readonly Button retry;

    private readonly FlowPanel actions;

    private readonly Button connectForm;

    private readonly Button saveKey;

    private readonly Button confirmRemove;

    private readonly Button cancelConnect;

    private readonly Button cancelReplacement;

    private readonly Button keepConnection;

    private bool refreshingProvider;

    #endregion

    #region Constructors

    public PhoneConnectionSection(PhoneConnectionViewModel model)
    {
        this.model = model;

        key = PageParts.Field("API key", string.Empty, value => model.Key = value, "password");
        newKey = PageParts.Field("New key", string.Empty, value => model.NewKey = value, "password");

        provider.RegisterPropertyChangedCallback(Select.ValueProperty, (_, _) =>
        {
            if (!refreshingProvider)
            {
                model.ChooseKind(provider.Value);
                Refresh();
            }
        });

        (connect, cancelConnect, connectForm) = ConnectSheet();
        (replacement, cancelReplacement, saveKey) = ReplacementDialog();
        (disconnect, keepConnection, confirmRemove) = DisconnectDialog();

        retry = PageParts.Action("Try again", model.Load, Refresh);
        connectButton = PageParts.Action("Connect", StartConnect, Refresh);
        test = PageParts.Action("Test", model.Test, Refresh);
        replace = PageParts.Action("Replace key", model.OpenReplacement, Refresh);
        remove = PageParts.Action("Disconnect", model.OpenDisconnect, Refresh);
        actions = PageParts.Row(retry, connectButton, test, replace, remove);
        Children.Add(PageParts.Card(
            PageParts.CardTitle("Phone calls"), details, testedAt, sectionProblem, testResult, busy,
            actions));
        Children.Add(connect);
        Children.Add(replacement);
        Children.Add(disconnect);
        Unloaded += (_, _) => CloseDialogs();
        Refresh();
    }

    #endregion

    #region Public Methods

    public async Task Load()
    {
        var pending = model.Load();
        Refresh();
        await pending;
        Refresh();
    }

    #endregion

    #region Private Methods

    private (Sheet, Button, Button) ConnectSheet()
    {
        var cancel = Dismiss("Cancel", model.CloseConnect);
        var submit = PageParts.Action("Connect", ConnectAndTest, Refresh);
        var sheet = new Sheet
        {
            Title = "Connect a phone caller",
            InitialFocus = key,
            Closing = () => !model.Busy,
            Body = PageParts.SheetBody(provider, providerHint, key, storageNote, connectProblem, connectBusy),
            Actions = PageParts.Row(cancel, submit),
        };
        WhenClosed(sheet, model.CloseConnect);
        key.Submitted += async (_, _) => await Submit(ConnectAndTest);
        return (sheet, cancel, submit);
    }

    private (Dialog, Button, Button) ReplacementDialog()
    {
        var cancel = Dismiss("Cancel", model.CloseReplacement);
        var submit = PageParts.Action("Save key", ReplaceKey, Refresh);
        var dialog = new Dialog
        {
            Title = "Replace key",
            InitialFocus = newKey,
            Closing = () => !model.Busy,
            Body = PageParts.SheetBody(newKey, replaceProblem, replaceBusy),
            Actions = PageParts.Row(cancel, submit),
        };
        WhenClosed(dialog, model.CloseReplacement);
        newKey.Submitted += async (_, _) => await Submit(ReplaceKey);
        return (dialog, cancel, submit);
    }

    private (Dialog, Button, Button) DisconnectDialog()
    {
        var keep = Dismiss("Keep connection", model.CloseDisconnect);
        var confirm = PageParts.Action("Disconnect", model.Disconnect, Refresh, kind: ButtonKind.Danger);
        var dialog = new Dialog
        {
            Title = "Disconnect the phone connection?",
            InitialFocus = keep,
            Closing = () => !model.Busy,
            Body = PageParts.SheetBody(Styles.Text("The phone connection and its key are removed from this space."), disconnectProblem, disconnectBusy),
            Actions = PageParts.Row(keep, confirm),
        };
        WhenClosed(dialog, model.CloseDisconnect);
        return (dialog, keep, confirm);
    }

    private Button Dismiss(string label, Action close) => PageParts.Action(label, () =>
    {
        close();
        return Task.CompletedTask;
    }, Refresh);

    private void WhenClosed(Dialog dialog, Action close) =>
        dialog.RegisterPropertyChangedCallback(Dialog.OpenProperty, (_, _) =>
        {
            if (!dialog.Open)
            {
                close();
                Refresh();
            }
        });

    private async Task Submit(Func<Task> submit)
    {
        var pending = submit();
        Refresh();
        await pending;
        Refresh();
    }

    private Task ConnectAndTest()
    {
        if (!model.Busy)
        {
            model.Key = key.ReadValue();
        }

        return model.ConnectAndTest();
    }

    private Task ReplaceKey()
    {
        if (!model.Busy)
        {
            model.NewKey = newKey.ReadValue();
        }

        return model.ReplaceKey();
    }

    private Task StartConnect()
    {
        model.OpenConnect();
        return Task.CompletedTask;
    }

    private void CloseDialogs()
    {
        model.CloseConnect();
        model.CloseReplacement();
        model.CloseDisconnect();
        Refresh();
    }

    private void Refresh()
    {
        var connection = model.State is { PhoneCallsAllowed: true } ? model.Connection : null;
        var dialogOpen = model.Editing || model.Replacing || model.ConfirmingDisconnect;
        SetText(details, StateWords());
        SetText(testedAt, connection?.TestedAt is { } date ? $"Last tested {date.ToLocalTime():g}" : null);
        sectionProblem.Text = model.LoadProblem ?? (dialogOpen ? null : model.Problem ?? connection?.LastError);
        testResult.Text = dialogOpen ? null : model.TestMessage;
        SetText(busy, model.State is null && model.LoadProblem is null
            ? "Loading the phone connection."
            : dialogOpen ? null : model.BusyWords);

        ShowAction(retry, model.LoadProblem is not null);
        ShowAction(connectButton, model.CanConfigure && connection is null);
        ShowAction(test, model.CanTest);
        ShowAction(replace, model.CanReplaceKey);
        ShowAction(remove, model.CanEdit && connection is not null);
        var hasActions = actions.Children.Any(child => child.Visibility is Visibility.Visible);
        actions.Visibility = Shown(hasActions);

        RefreshConnect();
        RefreshDialogs();
    }

    private string? StateWords() => model.State switch
    {
        null when model.LoadProblem is not null => "DroverHand could not load the phone connection.",
        null => null,
        { PhoneCallsAllowed: false } => "Phone calls are turned off on this server.",
        { Connection: { } connection } => ConnectionWords(connection),
        _ when model.CanEdit => "No phone caller is connected. A bot needs one to call a person.",
        _ => "An owner or admin of the space can connect a phone caller.",
    };

    private static string ConnectionWords(PhoneConnectionResponse connection)
    {
        var status = connection.Status switch
        {
            "ready" => "Connected",
            "failed" => "Test failed",
            _ => "Needs a test",
        };
        var key = connection.HasKey ? "key stored" : "no key stored";
        return $"{connection.DisplayName} · {key} · {status}";
    }

    private void RefreshConnect()
    {
        if (!model.Editing)
        {
            SetField(key, string.Empty);
            return;
        }

        refreshingProvider = true;
        IReadOnlyList<SelectOption> options = [.. model.Kinds.Select(kind => new SelectOption(kind.Kind, kind.DisplayName))];
        if (!provider.Options.SequenceEqual(options))
        {
            provider.Options = options;
        }

        provider.Value = model.Kind;
        provider.Disabled = model.Busy;
        SetText(providerHint, model.KeyHint);
        SetField(key, model.Key);
        connectProblem.Text = model.Problem;
        SetText(connectBusy, model.BusyWords);
        connectForm.IsEnabled = !model.Busy;
        cancelConnect.IsEnabled = !model.Busy;
        refreshingProvider = false;
    }

    private void RefreshDialogs()
    {
        SetField(newKey, model.NewKey);
        replaceProblem.Text = model.Replacing ? model.Problem : null;
        SetText(replaceBusy, model.Replacing ? model.BusyWords : null);
        saveKey.IsEnabled = !model.Busy;
        cancelReplacement.IsEnabled = !model.Busy;

        disconnectProblem.Text = model.ConfirmingDisconnect ? model.Problem : null;
        SetText(disconnectBusy, model.ConfirmingDisconnect ? model.BusyWords : null);
        confirmRemove.IsEnabled = !model.Busy;
        keepConnection.IsEnabled = !model.Busy;

        connect.Open = model.Editing;
        replacement.Open = model.Replacing;
        disconnect.Open = model.ConfirmingDisconnect;
    }

    private void ShowAction(Button button, bool visible)
    {
        button.Visibility = Shown(visible);
        button.IsEnabled = !model.Busy;
    }

    private void SetField(Field field, string value, bool visible = true)
    {
        field.Visibility = Shown(visible);
        field.Disabled = model.Busy;
        if (field.Value != value)
        {
            field.Value = value;
        }
    }

    private static void SetText(TextBlock text, string? words, bool visible = true)
    {
        text.Text = words ?? string.Empty;
        text.Visibility = Shown(visible && !string.IsNullOrEmpty(words));
    }

    private static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    #endregion
}
