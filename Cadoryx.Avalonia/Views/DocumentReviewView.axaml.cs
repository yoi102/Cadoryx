using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Panels;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The document's review tools (Cadoryx.wpf/Views/DocumentReviewView.xaml.cs): the section view opens and comes into sight when the section
/// mode starts (from the ribbon, the view's menu or here); its options button opens the section plane options.
/// </summary>
public partial class DocumentReviewView : UserControl
{
    private DocumentReviewViewModel? review;

    public DocumentReviewView()
    {
        InitializeComponent();
        Loaded+=(_,_)=>Attach();
        Unloaded+=(_,_)=>Detach();
        DataContextChanged+=(_,_)=>{if(IsLoaded){Detach();Attach();}};
    }

    private void Attach()
    {
        review=DataContext as DocumentReviewViewModel;
        if(review is null)return;
        review.PropertyChanged+=OnReviewChanged;ShowSectionMode();
    }
    private void Detach(){if(review is not null)review.PropertyChanged-=OnReviewChanged;review=null;}
    private void OnReviewChanged(object? sender,PropertyChangedEventArgs e)
    {if(e.PropertyName==nameof(DocumentReviewViewModel.IsViewportSection))ShowSectionMode();}

    private async void OnSectionSettingsClicked(object? sender,RoutedEventArgs e)
    {
        if(review is {} current)await ReviewWindows.ShowSectionSettingsAsync(current,TopLevel.GetTopLevel(this) as Window??MainWindows.Main);
    }

    private void ShowSectionMode()
    {
        if(review?.IsViewportSection!=true)return;
        SectionExpander.IsExpanded=true;
        Dispatcher.UIThread.Post(()=>{if(IsLoaded&&review?.IsViewportSection==true)SectionExpander.BringIntoView();});
    }
}
