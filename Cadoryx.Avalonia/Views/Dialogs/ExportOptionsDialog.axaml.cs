using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Converters;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.Ava.Views.Dialogs;

/// <summary>
/// The values of a mesh export (STL, OBJ, 3MF), and for any format whether hidden bodies are left out (Cadoryx.wpf/Views/Dialogs/
/// ExportOptionsDialog). A STEP or IGES file with nothing hidden has none worth a dialog and is written at once (2026-12-06).
/// </summary>
public partial class ExportOptionsDialog : UserControl
{
    private readonly string path;
    // The values of the last export of this run are offered again (2026-12-06).
    private static double lastLinear=DefaultLinear,lastAngle=DefaultAngle;
    private static bool lastBinary=true,lastVisible=true,lastIncludePmi=true;
    internal const double DefaultLinear=0.1,DefaultAngle=30;
    public CadExportRequest? Request {get;private set;}
    /// <summary>Whether the file is a mesh, whose fineness is asked for; the other formats are exact and are written at once.</summary>
    internal static bool AsksFor(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".stl" or ".obj" or ".3mf";
    /// <summary>The export of an exact format: the visible bodies. The mesh values are not used by it.</summary>
    internal static CadExportRequest Direct(string path)=>new(path,DefaultLinear,DefaultAngle*Math.PI/180,true,true,true);
    internal static void ForgetLast(){lastLinear=DefaultLinear;lastAngle=DefaultAngle;lastBinary=true;lastVisible=true;lastIncludePmi=true;}
    public ExportOptionsDialog():this("model.step"){}
    public ExportOptionsDialog(string path)
    {
        InitializeComponent();this.path=path;
        var extension=Path.GetExtension(path).ToLowerInvariant();
        bool mesh=AsksFor(path),stl=extension==".stl",step=extension is ".step" or ".stp";
        FormatText.Text=stl?Strings.StlMesh:string.Format("{0}: {1}",Strings.ModelFormat,extension.TrimStart('.').ToUpperInvariant());
        SemanticsText.Text=stl?Strings.StlExportSemantics:Strings.ModelExportSemantics;
        StlSettings.IsVisible=mesh;BinaryCheck.IsVisible=stl;PmiCheck.IsVisible=step;
        LinearInput.Value=DoubleDecimalConverter.Written(lastLinear);AngleInput.Value=DoubleDecimalConverter.Written(lastAngle);BinaryCheck.IsChecked=lastBinary;VisibleCheck.IsChecked=lastVisible;PmiCheck.IsChecked=lastIncludePmi;
    }
    private void ExportClicked(object? sender,RoutedEventArgs e)
    {
        if(LinearInput.Value is not {} linear||AngleInput.Value is not {} angle)return;
        lastLinear=(double)linear;lastAngle=(double)angle;lastBinary=BinaryCheck.IsChecked==true;lastVisible=VisibleCheck.IsChecked==true;lastIncludePmi=PmiCheck.IsChecked==true;
        Request=new(path,lastLinear,lastAngle*Math.PI/180,lastBinary,lastVisible,lastIncludePmi);
        DialogHost.CloseDialog(this,bool.TrueString);
    }
    private void CancelClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,bool.FalseString);
}
