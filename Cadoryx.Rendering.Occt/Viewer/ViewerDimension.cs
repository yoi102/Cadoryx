using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>A viewer-owned PrsDim dimension.</summary>
public sealed class ViewerDimension : IDisposable
{
    internal ViewerDimension(NativeViewer viewer, Handle_PrsDim_Dimension native, ViewerDimensionKind kind, ViewerDimensionStyle style)
    { Viewer = viewer; Native = native; Kind = kind; Style = style; }
    internal NativeViewer Viewer { get; }
    internal Handle_PrsDim_Dimension Native { get; }
    internal bool IsRemoved { get; private set; }
    internal bool IsVisible { get; private set; } = true;
    public ViewerDimensionKind Kind { get; }
    public ViewerDimensionStyle Style { get; private set; }

    internal static void Configure(Handle_PrsDim_Dimension dimension, ViewerDimensionKind kind, ViewerDimensionStyle style)
    {
        style.Validate();
        string modelUnits = kind == ViewerDimensionKind.Angle ? style.Units.ModelAngleUnit : style.Units.ModelLengthUnit;
        string displayUnits = kind == ViewerDimensionKind.Angle ? style.Units.DisplayAngleUnit : style.Units.DisplayLengthUnit;
        using (var model = new TCollection_AsciiString(modelUnits)) dimension.SetModelUnits(model);
        using (var shown = new TCollection_AsciiString(displayUnits)) dimension.SetDisplayUnits(shown);
        if (style.CustomValue is { } value) dimension.SetCustomValue(value);
        else dimension.SetComputedValue();
        dimension.SetFlyout(style.Flyout);
        using (var color = style.Color.ToNative()) dimension.SetColor(color);
        dimension.SetWidth(style.LineWidth);
        dimension.SetToUpdate();
    }

    public void UpdateStyle(ViewerDimensionStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        Ensure();
        Configure(Native, Kind, style);
        using (var shared = Native.Share()) using (var interactive = shared.AsAIS_InteractiveObject()) Viewer.Context.Redisplay(interactive, false);
        Style = style;
    }

    public void Show() => SetVisible(true);
    public void Hide() => SetVisible(false);
    private void SetVisible(bool visible)
    {
        Ensure();
        using var shared = Native.Share();
        using var interactive = shared.AsAIS_InteractiveObject();
        if (visible) Viewer.Context.Display(interactive, false); else Viewer.Context.Erase(interactive, false);
        IsVisible = visible;
    }

    private void Ensure() { Viewer.EnsureThread(); ObjectDisposedException.ThrowIf(IsRemoved, this); }

    public void Dispose() { if (!IsRemoved) Viewer.RemoveDimension(this); }

    internal void MarkRemoved()
    {
        if (IsRemoved) return;
        IsRemoved = true;
        Native.Dispose();
    }
}
