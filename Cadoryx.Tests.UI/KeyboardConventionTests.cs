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

    // SketchEditorWindow handles Esc itself: the gesture, then the drawing tool, then the selection; it never closes the editor.
    public static TheoryData<string> EditorWindows=>new()
    {
        "AssemblyRepetitionEditorWindow","CamEditorWindow","ConfigurationEditorWindow","ContourLocalEditorWindow","DatumEditorWindow",
        "ExtrusionEditorWindow","FaceFeatureEditorWindow","GuidedEditorWindow","HoleEditorWindow","ThreadFeatureEditorWindow","LocalFeatureWindow",
        "MechanismEditorWindow","ParameterEditorWindow","RepetitionEditorWindow","SheetMetalEditorWindow",
        "SketchNativeProjectionWindow","SketchRegionSourceSelectionWindow","StandardPartWindow","SurfaceEditorWindow",
        "WeldmentEditorWindow","StaticStudyWindow","PdmVaultWindow",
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
    [InlineData("A","Control","SelectAllCommand")]
    [InlineData("C","Control","CopyBodiesCommand")]
    [InlineData("V","Control","PasteBodiesCommand")]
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
            .Select(b=>((string)b.Attribute("Command")!,Gesture((string?)b.Attribute("Modifiers"),(string)b.Attribute("Key")!))).ToHashSet();
        var shown=window.Descendants(Presentation+"MenuItem").Where(m=>m.Attribute("InputGestureText") is not null).ToList();
        Assert.NotEmpty(shown);
        Assert.All(shown,m=>Assert.Contains(((string)m.Attribute("Command")!,(string)m.Attribute("InputGestureText")!),bound));
    }

    [Theory]
    [InlineData("D1","Front")][InlineData("D2","Back")][InlineData("D3","Left")][InlineData("D4","Right")]
    [InlineData("D5","Top")][InlineData("D6","Bottom")][InlineData("D7","Axonometric")]
    public void CtrlAndANumberShowsAStandardView(string key,string view)
    {
        var bindings=XDocument.Load(WpfPath("MainWindow.xaml")).Descendants(Presentation+"KeyBinding");
        Assert.Single(bindings,b=>(string?)b.Attribute("Key")==key&&(string?)b.Attribute("Modifiers")=="Control"&&
            (string?)b.Attribute("Command")=="{Binding SetViewCommand}"&&(string?)b.Attribute("CommandParameter")==view);
    }

    // Ribbon tooltips name the same shortcut the window binds; F (fit all) and the numeric keypad's plus and minus (zoom, 2026-12-04) are
    // answered by the viewport itself (ViewportPane.RunViewKey), as the keys the display mode and projection toggles name are.
    [Fact]
    public void RibbonTooltipShortcutsAreTheOnesTheWindowBinds()
    {
        var viewport=new Dictionary<string,(string Command,string? Parameter)>
        {["F"]=("{Binding FitViewCommand}",null),["Num +"]=("{Binding ZoomViewCommand}","In"),["Num -"]=("{Binding ZoomViewCommand}","Out")};
        var hint=XNamespace.Get("clr-namespace:Cadoryx.wpf.Controls")+"ShortcutHint.Gesture";
        var bound=XDocument.Load(WpfPath("MainWindow.xaml")).Descendants(Presentation+"KeyBinding")
            .Select(b=>((string)b.Attribute("Command")!,(string?)b.Attribute("CommandParameter"),Gesture((string?)b.Attribute("Modifiers"),(string)b.Attribute("Key")!)))
            .ToHashSet();
        var hinted=XDocument.Load(WpfPath(Path.Combine("Views","MainRibbonView.xaml"))).Descendants(Presentation+"Button")
            .Where(b=>b.Attribute(hint) is not null).ToList();
        // 2026-12-06: the file commands (in the File menu, with their keys) and the seven view buttons (rows of one list now) left the ribbon.
        Assert.True(hinted.Count>=8,hinted.Count.ToString());
        foreach(var button in hinted)
        {
            var gesture=(string)button.Attribute(hint)!;
            // The search of the commands is the window's own: its button has no command, and its key is in the table of the shortcuts (2026-12-05).
            if(button.Attribute("Command") is null){Assert.Equal("F3",gesture);Assert.Contains(Cadoryx.ViewModels.Services.Platform.Settings.WindowShortcuts.All,s=>s.Command=="SearchCommands"&&s.DefaultKeys=="F3");continue;}
            var command=(string)button.Attribute("Command")!;
            if(viewport.TryGetValue(gesture,out var own)){Assert.Equal(own,(command,(string?)button.Attribute("CommandParameter")));continue;}
            Assert.Contains((command,(string?)button.Attribute("CommandParameter"),gesture.Replace("Ctrl+1","Ctrl+D1").Replace("Ctrl+2","Ctrl+D2")
                .Replace("Ctrl+3","Ctrl+D3").Replace("Ctrl+4","Ctrl+D4").Replace("Ctrl+5","Ctrl+D5").Replace("Ctrl+6","Ctrl+D6").Replace("Ctrl+7","Ctrl+D7")),bound);
        }
    }

    // A key without modifiers (F11) is bound and shown as the key alone.
    private static string Gesture(string? modifiers,string key)=>modifiers is null?key:modifiers.Replace("Control","Ctrl",StringComparison.Ordinal)+"+"+key;
}
