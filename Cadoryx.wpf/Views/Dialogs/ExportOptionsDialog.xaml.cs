using System.IO;
using System.Windows;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.Lang.Strings;
using MaterialDesignThemes.Wpf;
namespace Cadoryx.wpf.Views.Dialogs;
/// <summary>
/// The values of a mesh export (STL, OBJ, 3MF). A STEP or IGES file has none worth a dialog and is written at once
/// (2026-12-06: before, a second dialog with one ticked box, "Only visible objects", was shown after the file was chosen).
/// </summary>
public partial class ExportOptionsDialog
{
    private readonly string path;
    // The values of the last export of this run of the program are offered again (2026-12-06: before, 0.1 mm and 30° came back every time).
    private static double lastLinear=DefaultLinear,lastAngle=DefaultAngle;
    private static bool lastBinary=true,lastVisible=true,lastIncludePmi=true;
    internal const double DefaultLinear=0.1,DefaultAngle=30;
    public CadExportRequest? Request {get;private set;}

    /// <summary>Whether the file is a mesh, whose fineness is asked for; the other formats are exact and are written at once.</summary>
    internal static bool AsksFor(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".stl" or ".obj" or ".3mf";

    /// <summary>The export of an exact format: the visible bodies (hide a body to leave it out). The mesh values are not used by it.</summary>
    internal static CadExportRequest Direct(string path)=>new(path,DefaultLinear,DefaultAngle*Math.PI/180,true,true,true);

    /// <summary>Forgets the values of the last export, for the tests.</summary>
    internal static void ForgetLast(){lastLinear=DefaultLinear;lastAngle=DefaultAngle;lastBinary=true;lastVisible=true;lastIncludePmi=true;}

    public ExportOptionsDialog(string path)
    {
        InitializeComponent();this.path=path;
        var extension=Path.GetExtension(path).ToLowerInvariant();
        // OBJ and 3MF are meshes too: they take the STL tessellation settings, under their own name and without the STL's binary choice.
        bool mesh=AsksFor(path),stl=extension==".stl",step=extension is ".step" or ".stp";
        FormatText.Text=stl?Strings.StlMesh:string.Format("{0}: {1}",Strings.ModelFormat,extension.TrimStart('.').ToUpperInvariant());
        SemanticsText.Text=stl?Strings.StlExportSemantics:Strings.ModelExportSemantics;
        StlSettings.Visibility=mesh?Visibility.Visible:Visibility.Collapsed;
        BinaryCheck.Visibility=stl?Visibility.Visible:Visibility.Collapsed;
        PmiCheck.Visibility=step?Visibility.Visible:Visibility.Collapsed;
        LinearInput.Value=lastLinear;AngleInput.Value=lastAngle;BinaryCheck.IsChecked=lastBinary;VisibleCheck.IsChecked=lastVisible;PmiCheck.IsChecked=lastIncludePmi;
    }
    private void ExportClicked(object sender,RoutedEventArgs e)
    {
        if(LinearInput.Value is not {} linear||AngleInput.Value is not {} angle)return;
        lastLinear=linear;lastAngle=angle;lastBinary=BinaryCheck.IsChecked==true;lastVisible=VisibleCheck.IsChecked==true;lastIncludePmi=PmiCheck.IsChecked==true;
        Request=new(path,linear,angle*Math.PI/180,lastBinary,lastVisible,lastIncludePmi);
        DialogHost.CloseDialogCommand.Execute(bool.TrueString, this);
    }
}
