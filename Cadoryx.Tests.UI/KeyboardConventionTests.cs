using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Static checks of the usual Windows keyboard conventions: Esc cancels or closes an editor window, and the main
/// window answers the standard file and history shortcuts that its File menu advertises.
/// </summary>
public sealed class KeyboardConventionTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static string WpfPath(string relative,[CallerFilePath] string source="")=>
        Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf",relative);

    // SketchEditorWindow handles Esc itself: it first cancels the gesture in progress, then the editor.
    public static TheoryData<string> EditorWindows=>new()
    {
        "AssemblyRepetitionEditorWindow","ConfigurationEditorWindow","ContourLocalEditorWindow","DatumEditorWindow",
        "ExtrusionEditorWindow","FaceFeatureEditorWindow","GuidedEditorWindow","HoleEditorWindow","LocalFeatureWindow",
        "MechanismEditorWindow","ParameterEditorWindow","RepetitionEditorWindow","SheetMetalEditorWindow",
        "SketchNativeProjectionWindow","SketchRegionSourceSelectionWindow","StandardPartWindow","SurfaceEditorWindow",
        "WeldmentEditorWindow",
    };

    [Theory][MemberData(nameof(EditorWindows))]
    public void EscapeRunsTheWindowsCancelOrCloseButton(string view)
    {
        var buttons=XDocument.Load(WpfPath(Path.Combine("Views",view+".xaml"))).Descendants(Presentation+"Button")
            .Where(b=>(string?)b.Attribute("Command") is "{Binding CancelCommand}" or "{Binding CloseCommand}").ToList();
        Assert.Single(buttons);
        Assert.Equal("True",(string?)buttons[0].Attribute("IsCancel"));
    }

    [Theory]
    [InlineData("N","Control","NewCommand")]
    [InlineData("O","Control","OpenFileCommand")]
    [InlineData("S","Control","SaveCommand")]
    [InlineData("S","Control+Shift","SaveAsCommand")]
    [InlineData("Z","Control","UndoCommand")]
    [InlineData("Y","Control","RedoCommand")]
    [InlineData("Z","Control+Shift","RedoCommand")]
    public void MainWindowAnswersTheStandardShortcut(string key,string modifiers,string command)
    {
        var bindings=XDocument.Load(WpfPath("MainWindow.xaml")).Descendants(Presentation+"KeyBinding");
        Assert.Contains(bindings,b=>(string?)b.Attribute("Key")==key&&(string?)b.Attribute("Modifiers")==modifiers&&
            (string?)b.Attribute("Command")=="{Binding "+command+"}");
    }

    [Fact]
    public void FileMenuShowsTheShortcutsTheWindowBinds()
    {
        var window=XDocument.Load(WpfPath("MainWindow.xaml"));
        var bound=window.Descendants(Presentation+"KeyBinding")
            .Select(b=>((string)b.Attribute("Command")!,Gesture((string)b.Attribute("Modifiers")!,(string)b.Attribute("Key")!))).ToHashSet();
        var shown=window.Descendants(Presentation+"MenuItem").Where(m=>m.Attribute("InputGestureText") is not null).ToList();
        Assert.NotEmpty(shown);
        Assert.All(shown,m=>Assert.Contains(((string)m.Attribute("Command")!,(string)m.Attribute("InputGestureText")!),bound));
    }

    private static string Gesture(string modifiers,string key)=>modifiers.Replace("Control","Ctrl",StringComparison.Ordinal)+"+"+key;
}
