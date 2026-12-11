using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>One Handle_AIS_ColoredShape owned by a <see cref="NativeViewer"/>.</summary>
public sealed class ViewerPresentation : IDisposable
{
    private sealed class Overrides { public ViewerColor? Color; public double? Transparency, Width; }
    private readonly Dictionary<TopoDS_Shape, Overrides> subshapeOverrides = new(TopologyIdentityComparer.Instance);
    private ViewerColor? rootColor;
    private double? rootTransparency;

    internal ViewerPresentation(NativeViewer viewer, Handle_AIS_ColoredShape native, ViewerSource? source, bool sourceInstance)
    {
        Viewer = viewer;
        Native = native;
        using (var shared = native.Share()) Interactive = shared.AsAIS_InteractiveObject();
        Source = source;
        IsSourceInstance = sourceInstance;
    }

    internal NativeViewer Viewer { get; }
    internal Handle_AIS_ColoredShape Native { get; }
    internal Handle_AIS_InteractiveObject Interactive { get; }
    internal ViewerSource? Source { get; }
    internal bool IsSourceInstance { get; }
    internal bool IsRemoved { get; private set; }
    internal bool IsVisible { get; private set; } = true;

    public ViewerManipulator CreateManipulator(ViewerManipulatorOptions? options = null) =>
        Viewer.CreateManipulator(this, options ?? new ViewerManipulatorOptions());

    public gp_Trsf GetTransform()
    {
        Viewer.EnsurePresentation(this);
        using var location = Viewer.Context.Location(Interactive);
        return location.Transformation();
    }

    public void SetTransform(gp_Trsf transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        Viewer.EnsurePresentation(this);
        using var location = new TopLoc_Location(transform);
        Viewer.Context.SetLocation(Interactive, location);
    }

    public void ResetTransform() { Viewer.EnsurePresentation(this); Viewer.Context.ResetLocation(Interactive); }

    public void Show() => SetVisible(true);
    public void Hide() => SetVisible(false);
    private void SetVisible(bool visible)
    {
        Viewer.EnsurePresentation(this);
        if (visible) Viewer.Context.Display(Interactive, false); else Viewer.Context.Erase(Interactive, false);
        IsVisible = visible;
    }

    public void SetColor(ViewerColor color)
    {
        Viewer.EnsurePresentation(this);
        using var native = color.ToNative();
        Viewer.Context.SetColor(Interactive, native, false);
        rootColor = color;
        KeepEdgeColor();
    }

    /// <summary>The edges drawn over the shaded faces, or null when the presentation does not draw them.</summary>
    internal ViewerEdgeStyle? Edges { get; set; }

    // OCCT colours a drawer's face boundaries along with its faces (AIS_Shape::setColor, also for the drawers of
    // coloured subshapes), which drew the edges in the body's colour; they get their own colour back after each.
    // Subshape drawers made before the outline was set (source face styles) also outline their faces.
    internal void KeepEdgeColor()
    {
        if (Edges is not { } edges) return;
        using var color = edges.Color.ToNative();
        using (var drawer = Native.Attributes())
        using (var aspect = drawer.FaceBoundaryAspect())
            aspect.SetColor(color);
        using (var map = Native.CustomAspectsMap())
        using (var keys = map.KeysSnapshot())
            for (int i = 1; i <= keys.Length(); i++)
                using (var shape = keys.Value(i))
                using (var custom = map.Find(shape))
                {
                    if (custom.HasOwnFaceBoundaryAspect())
                        using (var aspect = custom.FaceBoundaryAspect()) aspect.SetColor(color);
                    if (custom.HasOwnShadingAspect())
                        using (var shading = custom.ShadingAspect())
                        using (var fill = shading.Aspect()) DrawSilhouette(fill, edges);
                }
        Native.SynchronizeAspects();
    }

    /// <summary>
    /// Another colour for the edges and outlines drawn over the faces (the hidden line display draws them light on a dark
    /// background). Nothing for a presentation that draws no edges. The width stays the one the presentation was made with.
    /// </summary>
    internal void SetEdgeStyle(ViewerEdgeStyle edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        if (Edges is not { } current) return;
        Viewer.EnsurePresentation(this);
        Edges = edges with { Width = current.Width };
        // The body's own fill draws the outline of its round faces; the subshape drawers' fills are handled with their edges.
        using (var drawer = Native.Attributes())
            if (drawer.HasOwnShadingAspect())
                using (var shading = drawer.ShadingAspect())
                using (var fill = shading.Aspect()) DrawSilhouette(fill, Edges);
        KeepEdgeColor();
    }

    internal static void DrawSilhouette(Handle_Graphic3d_AspectFillArea3d fill, ViewerEdgeStyle edges)
    {
        using var color = edges.Color.ToNative();
        fill.SetDrawSilhouette(true);
        fill.SetEdgeColor(color);
        fill.SetEdgeWidth(edges.Width);
    }

