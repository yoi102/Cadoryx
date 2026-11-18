using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// WPF silently ignores a binding to a property that does not exist, so each editor window's binding paths are
/// checked against the view models it is shown with (the editor and its row/choice item types).
/// </summary>
public sealed partial class EditorBindingTests
{
    [GeneratedRegex(@"\{Binding\s+(?:Path=)?([A-Za-z_][A-Za-z0-9_.]*)")]
    private static partial Regex BindingPath();

    private static string Xaml(string window,[CallerFilePath] string source="")=>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views",window+".xaml"));

    public static TheoryData<string,Type[]> Windows=>new()
    {
        {"SurfaceEditorWindow",[typeof(SurfaceEditorViewModel),typeof(SurfaceBodyChoice)]},
        {"SheetMetalEditorWindow",[typeof(SheetMetalEditorViewModel),typeof(SheetMetalFlangeViewModel)]},
        {"MechanismEditorWindow",[typeof(MechanismEditorViewModel),typeof(MechanismJointViewModel),typeof(MechanismRelationViewModel)]},
        {"StandardPartWindow",[typeof(StandardPartViewModel)]},
    };

    [Theory][MemberData(nameof(Windows))]
    public void EveryBindingPathExistsOnTheEditorViewModels(string window,Type[] models)
    {
        var paths=BindingPath().Matches(Xaml(window)).Select(m=>m.Groups[1].Value)
            .Select(p=>p.StartsWith("DataContext.",StringComparison.Ordinal)?p["DataContext.".Length..]:p)
            .Select(p=>p.Split('.')[0]).Distinct().ToArray();
        Assert.NotEmpty(paths);
        var missing=paths.Where(p=>!models.Any(t=>t.GetProperty(p,BindingFlags.Public|BindingFlags.Instance) is not null)).ToArray();
        Assert.Empty(missing);
    }

    [Fact]
    public void NewEditorControlsAreBound()
    {
        var surface=Xaml("SurfaceEditorWindow");
        Assert.Contains("SelectedValue=\"{Binding FillContinuity}\"",surface);
        Assert.Contains("ItemsSource=\"{Binding Continuities}\"",surface);
        var sheet=Xaml("SheetMetalEditorWindow");
        Assert.Contains("{Binding StartInset",sheet);Assert.Contains("{Binding EndInset",sheet);
    }
}
