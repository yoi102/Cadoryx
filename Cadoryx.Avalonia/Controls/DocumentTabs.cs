using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cadoryx.Ava.Views;
using Cadoryx.ViewModels;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// The open documents as tabs over their 3D views (the WPF interface's AvalonDock document pane). Every document keeps its view while it is
/// open — the tabs only show and hide them — so switching tabs neither rebuilds a native view nor sends its scene again. While an editor
/// is open the document it works on stays in front: a click on another tab is refused (MainWindowViewModel.ActivateDocument) and undone.
/// </summary>
public sealed class DocumentTabs : UserControl
{
    private readonly StackPanel strip=new(){Orientation=Orientation.Horizontal};
    private readonly Panel views=new();
    private readonly Dictionary<CadDocumentViewModel,(Control Tab,Control View)> open=[];
    private MainWindowViewModel? main;

    public DocumentTabs()
    {
        var scroller=new ScrollViewer{Content=strip,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        AutomationProperties.SetAutomationId(strip,"DocumentTabStrip");
        var root=new DockPanel();DockPanel.SetDock(scroller,Dock.Top);
        root.Children.Add(scroller);root.Children.Add(views);
        Content=root;
    }
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if(main is not null){main.Documents.CollectionChanged-=OnDocumentsChanged;main.PropertyChanged-=OnMainChanged;}
        foreach(var document in open.Keys.ToList())Remove(document);
        main=DataContext as MainWindowViewModel;
        if(main is null)return;
        main.Documents.CollectionChanged+=OnDocumentsChanged;main.PropertyChanged+=OnMainChanged;
        foreach(var document in main.Documents)Add(document);
        ShowActive();
    }
    private void OnDocumentsChanged(object? sender,NotifyCollectionChangedEventArgs e)
    {
        if(main is null)return;
        foreach(var gone in open.Keys.Where(d=>!main.Documents.Contains(d)).ToList())Remove(gone);
        foreach(var document in main.Documents.Where(d=>!open.ContainsKey(d)))Add(document);
        // The order of the tabs is the order of the documents.
        var order=main.Documents.Select(d=>open[d].Tab).ToList();
        if(!strip.Children.SequenceEqual(order)){strip.Children.Clear();foreach(var tab in order)strip.Children.Add(tab);}
        ShowActive();
    }
    private void OnMainChanged(object? sender,PropertyChangedEventArgs e){if(e.PropertyName==nameof(MainWindowViewModel.ActiveDocument))ShowActive();}
    private void Add(CadDocumentViewModel document)
    {
        var view=ViewRegistry.Create(document)??new TextBlock{Text=document.Title};
        view.DataContext=document;view.IsVisible=false;
        views.Children.Add(view);
        var tab=Tab(document);
        strip.Children.Add(tab);
        open[document]=(tab,view);
        document.PropertyChanged+=OnDocumentChanged;
    }
    private void Remove(CadDocumentViewModel document)
    {
        if(!open.Remove(document,out var parts))return;
        document.PropertyChanged-=OnDocumentChanged;
        strip.Children.Remove(parts.Tab);views.Children.Remove(parts.View);
        parts.View.DataContext=null;
    }
    private void OnDocumentChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(sender is CadDocumentViewModel document&&e.PropertyName is nameof(CadDocumentViewModel.Title) or null&&open.TryGetValue(document,out var parts)&&
           parts.Tab is ToggleButton {Content:StackPanel {Children:[_,TextBlock title,..]}})title.Text=document.Title;
    }
    private void ShowActive()
    {
        var active=main?.ActiveDocument;
        foreach(var (document,(tab,view)) in open)
        {
            bool shown=ReferenceEquals(document,active);
            view.IsVisible=shown;
            if(tab is ToggleButton toggle)toggle.IsChecked=shown;
        }
    }
    private Control Tab(CadDocumentViewModel document)
    {
        var title=new TextBlock{Text=document.Title,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=220,VerticalAlignment=VerticalAlignment.Center};
        var close=new Button{Padding=new(2),Margin=new(6,0,0,0),Background=Brushes.Transparent,BorderThickness=new(0),VerticalAlignment=VerticalAlignment.Center,
            Content=new MaterialIcon{Kind=MaterialIconKind.Close,Width=12,Height=12}};
        ToolTip.SetTip(close,Localization.Localizer.Get("Close"));
        AutomationProperties.SetAutomationId(close,"DocumentTabClose");
        // Closing goes through the document, which asks about unsaved changes.
        close.Click+=(_,e)=>{e.Handled=true;Dispatcher.UIThread.Post(()=>document.OnClose());};
        var content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=0};
        content.Children.Add(new MaterialIcon{Kind=MaterialIconKind.CubeOutline,Width=14,Height=14,Margin=new(0,0,5,0),VerticalAlignment=VerticalAlignment.Center});
        content.Children.Add(title);content.Children.Add(close);
        // A tab as the WPF docking theme draws a document's (Themes/Panels.axaml, DocumentTab): a small framed box on the documents' card,
        // grey while it is the document shown; before 2026-12-08 Fluent's toggle, filled with the accent.
        var tab=new ToggleButton{Content=content,Padding=new(8,2),Margin=new(4,3,0,2),CornerRadius=new(3),BorderThickness=new(1),Classes={"DocumentTab"}};
        AutomationProperties.SetName(tab,document.Title);
        tab.Click+=(_,_)=>
        {
            if(main is null)return;
            // While an editor is open the document it works on stays in front.
            if(!main.ActivateDocument(document))Dispatcher.UIThread.Post(ShowActive,DispatcherPriority.Input);
            ShowActive();
        };
        return tab;
    }
    /// <summary>The view of a document (its 3D view) while it is open.</summary>
    internal Control? ViewOf(CadDocumentViewModel document)=>open.TryGetValue(document,out var parts)?parts.View:null;
}
