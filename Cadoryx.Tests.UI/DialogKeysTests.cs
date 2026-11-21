using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>Enter in an editor window confirms, or first previews while confirming still needs a preview.</summary>
public sealed class DialogKeysTests
{
    private sealed class Counter(Func<bool>? can=null) : ICommand
    {
        public int Runs;
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter)=>can?.Invoke()??true;
        public void Execute(object? parameter)=>Runs++;
        public void Changed()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
    }

    private static void Sta(Action body)
    {
        Exception? failure=null;
        var thread=new Thread(()=>{try{body();}catch(Exception e){failure=e;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null)ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);

    [Fact]
    public void EnterPreviewsUntilConfirmIsAvailableThenConfirms()=>Sta(()=>
    {
        bool previewed=false;
        var preview=new Counter();var confirm=new Counter(()=>previewed);
        var field=new TextBox();var notes=new TextBox{AcceptsReturn=true};var other=new Button{Content="Other"};
        var previewButton=new Button{Command=preview};DialogKeys.SetEnterAction(previewButton,DialogEnterAction.Preview);
        var confirmButton=new Button{Command=confirm};DialogKeys.SetEnterAction(confirmButton,DialogEnterAction.Confirm);
        var root=new StackPanel{Children={field,notes,other,previewButton,confirmButton}};

        Assert.True(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,0),(preview.Runs,confirm.Runs));

        previewed=true;confirm.Changed();
        Assert.True(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,1),(preview.Runs,confirm.Runs));

        // Enter stays with a multi-line box and a focused button.
        Assert.False(DialogKeys.Handle(root,notes));
        Assert.False(DialogKeys.Handle(root,other));
        // Hidden or unavailable buttons are not run.
        confirmButton.Visibility=Visibility.Collapsed;previewed=false;confirm.Changed();
        previewButton.IsEnabled=false;
        Assert.False(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,1),(preview.Runs,confirm.Runs));
    });

    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XName EnterAction=XNamespace.Get("clr-namespace:Cadoryx.wpf.Controls")+"DialogKeys.EnterAction";
    private static string ViewPath(string view,[CallerFilePath] string source="")=>
        Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views",view+".xaml");

    // The sketch window keeps its own Enter (solve and preview) handling.
    public static TheoryData<string> PreviewedEditors=>new()
    {
        "AssemblyRepetitionEditorWindow","ContourLocalEditorWindow","DatumEditorWindow","ExtrusionEditorWindow",
        "FaceFeatureEditorWindow","GuidedEditorWindow","HoleEditorWindow","LocalFeatureWindow","ParameterEditorWindow",
        "RepetitionEditorWindow","SheetMetalEditorWindow","SketchRegionSourceSelectionWindow","SurfaceEditorWindow",
        "WeldmentEditorWindow",
    };

    [Theory][MemberData(nameof(PreviewedEditors))]
    public void EditorWindowsMarkTheirPreviewAndConfirmButtonsForEnter(string view)
    {
        var buttons=XDocument.Load(ViewPath(view)).Descendants(Presentation+"Button").ToList();
        string? ActionOf(string command)=>(string?)Assert.Single(buttons,b=>(string?)b.Attribute("Command")==$"{{Binding {command}}}").Attribute(EnterAction);
        Assert.Equal("Preview",ActionOf("PreviewCommand"));
        Assert.Equal("Confirm",ActionOf(view=="SketchRegionSourceSelectionWindow"?"ApplyCommand":"ConfirmCommand"));
    }
}
