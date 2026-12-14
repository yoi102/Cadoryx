using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views.EditorsB;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// Defines and runs static studies (Cadoryx.wpf/Views/StaticStudyWindow.xaml.cs); the picture is the window's own projection of the mesh
/// (<see cref="StudyPlotView"/>), not the modelling 3D view. The study keeps its changes until Save, so the window asks before they are lost.
/// </summary>
public partial class StaticStudyWindow : Window
{
    public StaticStudyViewModel Study {get;}=null!;
    /// <summary>For the XAML loader only; the study is opened with its view model.</summary>
    public StaticStudyWindow(){InitializeComponent();}
    public StaticStudyWindow(StaticStudyViewModel study)
    {
        Study=study;InitializeComponent();ClosePrompt.Attach(this,study);DataContext=study;
        LegendBar.Fill=StudyPlotView.ScaleBrush();Study.PlotChanged+=OnPlot;Study.CloseRequested+=OnClose;Closed+=OnClosed;Loaded+=OnLoaded;
        // A click chooses or releases the face and, on a result, also reads the values there (StaticStudyViewModel.Pick; 2026-12-14).
        PlotView.FacePicked+=(_,face)=>Study.ToggleFace(face);
        PlotView.PointProbed+=(_,world)=>{if(Study.HasResult)Study.ProbePoint(world);};
        Draw();
    }
    private async void OnLoaded(object? sender,RoutedEventArgs e)=>await Study.InitializeAsync();
    /// <summary>Whether the kind of the load ignores the value of this column (a typed value would be dropped without a word).</summary>
    internal static bool Ignores(StaticLoadViewModel load,string? column)=>column switch
    {
        nameof(StaticLoadViewModel.VectorX) or nameof(StaticLoadViewModel.VectorY) or nameof(StaticLoadViewModel.VectorZ)=>!load.HasVector,
        nameof(StaticLoadViewModel.Pressure)=>!load.HasPressure,_=>false
    };
    private void OnLoadCellEdit(object? sender,DataGridBeginningEditEventArgs e)
    {if(e.Row.DataContext is StaticLoadViewModel load&&Ignores(load,e.Column.SortMemberPath))e.Cancel=true;}
    private void OnPlot(object? sender,EventArgs e)=>Draw();
    /// <summary>One shape per face, so that a click finds its face; coloured by value when there is a result.</summary>
    private void Draw()=>PlotView.Show(Study.Plot,Study.Faces.Where(f=>f.IsSelected).Select(f=>f.Face.Index),Study.Glyphs);
    private void OnFit(object? sender,RoutedEventArgs e)=>PlotView.Fit();
    /// <summary>Chooses or releases the face under a point of the picture and, on a result, reads the values there.</summary>
    internal bool Pick(Point point)
    {
        if(PlotView.HitAt(point) is not {} hit)return false;
        Study.Pick(hit.Face,hit.World);
        return true;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosed(object? sender,EventArgs e){Study.PlotChanged-=OnPlot;Study.CloseRequested-=OnClose;await Study.DisposeAsync();}
}

/// <summary>Opens the static studies beside the 3D view, and asks where a result is written.</summary>
public sealed class StaticStudyHost : IStaticStudyHost
{
    public Task ShowAsync(StaticStudyViewModel study)=>EditorWindows.ShowAsync(new StaticStudyWindow(study));
    /// <summary>A CSV or VTK file for the result, as the WPF interface's save dialog gives it, over the open editor.</summary>
    public string? ChooseResultFile(string name)=>CadFileDialogs.Wait(async ()=>
    {
        if(MainWindows.Owner is not TopLevel owner)return null;
        var file=await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName=CadFileDialogs.SafeName(name),DefaultExtension="csv",FileTypeChoices=CadFileDialogs.Types("CSV|*.csv|VTK|*.vtk"),ShowOverwritePrompt=true
        });
        return file?.TryGetLocalPath();
    });
}
