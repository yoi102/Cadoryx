using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The messages (Cadoryx.wpf/Views/Toolboxes/MessagesToolboxView.xaml.cs): a new message scrolls into view unless the user has scrolled up to
/// read an older one; after a language change the rows are made again, so the level column is in the new language.
/// </summary>
public partial class MessagesToolboxView : UserControl
{
    private INotifyCollectionChanged? messages;
    private MessagesToolboxViewModel? model;
    private bool scrollPending;

    public MessagesToolboxView()
    {
        InitializeComponent();
        Loaded+=(_,_)=>Attach(DataContext as MessagesToolboxViewModel);
        Unloaded+=(_,_)=>Attach(null);
        DataContextChanged+=(_,_)=>Attach(IsLoaded?DataContext as MessagesToolboxViewModel:null);
    }

    private void Attach(MessagesToolboxViewModel? value)
    {
        if(model is not null)model.PropertyChanged-=OnModelChanged;
        model=value;
        if(model is not null)model.PropertyChanged+=OnModelChanged;
        if(messages is not null)messages.CollectionChanged-=OnMessagesChanged;
        messages=value?.Messages;
        if(messages is not null){messages.CollectionChanged+=OnMessagesChanged;Dispatcher.UIThread.Post(()=>MessagesScroll.ScrollToEnd(),DispatcherPriority.Background);}
    }

    // The level column is translated by a converter, once per row: after a language change (the title changes with it) the rows are drawn again.
    private void OnModelChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName!=nameof(MessagesToolboxViewModel.Title)||model is null)return;
        MessagesList.ItemsSource=null;MessagesList.ItemsSource=model.Messages;
    }

    // A new message scrolls into view, unless the user has scrolled up to read an older one.
    private void OnMessagesChanged(object? sender,NotifyCollectionChangedEventArgs e)
    {
        if(scrollPending||MessagesScroll.Offset.Y<MessagesScroll.Extent.Height-MessagesScroll.Viewport.Height-2)return;
        scrollPending=true;
        Dispatcher.UIThread.Post(()=>{scrollPending=false;if(IsLoaded)MessagesScroll.ScrollToEnd();},DispatcherPriority.Background);
    }
}
