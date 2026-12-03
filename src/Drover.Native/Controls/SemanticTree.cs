namespace Drover.Native.Controls;

/// <summary>
/// The way round two faults in the tree Uno 7.0.65 builds for assistive technology in a browser.
/// <para>
/// One: a part that is collapsed and shown again can stay hidden there for good. Any rebuild of that tree while the
/// part is collapsed marks it as left out, and one runs each time an element that stands nowhere yet is given an
/// AccessibilityView, as every Icon is when it is made. Shown again, the part gets its node at once, hidden until it
/// is arranged; when it is arranged the mark is read as an order to build it, it is found built, and "hidden" is
/// never taken off. Where the part stands where it stood before, nothing later takes it off either.
/// </para>
/// <para>
/// Two: a node is placed when its own element is arranged, and a parent is arranged after what it holds. A node
/// under an element with no node of its own is placed as if that element had not moved, and is not placed again
/// when only that element moves.
/// </para>
/// The runtime takes a part's nodes out and puts them in anew, where they stand by then and without the mark, when
/// the part's AccessibilityView changes. So the view is changed and changed back.
/// <para>
/// A node taken out takes the browser's focus with it, though XAML still holds the focus on the same element. So
/// the node that held the focus is focused again once it is built anew, unless the focus has gone elsewhere by
/// then, to a menu for one. Its id carries the element's handle, which a rebuilt node keeps.
/// </para>
/// </summary>
internal static class SemanticTree
{
#if __WASM__
    #region Constants

    // How often and how many times the node is looked for: the runtime builds it some time after the view changes.
    private const int WaitMilliseconds = 50;

    private const int Tries = 20;

    #endregion
#endif

    #region Public Methods

    /// <summary>
    /// Has the browser's tree for assistive technology build the part's nodes again as they are now, and leaves the
    /// focus on the node that held it.
    /// </summary>
    public static void PutBack(UIElement part)
    {
        if (!OperatingSystem.IsBrowser())
        {
            return;
        }

#if __WASM__
        var held = Holder(part);
#endif
        var view = AutomationProperties.GetAccessibilityView(part);
        var other = view is AccessibilityView.Raw ? AccessibilityView.Content : AccessibilityView.Raw;
        AutomationProperties.SetAccessibilityView(part, other);
        AutomationProperties.SetAccessibilityView(part, view);
#if __WASM__
        if (held is { } stands)
        {
            FocusAgain(part, stands.Element, stands.Node);
        }
#endif
    }

    #endregion

#if __WASM__
    #region Focus

    // The element inside the part that holds the focus, and the id of its node, when the part's rebuild takes it out.
    private static (UIElement Element, string Node)? Holder(UIElement part)
    {
        if (!OperatingSystem.IsBrowser()
            || Browser.FocusedNode() is not { } node
            || part.XamlRoot is not { } root
            || FocusManager.GetFocusedElement(root) is not UIElement element)
        {
            return null;
        }

        for (DependencyObject? at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, part))
            {
                return (element, node);
            }
        }

        return null;
    }

    private static void FocusAgain(UIElement part, UIElement element, string node)
    {
        var timer = part.DispatcherQueue.CreateTimer();
        var tries = 0;
        timer.Interval = TimeSpan.FromMilliseconds(WaitMilliseconds);
        timer.Tick += (_, _) =>
        {
            tries++;
            if (tries >= Tries || Settled(element, node))
            {
                timer.Stop();
            }
        };
        timer.Start();
    }

    // True once nothing is left to do: the node holds the focus again, or XAML's focus has moved off the element,
    // as a menu that opened since takes it.
    private static bool Settled(UIElement element, string node) =>
        element.XamlRoot is not { } root
            || (FocusManager.GetFocusedElement(root) is { } now && !ReferenceEquals(now, element))
            || (OperatingSystem.IsBrowser() && Browser.FocusNode(node));

    #endregion
#endif
}
