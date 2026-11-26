using System.Collections.Specialized;
using System.Windows.Threading;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.wpf.Views.Toolboxes;

public partial class MessagesToolboxView
{
    private INotifyCollectionChanged? messages;
    private bool scrollPending;
    public MessagesToolboxView()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach(DataContext as MessagesToolboxViewModel);
        Unloaded += (_, _) => Attach(null);
        DataContextChanged += (_, e) => Attach(IsLoaded ? e.NewValue as MessagesToolboxViewModel : null);
    }
    private void Attach(MessagesToolboxViewModel? model)
    {
        if (messages is not null) messages.CollectionChanged -= OnMessagesChanged;
        messages = model?.Messages;
        if (messages is not null) { messages.CollectionChanged += OnMessagesChanged; MessagesScroll.ScrollToEnd(); }
    }
    // A new message scrolls into view, unless the user has scrolled up to read an older one.
    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (scrollPending || MessagesScroll.VerticalOffset < MessagesScroll.ScrollableHeight - 2) return;
        scrollPending = true;
        Dispatcher.BeginInvoke(() => { scrollPending = false; if (IsLoaded) MessagesScroll.ScrollToEnd(); }, DispatcherPriority.Background);
    }
}
