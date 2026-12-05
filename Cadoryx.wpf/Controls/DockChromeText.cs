using System.Windows;
using System.Windows.Controls;
using AvalonDock.Controls;
using Cadoryx.Lang.Strings;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// The dock writes its own panel chrome in English: the tooltips of a panel header's options and minimize buttons and of
/// the hidden-panels button, and the menu of the options button and of a side button's right click ("Move To", "Float",
/// "Hidden"...). They showed in English in a Chinese or Japanese window (2026-12-01). The opened tooltip and menu get
/// the interface language's words; the dock's own text is left as it is.
/// </summary>
public static class DockChromeText
{
    private static readonly (string English, string Key)[] Words =
    [
        ("Options", "DockOptions"), ("Minimize", "DockMinimize"), ("Hidden Panels", "DockHiddenPanels"), ("Hide", "DockHide"),
        ("Move To", "DockMoveTo"), ("Left Top", "DockLeftTop"), ("Left Bottom", "DockLeftBottom"), ("Right Top", "DockRightTop"),
        ("Right Bottom", "DockRightBottom"), ("Bottom Left", "DockBottomLeft"), ("Bottom Right", "DockBottomRight"),
        ("View Mode", "DockViewMode"), ("Float", "DockFloat"), ("Window", "DockWindow"), ("Docked", "DockDocked"), ("Hidden", "DockHidden"),
    ];

    static DockChromeText()
    {
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnToolTipOpened));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnMenuOpened));
    }
    public static void Register() { }

    /// <summary>
    /// Gives every side button its panel's current name, tooltip and icon. The dock copies them once, when it makes the button, so after a
    /// language switch the buttons kept the old names; with the names shown on the strips (2026-12-01) that is visible.
    /// </summary>
    public static void RefreshSideButtons(DependencyObject root)
    {
        foreach (var button in Descendants(root).OfType<ToggleDockButton>().ToArray())
        {
            if (button.Anchorable is not { } anchorable) continue;
            // The dock reads the tooltip from a value it set on the panel once; the panel's own text has the new language.
            if (anchorable.Content is Cadoryx.ViewModels.Toolboxes.CadToolboxViewModelBase { ToolTipText: { Length: > 0 } tip }) ToggleDock.SetToolTip(anchorable, tip);
            button.ClearValue(ToggleDockButton.AnchorableProperty); button.Anchorable = anchorable;
        }
    }
    /// <summary>
    /// The strips of the panels' buttons at the sides of <paramref name="dock"/> (2026-12-05, to put them away while the 3D view has
    /// the whole window): for every side button, the outermost thing around it that is not around the dock's panels and documents too.
    /// </summary>
    public static FrameworkElement[] SideStrips(AvalonDock.DockingManager dock)
    {
        var aroundContent = new HashSet<DependencyObject>();
        for (DependencyObject? element = dock.LayoutRootPanel; element is not null; element = System.Windows.Media.VisualTreeHelper.GetParent(element)) aroundContent.Add(element);
        var strips = new List<FrameworkElement>();
        if (aroundContent.Count == 0) return [];
        foreach (var button in Descendants(dock).OfType<ToggleDockButton>())
        {
            DependencyObject strip = button;
            while (System.Windows.Media.VisualTreeHelper.GetParent(strip) is { } parent && !aroundContent.Contains(parent)) strip = parent;
            if (strip is FrameworkElement found && !ReferenceEquals(strip, button) && !strips.Contains(found)) strips.Add(found);
        }
        return [.. strips];
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    /// <summary>The interface language's word for one of the dock's English texts, or null for any other text.</summary>
    public static string? Translate(string text)
    {
        foreach (var (english, key) in Words)
            if (text == english) return Strings.ResourceManager.GetString(key, Strings.Culture) ?? english;
        return null;
    }

    private static bool IsDockChrome(DependencyObject? owner) =>
        owner is ToggleDockButton || owner is Button { Name: "PART_OptionsButton" or "PART_MinimizeButton" or "PART_ToggleMenu" or "PART_AutoHidePin" };

    private static void OnToolTipOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ToolTip { Content: string text } tip) return;
        // The hidden-panels button is a plain button the dock makes in code; its text alone identifies it.
        if ((IsDockChrome(tip.PlacementTarget) || text == "Hidden Panels") && Translate(text) is { } word) tip.Content = word;
    }

    private static void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || !IsDockChrome(menu.PlacementTarget)) return;
        void Walk(ItemsControl items)
        {
            foreach (var item in items.Items.OfType<MenuItem>())
            {
                if (item.Header is string text && Translate(text) is { } word) item.Header = word;
                Walk(item);
            }
        }
        Walk(menu);
    }
}
