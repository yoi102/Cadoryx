using System.ComponentModel;
using Avalonia.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// A document's 3D view (Cadoryx.wpf/Views/ViewportView.xaml.cs): one pane, or two side by side while the review splits the view; the
/// second pane is made when the split starts and dropped when it ends.
/// </summary>
public partial class ViewportView : UserControl
{
    private CadDocumentViewModel? document;
    public ViewportView()
    {
        InitializeComponent();Loaded+=(_,_)=>Attach();Unloaded+=(_,_)=>Detach();
    }
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if(IsLoaded){Detach();Attach();}
    }
    /// <summary>The second pane while the view is split.</summary>
    internal ViewportPane? SecondaryPane=>SecondPane.Content as ViewportPane;
    private void Attach()
    {
        if(document is not null||DataContext is not CadDocumentViewModel vm||vm.IsDetached)return;
        document=vm;vm.Review.PropertyChanged+=OnReview;vm.Detaching+=OnDetaching;RefreshSplit();
    }
    private void OnDetaching(object? sender,EventArgs e)=>Detach();
    private void Detach()
    {
        if(document is {} vm){vm.Review.PropertyChanged-=OnReview;vm.Detaching-=OnDetaching;}
        SecondPane.Content=null;document=null;
    }
    private void OnReview(object? sender,PropertyChangedEventArgs e){if(e.PropertyName==nameof(DocumentReviewViewModel.SplitView))RefreshSplit();}
    private void RefreshSplit()
    {
        bool split=document?.Review.SplitView==true;
        Root.ColumnDefinitions[2].Width=split?new GridLength(1,GridUnitType.Star):new GridLength(0);
        Root.ColumnDefinitions[1].Width=new(split?5:0);Splitter.IsVisible=split;
        if(split)SecondPane.Content??=new ViewportPane{IsSecondary=true,DataContext=document};
        else SecondPane.Content=null;
    }
}