    public void SetTransparency(double transparency)
    {
        if (!double.IsFinite(transparency) || transparency is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(transparency), "Viewer transparency must be a finite value in the inclusive range 0 to 1.");
        Viewer.EnsurePresentation(this);
        Viewer.Context.SetTransparency(Interactive, transparency, false);
        rootTransparency = transparency;
    }

    public void SetDisplayMode(ViewerDisplayMode displayMode)
    {
        if (!Enum.IsDefined(displayMode)) throw new ArgumentOutOfRangeException(nameof(displayMode));
        Viewer.EnsurePresentation(this);
        Viewer.Context.SetDisplayMode(Interactive, (int)displayMode, false);
    }

    public void SetOverlay(bool enabled)
    {
        Viewer.EnsurePresentation(this);
        Viewer.Context.SetZLayer(Interactive, enabled ? NativeViewer.ZLayerTopmost : NativeViewer.ZLayerDefault);
    }

    /// <summary>Draws the object whole whatever section planes the view clips with (an empty plane list that overrides the view's).</summary>
    public void SetUnclipped()
    {
        Viewer.EnsurePresentation(this);
        using var planes = Handle_Graphic3d_SequenceOfHClipPlane.Create();
        planes.SetOverrideGlobal(true);
        Interactive.SetClipPlanes(planes);
    }

