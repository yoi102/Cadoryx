using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cadoryx.Ava.Controls;

/// <summary>The icon of a radial menu action (Cadoryx.wpf/Controls/CadoryxRadialActionIcon.cs): the menu's own and its settings'.</summary>
public sealed class CadoryxRadialActionIcon : ContentControl
{
    public static readonly StyledProperty<CadoryxRadialAction> ActionProperty=
        AvaloniaProperty.Register<CadoryxRadialActionIcon,CadoryxRadialAction>(nameof(Action),CadoryxRadialAction.None);

    public CadoryxRadialAction Action
    {
        get=>GetValue(ActionProperty);
        set=>SetValue(ActionProperty,value);
    }

    public CadoryxRadialActionIcon()
    {
        Width=Height=28;
        Padding=new Thickness(0);
        HorizontalAlignment=HorizontalAlignment.Center;
        VerticalAlignment=VerticalAlignment.Center;
        HorizontalContentAlignment=HorizontalAlignment.Center;
        VerticalContentAlignment=VerticalAlignment.Center;
        UseLayoutRounding=true;
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==ActionProperty)Refresh();
    }

    private void Refresh()=>Content=new MaterialIcon
    {
        Kind=KindFor(Action),Width=28,Height=28,IsHitTestVisible=false,
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
        Opacity=Action==CadoryxRadialAction.None?0.35:1
    };

    /// <summary>The icon of an action; the WPF interface looked the names up in its icon set, the same names here (no lookup by name).</summary>
    internal static MaterialIconKind KindFor(CadoryxRadialAction action)=>action switch
    {
        CadoryxRadialAction.Fit=>MaterialIconKind.FitToScreen,CadoryxRadialAction.FocusSelection=>MaterialIconKind.Target,
        // "ViewFront" was no icon: the front view showed the empty slot's circle (seen 2026-12-05).
        CadoryxRadialAction.Top=>MaterialIconKind.ArrowUpBoldBoxOutline,CadoryxRadialAction.Front=>MaterialIconKind.CircleBoxOutline,
        CadoryxRadialAction.Right=>MaterialIconKind.ArrowRightBoldBoxOutline,CadoryxRadialAction.Axonometric=>MaterialIconKind.CubeOutline,
        CadoryxRadialAction.Undo=>MaterialIconKind.Undo,CadoryxRadialAction.Redo=>MaterialIconKind.Redo,
        CadoryxRadialAction.Save=>MaterialIconKind.ContentSaveOutline,CadoryxRadialAction.Isolate=>MaterialIconKind.EyeOutline,
        CadoryxRadialAction.Hide=>MaterialIconKind.EyeOffOutline,CadoryxRadialAction.ShowAll=>MaterialIconKind.EyeCheckOutline,
        CadoryxRadialAction.NewSketch=>MaterialIconKind.PencilOutline,CadoryxRadialAction.Box=>MaterialIconKind.Cube,
        CadoryxRadialAction.Cylinder=>MaterialIconKind.Cylinder,
        // The display modes: the ribbon's icon where the set has it; the wire frame as corners and edges, hidden line as a cube's outline
        // (the ribbon's cube is the axonometric view's here).
        CadoryxRadialAction.Shaded=>MaterialIconKind.BoxShadow,CadoryxRadialAction.Wireframe=>MaterialIconKind.VectorSquare,
        CadoryxRadialAction.HiddenLine=>MaterialIconKind.HexagonOutline,CadoryxRadialAction.XRay=>MaterialIconKind.CubeScan,
        _=>MaterialIconKind.CircleOutline
    };
}
