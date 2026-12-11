using Cadoryx.NativeOcct;
using OCCT;
using Cadoryx.NativeOcct.Xde;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// A viewer-owned shape plus its copied XDE presentation styles. Each displayed instance is an
/// independent Handle_AIS_ColoredShape with its own location, selection owners and review overrides.
/// </summary>
/// <remarks>
/// The retired SDK shared one computed presentation among instances with a native Handle_AIS_ColoredShape
/// subclass. That requires C++ virtual overrides (Compute/ComputeSelection) that the SWIG wrapper
/// does not expose, so instances here compute their own graphics from the same source topology.
/// Visual styling, location and selection semantics are unchanged.
/// </remarks>
public sealed class ViewerSource : IDisposable
{
    private IReadOnlyList<XdePresentationStyle>? styles;
    private bool resourcesReleased;

    internal ViewerSource(NativeViewer viewer, TopoDS_Shape shape, IReadOnlyList<XdePresentationStyle>? styles)
    {
        Viewer = viewer;
        Shape = shape;
        this.styles = styles;
    }

    internal NativeViewer Viewer { get; }
    internal TopoDS_Shape Shape { get; }
    internal bool IsRemoved { get; private set; }

    /// <summary>Replaces source styles from the exact unchanged XDE label and restyles every instance.</summary>
    public void RefreshStyles(XdeLabel label)
    {
        ArgumentNullException.ThrowIfNull(label);
        Viewer.EnsureThread();
        ObjectDisposedException.ThrowIf(IsRemoved, this);
        using (var current = label.Shape)
            if (!current.IsSame(Shape)) throw new ArgumentException("The XDE label no longer has the source topology.", nameof(label));
        var next = label.GetPresentationStyles();
        var previous = styles;
        styles = next;
        DisposeStyles(previous);
        foreach (var instance in Viewer.InstancesOf(this).ToArray()) instance.RestyleFromSource();
    }

    /// <summary>Applies XDE styles exactly as the original XCAFPrs consumer: hidden, curve-first, surface, material, curve.</summary>
    internal void ApplyStyles(Handle_AIS_ColoredShape presentation)
    {
        if (styles is null) return;
        using var root = presentation.Shape();
        foreach (var style in styles)
        {
            var styled = style.Shape;
            if (!ViewerTopology.Contains(root, styled)) continue;
            if (!style.IsVisible) { presentation.SetCustomTransparency(styled, 1.0); continue; }
            var kind = styled.ShapeType();
            bool curveFirst = kind is TopAbs_ShapeEnum.TopAbs_EDGE or TopAbs_ShapeEnum.TopAbs_WIRE;
            XdeColor? color = curveFirst && style.CurveColor is not null ? style.CurveColor
                : style.SurfaceColor ?? style.MaterialColor ?? style.CurveColor;
            if (color is not { } value) continue;
            using var rgb = new Quantity_Color(value.Red, value.Green, value.Blue, Quantity_TypeOfColor.Quantity_TOC_RGB);
            presentation.SetCustomColor(styled, rgb);
            if (value.Alpha < 1.0) presentation.SetCustomTransparency(styled, 1.0 - value.Alpha);
        }
    }

    /// <summary>Releases the creation entry. Existing instances keep the source topology and styles.</summary>
    public void Dispose() => Viewer.RemoveSource(this);

    internal void MarkRemoved() => IsRemoved = true;

    internal void ReleaseResources()
    {
        if (resourcesReleased) return;
        resourcesReleased = true;
        var previous = styles;
        styles = null;
        try { DisposeStyles(previous); }
        finally { Shape.Dispose(); }
    }

    private static void DisposeStyles(IReadOnlyList<XdePresentationStyle>? values)
    {
        if (values is null) return;
        foreach (var value in values) value?.Dispose();
    }
}
