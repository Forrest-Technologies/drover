namespace Drover.Native.Pages;

/// <summary>The key and connection status for one live avatar provider.</summary>
internal sealed class AvatarConnectionView : Grid
{
    #region Private Fields

    private readonly AvatarConnectionViewModel model;

    private readonly string provider;

    private readonly Disclosure disclosure = new();

    private readonly Field key = new()
    {
        Type = "password",
        Hint = "Stored encrypted for this space.",
        MaxLength = FieldLimits.AvatarApiKey,
    };

    private readonly Link dashboard = new() { OpensBeside = true };

    private readonly TextBlock? billing;

    private readonly Button save = new();

    private readonly Button disconnect = new();

    private readonly Button retry = new();

    private readonly StatusNote loading = new();

    private readonly StatusNote problem = new() { Kind = NoteKind.Danger };

    #endregion

    #region Constructors

    public AvatarConnectionView(AvatarConnectionViewModel model, string provider, string dashboardUrl, string? price = null)
    {
        this.model = model;
        this.provider = provider;
        disclosure.Title = $"{provider} live avatars";
        key.Label = $"{provider} API key";
        dashboard.Text = $"Open {provider} dashboard for your API key";
        dashboard.Address = dashboardUrl;
        disconnect.Content = $"Disconnect {provider}";
        retry.Content = $"Retry {provider} connection";
        billing = price is null ? null : Styles.Text(price, "DvTextSecondary");
        if (billing is not null)
        {
            billing.TextWrapping = TextWrapping.Wrap;
        }

        var body = PageParts.Column(dashboard, key, save, disconnect, loading, problem, retry);
        if (billing is not null)
        {
            body.Children.Insert(0, billing);
        }

        disclosure.Body = body;
        Children.Add(disclosure);
        disclosure.RegisterPropertyChangedCallback(Disclosure.OpenProperty, async (_, _) =>
        {
            if (disclosure.Open)
            {
                await model.Load();
            }
            else
            {
                key.Value = string.Empty;
            }
        });
        key.RegisterPropertyChangedCallback(Field.ValueProperty, (_, _) => Show());
        save.Click += async (_, _) =>
        {
            if (await model.Save(key.Value))
            {
                key.Value = string.Empty;
            }
        };
        retry.Click += async (_, _) => await model.Load();
        disconnect.Click += async (_, _) => await model.Disconnect();
        model.PropertyChanged += (_, _) => Show();
        Show();
    }

    #endregion

    #region Private Methods

    private void Show()
    {
        var settings = model.Settings;
        var enabled = settings is { Available: true };
        disclosure.Summary = settings switch
        {
            { Available: false } => "Disabled on this server",
            { Connected: true } => "Connected",
            { Available: true } => "Connect an account",
            _ => null,
        };
        dashboard.Visibility = key.Visibility = save.Visibility = Shown(enabled);
        if (billing is not null)
        {
            billing.Visibility = Shown(enabled);
        }

        key.Disabled = model.Busy;
        save.Content = settings is { Connected: true } ? "Replace key" : $"Connect {provider}";
        save.IsEnabled = !model.Busy && !string.IsNullOrWhiteSpace(key.Value);
        disconnect.Visibility = Shown(settings is { Connected: true });
        disconnect.IsEnabled = !model.Busy;
        loading.Text = settings is null && model.Busy ? $"Loading {provider} connection." : null;
        problem.Text = model.Problem
            ?? (settings is { Available: false } ? "Live avatars are disabled on this server." : null);
        retry.Visibility = Shown(settings is null && model.Problem is not null);
        retry.IsEnabled = !model.Busy;
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    #endregion
}
