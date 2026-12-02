namespace Drover.Native.Chat;

/// <summary>The allowed models for a conversation, with the current choice marked.</summary>
internal sealed class ConversationModelPicker
{
    #region Private Fields

    private readonly Flyout flyout = new() { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };

    private readonly Field search = new() { Label = "Search models" };

    private readonly StackPanel choices = new();

    private readonly StackPanel body = new() { Spacing = Tokens.Number("DvSpace2") };

    private readonly ScrollViewer scroll;

    private readonly ModelPickerRows picker = new();

    private readonly PlainButton defaultChoice;

    private readonly TextBlock empty;

    private bool extendQueued;

    private ComposerViewModel? model;

    #endregion

    #region Constructors

    public ConversationModelPicker()
    {
        AutomationProperties.SetName(body, ComposerViewModel.ModelLabel);
        var title = Pieces.PartTitle(ComposerViewModel.ModelLabel);
        scroll = new()
        {
            Content = choices,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
        };

        defaultChoice = RowButton(new StackPanel());
        defaultChoice.Click += async (_, _) =>
        {
            if (model is not { } composer)
            {
                return;
            }

            flyout.Hide();
            await composer.ChooseModel(composer.ModelOptions[0]);
        };
        choices.Children.Add(defaultChoice);

        empty = Styles.Text("No matching models. Try a different search.", "DvTextSecondary");
        empty.Visibility = Visibility.Collapsed;
        choices.Children.Add(empty);

        body.Children.Add(title);
        body.Children.Add(search);
        body.Children.Add(scroll);
        search.RegisterPropertyChangedCallback(Field.ValueProperty, (_, _) =>
        {
            picker.Query = search.Value ?? string.Empty;
            Sync(resetScroll: true);
        });
        scroll.ViewChanged += (_, _) => Extend();
        flyout.Content = body;
        flyout.Closed += (_, _) =>
        {
            model = null;
            extendQueued = false;
        };
    }

    #endregion

    #region Public Methods

