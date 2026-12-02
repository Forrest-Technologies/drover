namespace Drover.Presentation.ViewModels.Chat;

/// <summary>One row in the picker: an offered option, the group it sits in, and whether it opens that group.</summary>
public sealed record ModelPickerRow(ModelOption Option, string Group, string Provider, bool StartsGroup, bool Recent)
{
    /// <summary>What names the row to a keyed list.</summary>
    public string Key => Recent ? $"recent:{Option.Key}" : $"model:{Option.Key}";

    /// <summary>What names the row's group to a keyed list. The recent list and a provider of the same name stay apart.</summary>
    public string GroupKey => Recent ? "recent" : $"provider:{Group}";
}

/// <summary>
/// The rows of the conversation's model picker: every connected provider's models under its own header, a recent
/// list first, search across name, id and provider, and pages that load as the person reaches the end of the list.
/// Nothing is capped: the page grows as it is asked for more, and nothing the server offered is left out.
/// </summary>
public sealed class ModelPickerRows
{
    #region Private Fields

    private const int Page = 30;

    private IReadOnlyList<ModelOption> options = [];

    private string fallbackProvider = "Models on this connection";

    private Func<IReadOnlyList<ModelOption>>? recents;

    private string query = string.Empty;

    private ListWindow<ModelPickerRow> window = NewWindow();

    #endregion

    #region Properties

    /// <summary>What the person typed, trimmed. Empty shows everything, recent models first.</summary>
    public string Query
    {
        get => query;
        set
        {
            var text = value.Trim();
            if (string.Equals(text, query, StringComparison.Ordinal))
            {
                return;
            }

            query = text;
            Rebuild();
        }
    }

    /// <summary>The rows on the page, in the order they are drawn.</summary>
    public IReadOnlyList<ModelPickerRow> Shown { get; private set; } = [];

    /// <summary>
    /// True while more rows can be loaded at the end of the page. The window is fed reversed, so the rows past the
    /// end sit before it.
    /// </summary>
    public bool HasMore => window.Earlier > 0;

    /// <summary>How many times the rows were rebuilt. A page that loads or an unchanged query is not a rebuild.</summary>
    public int RebuildCount { get; private set; }

    #endregion

    #region Public Methods

    /// <summary>Offers these options, with the name to use for models whose own provider is not named.</summary>
    public void SetOptions(
        IReadOnlyList<ModelOption> offered,
        string? defaultProvider,
        Func<IReadOnlyList<ModelOption>>? recentModels)
    {
        options = [.. offered];
        fallbackProvider = string.IsNullOrWhiteSpace(defaultProvider)
            ? "Models on this connection"
            : defaultProvider.Trim();
        recents = recentModels;
        query = string.Empty;
        Rebuild();
    }

    /// <summary>Shows the next page at the end. False when nothing remains.</summary>
    public bool LoadMore()
    {
        if (!window.ShowEarlier())
        {
            return false;
        }

        Shown = [.. window.Shown.Reverse()];
        return true;
    }

    /// <summary>True while the last row shown carries this key, whether or not it is the same object as before.</summary>
    public bool IsLast(ModelPickerRow row) => Shown.Count > 0 && string.Equals(Shown[^1].Key, row.Key, StringComparison.Ordinal);

    #endregion

    #region Private Methods

    private void Rebuild()
    {
        // The window opens at the end of its input, so the list is fed reversed and read back in order. A fresh
        // window starts from the first page every time; a reused one would anchor on rows that may no longer exist.
        var reversed = Build();
        reversed.Reverse();
        window = NewWindow();
        window.Show(reversed);
        Shown = [.. window.Shown.Reverse()];
        RebuildCount++;
    }

    private static ListWindow<ModelPickerRow> NewWindow() => new(row => row.Key)
    {
        Page = Page,
        Step = Page,
        Most = int.MaxValue,
    };

    private string ProviderOf(ModelOption option) =>
        option.Provider is { Length: > 0 } provider ? provider : fallbackProvider;

    private bool Matches(ModelOption option, string provider) =>
        query.Length == 0
            || option.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
            || option.Value.Contains(query, StringComparison.OrdinalIgnoreCase)
            || provider.Contains(query, StringComparison.OrdinalIgnoreCase);

    private List<ModelPickerRow> Build()
    {
        List<ModelPickerRow> rows = [];
        if (query.Length == 0 && recents?.Invoke() is { Count: > 0 } recent)
        {
            var offered = options.Select(option => option.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var option in recent)
            {
                if (!offered.Contains(option.Key))
                {
                    continue;
                }

                rows.Add(new(option, "Recent models", ProviderOf(option), StartsGroup: false, Recent: true));
            }
        }

        var matching = options
            .Select(option => (Option: option, Provider: ProviderOf(option)))
            .Where(row => Matches(row.Option, row.Provider));
        foreach (var group in matching
            .GroupBy(row => row.Provider, row => row.Option, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var option in group
                .OrderBy(option => option.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(option => option.Value, StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(new(option, group.Key, group.Key, StartsGroup: false, Recent: false));
            }
        }

        ModelPickerRow? previous = null;
        List<ModelPickerRow> grouped = [];
        foreach (var row in rows)
        {
            var starts = previous is null
                || !string.Equals(previous.GroupKey, row.GroupKey, StringComparison.Ordinal);
            grouped.Add(row with { StartsGroup = starts });
            previous = row;
        }

        return grouped;
    }

    #endregion
}