    /// <summary>Null activates whole-object selection; a kind activates Handle_AIS_Shape::SelectionMode(kind) only.</summary>
    public void SetSelectionKind(TopAbs_ShapeEnum? kind)
    {
        if (kind is { } value && !Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (kind == TopAbs_ShapeEnum.TopAbs_SHAPE) throw new ArgumentOutOfRangeException(nameof(kind));
        Viewer.EnsurePresentation(this);
        Viewer.Context.Deactivate(Interactive);
        int mode = kind is { } selected ? Handle_AIS_Shape.SelectionMode(selected) : 0;
        Viewer.Context.Activate(Interactive, mode, true);
    }

    /// <summary>Takes away every selection mode: a click and the pointer go through to what is behind (2026-12-09: the component preview).</summary>
    public void SetUnselectable()
    {
        Viewer.EnsurePresentation(this);
        Viewer.Context.Deactivate(Interactive);
    }

    /// <summary>
    /// Activates the selection of several kinds of subshape at once, so that a click picks whichever is under it (an edge wins
    /// over the face it bounds, as OCCT ranks them).
    /// </summary>
    public void SetSelectionKinds(IReadOnlyList<TopAbs_ShapeEnum> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        if (kinds.Count == 0) throw new ArgumentException("At least one kind of subshape is selected.", nameof(kinds));
        foreach (var kind in kinds)
            if (!Enum.IsDefined(kind) || kind == TopAbs_ShapeEnum.TopAbs_SHAPE) throw new ArgumentOutOfRangeException(nameof(kinds));
        Viewer.EnsurePresentation(this);
        Viewer.Context.Deactivate(Interactive);
        foreach (var kind in kinds.Distinct()) Viewer.Context.Activate(Interactive, Handle_AIS_Shape.SelectionMode(kind), true);
    }

    public void SetSubshapeColor(TopoDS_Shape subshape, ViewerColor color)
    {
        Viewer.EnsurePresentation(this);
        ValidateSubshape(subshape);
        using var native = color.ToNative();
        Native.SetCustomColor(subshape, native);
        Record(subshape).Color = color;
        KeepEdgeColor();
        Viewer.Context.Redisplay(Interactive, false);
    }

    public void SetSubshapeTransparency(TopoDS_Shape subshape, double transparency)
    {
        if (!double.IsFinite(transparency) || transparency is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(transparency), "Viewer subshape transparency must be from 0 through 1.");
        Viewer.EnsurePresentation(this);
        ValidateSubshape(subshape);
        Native.SetCustomTransparency(subshape, transparency);
        Record(subshape).Transparency = transparency;
        Viewer.Context.Redisplay(Interactive, false);
    }

    public void SetSubshapeWidth(TopoDS_Shape subshape, double width)
    {
        if (!double.IsFinite(width) || width <= 0 || width > 1000)
            throw new ArgumentOutOfRangeException(nameof(width), "Viewer subshape width must be finite, positive, and no greater than 1000.");
        Viewer.EnsurePresentation(this);
        ValidateSubshape(subshape);
        Native.SetCustomWidth(subshape, width);
        Record(subshape).Width = width;
        Viewer.Context.Redisplay(Interactive, false);
    }

    private bool RemoveOverrideKey(TopoDS_Shape subshape)
    {
        foreach (var key in subshapeOverrides.Keys)
        {
            if (!TopologyIdentityComparer.Instance.Equals(key, subshape)) continue;
            subshapeOverrides.Remove(key);
            key.Dispose();
            return true;
        }
        return false;
    }

    private void ClearOverrideKeys()
    {
        foreach (var key in subshapeOverrides.Keys) key?.Dispose();
        subshapeOverrides.Clear();
    }

    public void ClearSubshapeOverrides(TopoDS_Shape subshape)
    {
        Viewer.EnsurePresentation(this);
        ValidateSubshape(subshape);
        if (Source is not null && IsSourceInstance)
        {
            if (!RemoveOverrideKey(subshape)) return;
            RestyleFromSource();
            return;
        }
        Native.UnsetCustomAspects(subshape, true);
        RemoveOverrideKey(subshape);
        Viewer.Context.Redisplay(Interactive, false);
    }

    public void ClearAllSubshapeOverrides()
    {
        Viewer.EnsurePresentation(this);
        if (Source is not null && IsSourceInstance)
        {
            // Source instances keep the copied document styles; only review overrides are dropped.
            if (subshapeOverrides.Count == 0) return;
            ClearOverrideKeys();
            RestyleFromSource();
            return;
        }
        Native.ClearCustomAspects();
        ClearOverrideKeys();
        Viewer.Context.Redisplay(Interactive, false);
    }

    /// <summary>Re-applies source styles, then the root and subshape review overrides recorded on this instance.</summary>
    internal void RestyleFromSource()
    {
        if (Source is null) return;
        Native.ClearCustomAspects();
        Source.ApplyStyles(Native);
        if (rootColor is { } color) { using var native = color.ToNative(); Viewer.Context.SetColor(Interactive, native, false); }
        if (rootTransparency is { } transparency) Viewer.Context.SetTransparency(Interactive, transparency, false);
        foreach (var (shape, values) in subshapeOverrides)
        {
            if (values.Color is { } subColor) { using var native = subColor.ToNative(); Native.SetCustomColor(shape, native); }
            if (values.Transparency is { } subTransparency) Native.SetCustomTransparency(shape, subTransparency);
            if (values.Width is { } width) Native.SetCustomWidth(shape, width);
        }
        KeepEdgeColor();
        Viewer.Context.Redisplay(Interactive, false);
    }

    private Overrides Record(TopoDS_Shape subshape)
    {
        if (!subshapeOverrides.TryGetValue(subshape, out var values))
        {
            values = new Overrides();
            subshapeOverrides.Add(new TopoDS_Shape(subshape), values);
        }
        return values;
    }

    private void ValidateSubshape(TopoDS_Shape subshape)
    {
        NativeViewer.RequireShape(subshape);
        using var root = Native.Shape();
        if (!ViewerTopology.Contains(root, subshape))
            throw new ArgumentException("The supplied topology is not a member of the presentation shape.", nameof(subshape));
    }

    public void Dispose() => Viewer.Remove(this);

    internal void MarkRemoved()
    {
        if (IsRemoved) return;
        IsRemoved = true;
        Interactive.Dispose();
        foreach (var key in subshapeOverrides.Keys) key?.Dispose();
        subshapeOverrides.Clear();
    }
}

/// <summary>Detected topology copied from the AIS context; the shape is owned by this item.</summary>
public sealed class ViewerDetectionItem : IDisposable
{
    internal ViewerDetectionItem(ViewerPresentation presentation, TopoDS_Shape shape) { Presentation = presentation; Shape = shape; }
    public ViewerPresentation Presentation { get; }
    public TopoDS_Shape Shape { get; }
    public void Dispose() => Shape.Dispose();
}

/// <summary>Selected topology copied from the AIS context; the shape is owned by this item.</summary>
public sealed class ViewerSelectionItem : IDisposable
{
    internal ViewerSelectionItem(ViewerPresentation presentation, TopoDS_Shape shape) { Presentation = presentation; Shape = shape; }
    public ViewerPresentation Presentation { get; }
    public TopoDS_Shape Shape { get; }
    public void Dispose() => Shape.Dispose();
}

internal static class ViewerTopology
{
    /// <summary>Original containment test: root IsSame or an explorer member of the subshape's kind IsSame.</summary>
    public static bool Contains(TopoDS_Shape root, TopoDS_Shape subshape)
    {
        if (root.IsSame(subshape)) return true;
        using var explorer = new TopExp_Explorer(root, subshape.ShapeType());
        for (; explorer.More(); explorer.Next())
        {
            using var current = explorer.Current();
            if (current.IsSame(subshape)) return true;
        }
        return false;
    }
}

/// <summary>TopoDS_Shape IsSame identity (TShape and location, orientation ignored) for managed dictionaries.</summary>
internal sealed class TopologyIdentityComparer : IEqualityComparer<TopoDS_Shape>
{
    public static readonly TopologyIdentityComparer Instance = new();
    public bool Equals(TopoDS_Shape? x, TopoDS_Shape? y) => ReferenceEquals(x, y) || x is not null && y is not null && x.IsSame(y);
    public int GetHashCode(TopoDS_Shape shape) => shape.ShapeType().GetHashCode();
}
