namespace Cadoryx.wpf.Views;
public partial class DocumentReviewView
{
    private Cadoryx.ViewModels.DocumentReviewViewModel? review;
    public DocumentReviewView()
    {
        InitializeComponent();Loaded+=(_,_)=>Attach();Unloaded+=(_,_)=>Detach();
        DataContextChanged+=(_,_)=>{if(IsLoaded){Detach();Attach();}};
    }
    private void Attach()
    {
        review=DataContext as Cadoryx.ViewModels.DocumentReviewViewModel;
        if(review is null)return;
        review.PropertyChanged+=OnReviewChanged;ShowSectionMode();
    }
    private void Detach(){if(review is not null)review.PropertyChanged-=OnReviewChanged;review=null;}
    private void OnReviewChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {if(e.PropertyName==nameof(Cadoryx.ViewModels.DocumentReviewViewModel.IsViewportSection))ShowSectionMode();}
    private void OnSectionSettingsClicked(object sender,System.Windows.RoutedEventArgs e)
    {if(review is {} current)SectionSettingsWindow.Show(current,System.Windows.Window.GetWindow(this));}
    private void ShowSectionMode()
    {
        if(review?.IsViewportSection!=true)return;
        SectionExpander.IsExpanded=true;
        Dispatcher.BeginInvoke(()=>{if(IsLoaded&&review?.IsViewportSection==true)SectionExpander.BringIntoView();});
    }
}