    public void Open(Control anchor, ComposerViewModel composer)
    {
        if (!composer.HasModelChoice || composer.Disabled || composer.ChoosingModel || anchor.XamlRoot is not { } root)
        {
            return;
        }

        model = composer;
        var pad = Tokens.Number("DvSpace2");
        var border = Tokens.Number("DvBorder");
        body.Width = Math.Max(0, Math.Min(Tokens.Number("DvToastWidth"), root.Size.Width - (2 * (pad + border))));
        scroll.MaxHeight = Math.Min(Tokens.Number("DvMeasure") / 2, root.Size.Height / 2);
        body.RequestedTheme = anchor.ActualTheme;

        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, Tokens.Brush(anchor, "DvBg2")));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, Tokens.Brush(anchor, "DvLine")));
        presenter.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(border)));
        presenter.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(Tokens.Number("DvRadiusCard"))));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(pad)));
        presenter.Setters.Add(new Setter(Control.IsTabStopProperty, false));
        flyout.FlyoutPresenterStyle = presenter;

        var fallback = composer.ModelConnectionName ?? "Models on this connection";
        var offered = composer.ModelOptions.Where(option => option.Value != ComposerViewModel.BotsOwnModel).ToArray();
        picker.SetOptions(offered, fallback, () => composer.RecentModels?.Invoke() ?? []);
        search.Value = string.Empty;
        Sync(resetScroll: true);
        flyout.ShowAt(anchor);
    }

    public void Close() => flyout.Hide();

    #endregion

    #region Private Methods

    private void Extend()
    {
        if (model is null || scroll.ViewportHeight <= 0)
        {
            return;
        }

        if (scroll.VerticalOffset <= scroll.ScrollableHeight - scroll.ViewportHeight || !picker.LoadMore())
        {
            return;
        }

        Sync();
        QueueExtend();
    }

    private void QueueExtend()
    {
        if (extendQueued)
        {
            return;
        }

        extendQueued = true;
        _ = scroll.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            extendQueued = false;
            Extend();
        });
    }

    private void Sync(bool resetScroll = false)
    {
        if (model is not { } composer)
        {
            return;
        }

        UpdateDefault(composer);
        List<Row> children = [];
        foreach (var row in picker.Shown)
        {
            if (row.StartsGroup)
            {
                children.Add(new Row($"header:{row.GroupKey}", null, row.Group));
            }

            children.Add(new Row(row.Key, row, null));
        }

        Keyed.Sync(choices, children, child => child.Key, CreateChild, UpdateChild, start: 1, tail: 1);
        empty.Visibility = picker.Shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (resetScroll)
        {
            scroll.ChangeView(null, 0, null, disableAnimation: true);
        }
    }

    private void UpdateDefault(ComposerViewModel composer)
    {
        var option = composer.ModelOptions[0];
        var selected = composer.ChosenModel == option.Value;
        defaultChoice.Content = RowContent(option, null, selected);
        defaultChoice.Fill = selected ? "DvBg3" : null;
        AutomationProperties.SetName(defaultChoice, option.Label);
        AutomationProperties.SetItemStatus(defaultChoice, selected ? "Active model" : string.Empty);
    }

    private FrameworkElement CreateChild(Row child)
    {
        if (child.Model is { } row)
        {
            var button = RowButton(RowContent(row.Option, row.Recent ? row.Provider : null, selected: false));
            button.Click += async (_, _) =>
            {
                if (model is not { } composer)
                {
                    return;
                }

                flyout.Hide();
                await composer.ChooseModel(row.Option);
            };
            button.GotFocus += (_, _) =>
            {
                if (picker.IsLast(row) && picker.LoadMore())
                {
                    Sync();
                }
            };
            return button;
        }

        var header = Pieces.PartTitle(child.Header ?? string.Empty);
        header.Margin = new(Tokens.Number("DvSpace3"), Tokens.Number("DvSpace2"), 0, 0);
        return header;
    }

    private void UpdateChild(FrameworkElement element, Row child)
    {
        if (child.Model is not { } row || model is not { } composer)
        {
            return;
        }

        var selected = composer.ChosenModel == row.Option.Value
            && composer.ChosenModelConnectionId == row.Option.ConnectionId;
        if (element is not PlainButton button)
        {
            return;
        }

        var provider = row.Recent ? row.Provider : null;
        if (button.Content is not Grid grid
            || grid.Tag is not string signature
            || signature != ContentKey(row.Option, provider, selected))
        {
            button.Content = RowContent(row.Option, provider, selected);
        }

        button.Fill = selected ? "DvBg3" : null;
        AutomationProperties.SetName(button, $"{row.Option.Label}, {row.Provider}");
        AutomationProperties.SetItemStatus(button, selected ? "Active model" : string.Empty);
    }

    private static string ContentKey(ModelOption option, string? provider, bool selected) =>
        string.Join('\u001f', option.Label, option.Value, option.ConnectionId, provider, selected);

    private static Grid RowContent(ModelOption option, string? provider, bool selected)
    {
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap });
        if (provider is not null)
        {
            words.Children.Add(Styles.Text(provider, "DvTextSecondary"));
        }

        var grid = new Grid { ColumnSpacing = Tokens.Number("DvSpace2") };
        grid.Tag = ContentKey(option, provider, selected);
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(Tokens.Number("DvIcon16")) });
        grid.Children.Add(words);

        if (selected)
        {
            var check = new Icon { NameOfIcon = IconName.Check, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);
        }

        return grid;
    }

    private static PlainButton RowButton(object content) => new()
    {
        Content = content,
        MinHeight = Targets.Minimum,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        Padding = Tokens.Space("DvSpace3", "DvSpace1"),
        RingInside = true,
    };

    #endregion

    #region Nested Types

    private sealed record Row(string Key, ModelPickerRow? Model, string? Header);

    #endregion
}
