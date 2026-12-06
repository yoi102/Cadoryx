using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.ViewModels.Settings;

namespace Cadoryx.Ava.Views.Settings;

/// <summary>
/// The radial menu page (Cadoryx.wpf/Views/Settings/RadialMenuSettingsView, where GongSolutions' drag and drop did this). An action of the
/// palette dropped on a slot puts it there; a slot dropped on another copies its action; a slot dropped on the centre empties it. The slot
/// or centre under the pointer is outlined while something can be dropped on it.
/// </summary>
public partial class RadialMenuSettingsView : UserControl
{
    internal const string DeleteTargetTag="CadoryxRadialDeleteTarget";
    /// <summary>What is dragged: an action, and the slot it comes from when it is a slot's.</summary>
    internal sealed record RadialDrag(RadialSlotViewModel? Source,RadialActionOption Action);
    internal static readonly DataFormat<RadialDrag> DragFormat=DataFormat.CreateInProcessFormat<RadialDrag>("Cadoryx.RadialDrag");
    private Control? highlighted;

    public RadialMenuSettingsView()
    {
        InitializeComponent();
        // Handled too: a list item takes its press for the selection.
        SlotItems.AddHandler(PointerPressedEvent,OnSlotPressed,RoutingStrategies.Bubble,true);
        ActionPalette.AddHandler(PointerPressedEvent,OnPalettePressed,RoutingStrategies.Bubble,true);
        RadialCanvas.AddHandler(DragDrop.DragOverEvent,OnDragOver);
        RadialCanvas.AddHandler(DragDrop.DragLeaveEvent,(_,_)=>Highlight(null));
        RadialCanvas.AddHandler(DragDrop.DropEvent,OnDrop);
    }

    private async void OnSlotPressed(object? sender,PointerPressedEventArgs e)
    {
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed||Slot(e.Source) is not {} slot)return;
        await StartDragAsync(e,new RadialDrag(slot,slot.SelectedAction),DragDropEffects.Copy|DragDropEffects.Move);
    }
    private async void OnPalettePressed(object? sender,PointerPressedEventArgs e)
    {
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed||(e.Source as StyledElement)?.DataContext is not RadialActionOption action)return;
        await StartDragAsync(e,new RadialDrag(null,action),DragDropEffects.Copy);
    }
    private static async Task StartDragAsync(PointerPressedEventArgs e,RadialDrag drag,DragDropEffects effects)
    {
        var data=new DataTransfer();
        data.Add(DataTransferItem.Create(DragFormat,drag));
        await DragDrop.DoDragDropAsync(e,data,effects);
    }

    private void OnDragOver(object? sender,DragEventArgs e)
    {
        var drag=e.DataTransfer.TryGetValue(DragFormat);
        bool delete=IsDeleteTarget(e);var target=delete?null:Slot(e.Source);
        e.DragEffects=Effects(drag,target,delete);
        Highlight(e.DragEffects==DragDropEffects.None?null:delete?DeleteTarget:SlotBorder(e.Source));
        e.Handled=true;
    }
    private void OnDrop(object? sender,DragEventArgs e)
    {
        Highlight(null);
        var drag=e.DataTransfer.TryGetValue(DragFormat);
        bool delete=IsDeleteTarget(e);
        e.DragEffects=Effects(drag,delete?null:Slot(e.Source),delete);
        Drop(drag,delete?null:Slot(e.Source),delete);
        e.Handled=true;
    }

    /// <summary>What a drop would do: a slot's action moves out of it on the centre, an action is copied onto a slot; nothing elsewhere.</summary>
    internal static DragDropEffects Effects(RadialDrag? drag,RadialSlotViewModel? target,bool onDeleteTarget)=>onDeleteTarget
        ?drag?.Source is null?DragDropEffects.None:DragDropEffects.Move
        :drag is not null&&target is not null?DragDropEffects.Copy:DragDropEffects.None;
    /// <summary>Carries out a drop: the centre empties the slot the drag came from, a slot takes the dragged action.</summary>
    internal static void Drop(RadialDrag? drag,RadialSlotViewModel? target,bool onDeleteTarget)
    {
        if(onDeleteTarget){drag?.Source?.Clear();return;}
        if(drag is not null&&target is not null)target.SelectedAction=drag.Action;
    }
    /// <summary>Whether a point of the preview is on the centre (the delete target), which covers the inner ends of the slots' sectors.</summary>
    internal static bool InDeleteCircle(Point point)
    {
        double dx=point.X-RadialSlotPositionConverter.Center,dy=point.Y-RadialSlotPositionConverter.Center;
        return dx*dx+dy*dy<=RadialSlotPositionConverter.DeleteRadius*RadialSlotPositionConverter.DeleteRadius;
    }

    private bool IsDeleteTarget(DragEventArgs e)
    {
        for(var element=e.Source as StyledElement;element is not null;element=element.Parent)
            if(element is Control {Tag:DeleteTargetTag})return true;
        return InDeleteCircle(e.GetPosition(RadialCanvas));
    }
    private static RadialSlotViewModel? Slot(object? source)=>(source as StyledElement)?.DataContext as RadialSlotViewModel;
    private static Control? SlotBorder(object? source)
    {
        for(var element=source as StyledElement;element is not null;element=element.Parent)
            if(element is Border border&&border.Classes.Contains("RadialSlot"))return border;
        return null;
    }
    private void Highlight(Control? control)
    {
        if(ReferenceEquals(highlighted,control))return;
        highlighted?.Classes.Remove("DropHighlight");
        highlighted=control;
        highlighted?.Classes.Add("DropHighlight");
    }
}
