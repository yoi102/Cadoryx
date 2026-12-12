using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Core;
using AvalonDock.Layout;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.wpf.Services.Application;

/// <summary>
/// The side panels' default arrangement and the way back to it ("Reset window layout"): every panel in the zone it
/// was registered with, the default ones open, the side columns at the default width and the bottom panel at the default
/// height, the side columns running the full height of the window.
/// </summary>
internal static class ToolboxLayoutDefaults
{
    /// <summary>The zone each panel is in now, read from the dock's button bars (the panels' Zone is only updated on save).</summary>
    public static Dictionary<LayoutAnchorable, DockZone> Zones(ToggleDockingManager manager)
    {
        var zones = new Dictionary<LayoutAnchorable, DockZone>();
        foreach (var bar in Descendants<ToggleDockButtonBar>(manager))
            foreach (var button in bar.Items.OfType<ToggleDockButton>())
                if (button.Anchorable is { } anchorable) zones[anchorable] = button.Zone;
        return zones;
    }

    public static void Reset(ToggleDockingManager manager, IEnumerable<IDockable> anchorables)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(anchorables);
        manager.ReattachAllDetachedAnchorables();
        manager.DockAllFloatingWindows();
        var toolboxes = anchorables.OfType<CadToolboxViewModelBase>().ToList();
        // A panel hidden from its side button's menu is outside the button bars; the dock's own restore (not public) puts
        // it back in the panel's zone. Without it the panel stays hidden, as before, and the "..." button still shows it.
        var restoreHidden = typeof(ToggleDockingManager).GetMethod("RestoreHiddenAnchorable",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(LayoutAnchorable)]);
        foreach (var hidden in manager.Layout.Hidden.Where(a => a.Content is CadToolboxViewModelBase).ToList())
        {
            var toolbox = (CadToolboxViewModelBase)hidden.Content;
            toolbox.Zone = toolbox.DefaultZone;
            restoreHidden?.Invoke(manager, [hidden]);
        }
        LayoutAnchorable? Model(CadToolboxViewModelBase toolbox) =>
            manager.Layout.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(a => ReferenceEquals(a.Content, toolbox));
        var zones = Zones(manager);
        foreach (var toolbox in toolboxes)
        {
            if (Model(toolbox) is not { } model) continue;
            toolbox.Zone = toolbox.DefaultZone;
            if (!zones.TryGetValue(model, out var zone) || zone != toolbox.DefaultZone) manager.MoveAnchorableToZone(model, toolbox.DefaultZone);
        }
        // One panel shows per zone, the one opened last: close the others first, then open the default ones.
        foreach (var toolbox in toolboxes.Where(t => !t.DefaultOpen)) toolbox.IsOpen = false;
        foreach (var toolbox in toolboxes.Where(t => t.DefaultOpen)) toolbox.IsOpen = true;
        foreach (var toolbox in toolboxes) toolbox.IsOpenByDefault = toolbox.DefaultOpen;
        Resize(manager);
        EnsureSidesFullHeight(manager.Layout);
    }

    /// <summary>
    /// Side columns at the default width, the bottom panel at the default height, a split column three to two for the upper panel: the
    /// model tree keeps room for its rows under the search and history above the properties (equal parts left the tree about 50 px
    /// with both open in the installed smoke test, 2026-12-01).
    /// </summary>
    public static void ApplyDefaultSizes(ToggleDockingManager manager) => Resize(manager);
    private static void Resize(ToggleDockingManager manager)
    {
        var zones = Zones(manager);
        foreach (var pane in manager.Layout.Descendents().OfType<LayoutAnchorablePane>().ToList())
        {
            var zone = pane.Children.Select(a => zones.TryGetValue(a, out var z) ? z : (DockZone?)null).FirstOrDefault(z => z is not null);
            if (zone is not { } z) continue;
            bool bottom = ToggleLayoutEngine.IsBottomZone(z);
            if (pane.Parent is LayoutAnchorablePaneGroup group)
            {
                if (bottom) { group.DockHeight = new GridLength(manager.DefaultDockHeight); pane.DockWidth = new GridLength(1, GridUnitType.Star); }
                else { group.DockWidth = new GridLength(manager.DefaultDockWidth); pane.DockHeight = new GridLength(z is DockZone.LeftBottom or DockZone.RightBottom ? 2 : 3, GridUnitType.Star); }
            }
            if (bottom) pane.DockHeight = new GridLength(manager.DefaultDockHeight);
            else pane.DockWidth = new GridLength(manager.DefaultDockWidth);
        }
    }

    /// <summary>
    /// The dock's own SidesFullHeight moves single panes only: a column split in two (model tree above properties) is a
    /// pane group it leaves under the 3D view, with the bottom panel stretched under it. This moves the groups too, so
    /// the layout is [left column][3D view above the bottom panel][right column].
    /// </summary>
    public static void EnsureSidesFullHeight(LayoutRoot root)
    {
        if (root?.RootPanel is not { } rootPanel) return;
        static bool HasDocuments(ILayoutElement e) => e is LayoutDocumentPaneGroup or LayoutDocumentPane ||
            e is ILayoutContainer c && c.Descendents().Any(d => d is LayoutDocumentPaneGroup or LayoutDocumentPane);
        static bool IsSide(ILayoutPanelElement e) => e is LayoutAnchorablePane or LayoutAnchorablePaneGroup;
        // The column that stacks the 3D view's row above the bottom panel, and that row.
        var column = rootPanel.Descendents().OfType<LayoutPanel>().Prepend(rootPanel).FirstOrDefault(p =>
            p.Orientation == Orientation.Vertical && p.Children.Count > 1 &&
            p.Children.OfType<LayoutPanel>().Any(r => r.Orientation == Orientation.Horizontal && HasDocuments(r)));
        if (column is null) return;
        var row = column.Children.OfType<LayoutPanel>().First(r => r.Orientation == Orientation.Horizontal && HasDocuments(r));
        var left = row.Children.TakeWhile(IsSide).ToList();
        var right = row.Children.Reverse().TakeWhile(IsSide).Reverse().ToList();
        if (left.Count + right.Count == 0 || left.Count + right.Count >= row.Children.Count) return;
        foreach (var element in left.Concat(right)) row.RemoveChild(element);
        if (column.Parent is not LayoutPanel { Orientation: Orientation.Horizontal } outer)
        {
            outer = new LayoutPanel { Orientation = Orientation.Horizontal };
            if (column.Parent is LayoutPanel parentPanel)
            {
                int parentIndex = parentPanel.Children.IndexOf(column);
                parentPanel.RemoveChild(column);
                parentPanel.Children.Insert(parentIndex, outer);
            }
            else
            {
                root.RootPanel = outer;
            }
            outer.Children.Add(column);
        }
        int at = outer.Children.IndexOf(column);
        foreach (var element in left) outer.Children.Insert(at++, element);
        at = outer.Children.IndexOf(column) + 1;
        foreach (var element in right) outer.Children.Insert(at++, element);
        CollapseRedundantPanels(root);
    }

    /// <summary>
    /// Unwraps redundant single-child nested <see cref="LayoutPanel"/>→<see cref="LayoutPanel"/> chains (e.g.
    /// Vertical→Horizontal→Vertical wrappers accumulated across dock toggles) so startup layout stays flat and fast
    /// without disturbing leaf document/anchorable pane containers or their saved sizes.
    /// </summary>
    public static void CollapseRedundantPanels(LayoutRoot? root)
    {
        if (root?.RootPanel is null) return;
        bool changed;
        do
        {
            changed = false;
            while (root.RootPanel.Children.Count == 1 && root.RootPanel.Children[0] is LayoutPanel onlyRootChild)
            {
                root.RootPanel.RemoveChild(onlyRootChild);
                root.RootPanel = onlyRootChild;
                changed = true;
            }
            foreach (var panel in root.RootPanel.Descendents().OfType<LayoutPanel>().ToList())
            {
                if (panel.Parent is not LayoutPanel parent) continue;
                if (panel.Children.Count == 0)
                {
                    parent.RemoveChild(panel);
                    changed = true;
                }
                else if (panel.Children.Count == 1 && panel.Children[0] is LayoutPanel inner)
                {
                    int index = parent.Children.IndexOf(panel);
                    if (index < 0) continue;
                    panel.RemoveChild(inner);
                    parent.RemoveChild(panel);
                    parent.Children.Insert(index, inner);
                    changed = true;
                }
            }
        } while (changed);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
