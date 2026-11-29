namespace DroverHand.Native.Chat;

/// <summary>
/// The live edge of a conversation while a bot works: the pieces of liveness the person chose, in one line, at the foot
/// of the conversation above the composer. The trail
/// lays a tick for each step of the run, the ticker types what the bot is doing once each time that changes, and the
/// live edge mark breathes while the bot thinks, names the tool while one runs, and stands lit while it writes. The
/// strip is one element to assistive technology, named with the state in words and the steps so far, whichever pieces
/// are drawn. At rest it is not there.
/// </summary>
public sealed class LiveStrip : StackPanel
{
    #region Private Fields

    private readonly ThemeModel theme = ((App)Application.Current).Services.GetRequiredService<ThemeModel>();

    private readonly LiveTrail trail = new() { VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock earlier = Styles.Text(null, "DvTextMono");

    private readonly TextBlock ticker = Styles.Text(null, "DvTextMono");

    private readonly Grid edge = new() { VerticalAlignment = VerticalAlignment.Center };

    private readonly LiveLight light = new();

    private readonly Border chip = new() { VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock chipWords = Styles.Text(null, "DvTextMono");

    private LiveWork work = LiveWork.Rest;

    private LiveEdge shownEdge = LiveEdge.None;

    #endregion

    #region Constructors

    public LiveStrip()
    {
        Orientation = Orientation.Horizontal;
        Spacing = Tokens.Number("DvSpace2");
        Padding = new(Tokens.Number("DvSpace3"), 0, Tokens.Number("DvSpace3"), 0);
        Margin = new(0, 0, 0, Tokens.Number("DvSpace2"));
        CornerRadius = new(Tokens.Number("DvRadiusControl"));
        AutomationProperties.SetAutomationId(this, "LiveStrip");

        earlier.FontSize = ticker.FontSize = chipWords.FontSize = Tokens.Number("DvText12");
        earlier.VerticalAlignment = ticker.VerticalAlignment = VerticalAlignment.Center;
        foreach (var words in (TextBlock[])[earlier, ticker, chipWords])
        {
            AutomationProperties.SetAccessibilityView(words, AccessibilityView.Raw);
        }

        light.Width = Tokens.Number("DvSpace2");
        light.Height = Tokens.Number("DvSpace4");
        chip.Padding = new(Tokens.Number("DvSpace2"), 0, Tokens.Number("DvSpace2"), 0);
        chip.CornerRadius = new(Tokens.Number("DvRadiusControl"));
        chip.BorderThickness = new(Tokens.Number("DvBorder"));
        chip.Child = chipWords;
        edge.Children.Add(light);
        edge.Children.Add(chip);

        Children.Add(trail);
        Children.Add(earlier);
        Children.Add(ticker);
        Children.Add(edge);

        Loaded += (_, _) => theme.PropertyChanged += ThemeChanged;
        Unloaded += (_, _) => theme.PropertyChanged -= ThemeChanged;
        ActualThemeChanged += (_, _) => Paint();
        Paint();
    }

    #endregion

    #region Properties

    /// <summary>The run's work as the list knows it now. At rest, the strip is not shown.</summary>
    public LiveWork Work
    {
        get => work;
        set
        {
            var stateChanged = value.State != work.State;
            work = value;
            Show(stateChanged);
        }
    }

    #endregion

    #region Private Methods

    private void ThemeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
    {
        if (change.PropertyName is nameof(ThemeModel.Choice))
        {
            Show(stateChanged: false);
        }
    }

    private void Show(bool stateChanged)
    {
        var style = theme.Liveness;
        Visibility = work.Shown ? Visibility.Visible : Visibility.Collapsed;
        if (AutomationProperties.GetName(this) != work.AccessibleName)
        {
            AutomationProperties.SetName(this, work.AccessibleName);
        }
        if (!work.Shown)
        {
            trail.Marks = [];
            shownEdge = LiveEdge.None;
            Motion.Rest(light);
            return;
        }

        trail.Visibility = Shown(style.Trail);
        trail.Marks = style.Trail ? work.Trail : [];
        earlier.Visibility = Shown(style.Trail && work.Earlier > 0);
        earlier.Text = $"+{work.Earlier}";

        ticker.Visibility = Shown(style.Ticker);
        if (style.Ticker && (stateChanged || ticker.Text.Length is 0))
        {
            Motion.Type(ticker, work.State?.ToLowerInvariant() ?? string.Empty);
        }

        edge.Visibility = Shown(style.Edge);
        ShowEdge(style.Edge ? work.Edge : LiveEdge.None);
        if (stateChanged)
        {
            Paint();
        }
    }

    // The mark changes only when the state does, so a breath is not started again by every word that arrives.
    private void ShowEdge(LiveEdge wanted)
    {
        var tool = wanted is LiveEdge.Tool or LiveEdge.Waiting;
        chipWords.Text = wanted is LiveEdge.Waiting ? ConversationStatusViewModel.WaitingForYou.ToLowerInvariant() : work.Tool ?? string.Empty;
        if (wanted == shownEdge)
        {
            return;
        }

        shownEdge = wanted;
        chip.Visibility = Shown(tool);
        light.Visibility = Shown(wanted is LiveEdge.Thinking or LiveEdge.Writing);
        light.State = wanted is LiveEdge.Writing ? LiveState.Writing : LiveState.Thinking;
        Paint();
    }

    // A running tool's chip is in the theme's own color, as its tick is; a run that waits for a person is quiet.
    private void Paint()
    {
        var waiting = work.Edge is LiveEdge.Waiting;
        var key = waiting ? "DvText2" : "DvEmber";
        chip.BorderBrush = Tokens.Brush(this, key);
        chipWords.Foreground = Tokens.Brush(this, key);
        ticker.Foreground = Tokens.Brush(this, work.Edge is LiveEdge.Tool ? "DvEmber" : waiting ? "DvText2" : "DvIon");
        earlier.Foreground = Tokens.Brush(this, "DvText3");

        // It floats over the foot of the list, so it stands on the conversation's surface to stay readable over words.
        Background = Tokens.Brush(this, "DvBg0");
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    #endregion
}
