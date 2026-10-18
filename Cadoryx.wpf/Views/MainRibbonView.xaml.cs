namespace Cadoryx.wpf.Views;

public partial class MainRibbonView
{
    public MainRibbonView()
    {
        InitializeComponent();
    }
    private void OnMeasureMenuClicked(object sender,System.Windows.RoutedEventArgs e)
    {
        if(sender is not System.Windows.Controls.Button {ContextMenu:{} menu} button||
            DataContext is not Cadoryx.ViewModels.MainWindowViewModel {ActiveDocument:not null})return;
        menu.PlacementTarget=button;menu.IsOpen=true;
    }
}
