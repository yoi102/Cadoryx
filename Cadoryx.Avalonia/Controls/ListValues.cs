using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// A drop-down list shows its value again when the value's item comes back into it, as WPF's ComboBox does (2026-12-08). Avalonia's ComboBox
/// keeps its SelectedValue when its items are taken away, but does not select the item of that value when it is added again: a list the view
/// model made again with the same choice showed nothing. Found in the published application's pictures: the Properties panel's layer list
/// was empty after the box was selected, let go and selected again (the panel makes its layer list again for each selection, and the layer,
/// the same as before, is no change the list hears of). The lists whose items are made again (layers, parts, materials, references) are all
/// of this kind; a list with nothing chosen, or whose value has no item, is left as it is.
/// A list bound by its row (SelectedItem) is kept the same way: without a SelectedValueBinding its value is the row, and the rows are records,
/// equal by what they say. Since 2026-12-16 the tool lists of the shown document depend on it (ListValueConverter.Chosen: they no longer tell
/// the document "nothing chosen" when their rows are made again, so the document's same row is no change they would hear of).
/// </summary>
internal static class ListValues
{
    private static bool registered;
    private static readonly ConditionalWeakTable<ComboBox,NotifyCollectionChangedEventHandler> Watched=new();

    /// <summary>Once for the application: every drop-down list, while it is shown, follows its items.</summary>
    public static void Register()
    {
        if(registered)return;
        registered=true;
        Control.LoadedEvent.AddClassHandler<ComboBox>((list,_)=>Watch(list));
        Control.UnloadedEvent.AddClassHandler<ComboBox>((list,_)=>
        {
            if(Watched.TryGetValue(list,out var changed)){list.ItemsView.CollectionChanged-=changed;Watched.Remove(list);}
        });
    }
    private static void Watch(ComboBox list)
    {
        if(Watched.TryGetValue(list,out _))return;
        // After the list itself has taken the change in (its selection is put right first).
        NotifyCollectionChangedEventHandler changed=(_,_)=>Dispatcher.UIThread.Post(()=>Reselect(list));
        Watched.Add(list,changed);
        list.ItemsView.CollectionChanged+=changed;
        Reselect(list);
    }
    /// <summary>Selects the item of the list's value when nothing is selected and the value has an item; the value itself does not change.</summary>
    internal static void Reselect(ComboBox list)
    {
        if(list.SelectedItem is not null||list.SelectedValue is not {} value)return;
        foreach(var item in list.ItemsView)
            if(Equals(ValueOf(list,item),value)){list.SelectedItem=item;return;}
    }
    /// <summary>An item's value as the list takes it: its SelectedValueBinding on the item, or the item itself.</summary>
    private static object? ValueOf(ComboBox list,object? item)
    {
        if(list.SelectedValueBinding is not {} binding)return item;
        var probe=new Control{DataContext=item};
        using(probe.Bind(Control.TagProperty,binding))return probe.Tag;
    }
}
