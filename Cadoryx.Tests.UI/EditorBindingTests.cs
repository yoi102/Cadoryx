using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// WPF silently ignores a binding to a property that does not exist, so the editor windows are checked statically:
/// every window declares its design-time DataContext, and every binding path is resolved segment by segment against the
/// type that is its DataContext at that point of the XAML tree (the window view model, a DataTemplate's DataType,
/// a DataGrid or ItemsControl row type, or an ancestor reached through RelativeSource).
/// </summary>
public sealed partial class EditorBindingTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Design="http://schemas.microsoft.com/expression/blend/2008";

    [GeneratedRegex(@"^\{Binding(?<args>.*)\}$",RegexOptions.Singleline)]
    private static partial Regex BindingMarkup();
    [GeneratedRegex(@"\{x:Type\s+(?<type>[\w:.]+)\s*\}")]
    private static partial Regex TypeMarkup();
    [GeneratedRegex(@"\{d:DesignInstance\s+(?:Type=)?(?<type>[\w:.]+)")]
    private static partial Regex DesignInstance();

    private static string XamlPath(string view,[CallerFilePath] string source="")=>
        Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views",view+".xaml");

    public static TheoryData<string,Type> Views=>new()
    {
        {"SurfaceEditorWindow",typeof(SurfaceEditorViewModel)},
        {"SheetMetalEditorWindow",typeof(SheetMetalEditorViewModel)},
        {"MechanismEditorWindow",typeof(MechanismEditorViewModel)},
        {"CamEditorWindow",typeof(CamEditorViewModel)},
        {"StaticStudyWindow",typeof(StaticStudyViewModel)},
        {"StandardPartWindow",typeof(StandardPartViewModel)},
        {"ExtrusionEditorWindow",typeof(ExtrusionEditorViewModel)},
        {"WeldmentEditorWindow",typeof(WeldmentEditorViewModel)},
        {"ConfigurationEditorWindow",typeof(ConfigurationEditorViewModel)},
        {"PdmVaultWindow",typeof(PdmVaultViewModel)},
        {"FaceFeatureEditorWindow",typeof(FaceFeatureEditorViewModel)},
        {"GuidedEditorWindow",typeof(GuidedEditorViewModel)},
        {"RepetitionEditorWindow",typeof(RepetitionEditorViewModel)},
        {"AssemblyRepetitionEditorWindow",typeof(AssemblyRepetitionEditorViewModel)},
        {"DatumEditorWindow",typeof(DatumEditorViewModel)},
        {"HoleEditorWindow",typeof(HoleEditorViewModel)},
        {"MainRibbonView",typeof(MainWindowViewModel)},
        {"MainStatusBarView",typeof(MainWindowViewModel)},
        {"StartPageView",typeof(MainWindowViewModel)},
        {"DocumentReviewView",typeof(DocumentReviewViewModel)},
        {"SectionSettingsWindow",typeof(SectionCapSettingsViewModel)},
        {"TextPromptWindow",typeof(TextPromptViewModel)},
        {"Toolboxes/PropertiesToolboxView",typeof(PropertiesToolboxViewModel)},
        {"Toolboxes/ReviewToolboxView",typeof(ReviewToolboxViewModel)},
        {"Toolboxes/MessagesToolboxView",typeof(MessagesToolboxViewModel)},
        {"Toolboxes/CommandLineToolboxView",typeof(CommandLineToolboxViewModel)},
        {"Toolboxes/AiAssistantToolboxView",typeof(AiAssistantToolboxViewModel)},
        {"Settings/ApplicationSettingsView",typeof(Cadoryx.ViewModels.Settings.ApplicationSettingsViewModel)},
    };

    [Theory][MemberData(nameof(Views))]
    public void TheViewDeclaresItsDesignTimeDataContext(string view,Type model)
    {
        var root=XDocument.Load(XamlPath(view)).Root!;
        var declared=root.Attribute(Design+"DataContext")?.Value;
        Assert.NotNull(declared);
        Assert.Equal(model,ResolveType(root,DesignInstance().Match(declared!).Groups["type"].Value));
        Assert.Contains("d",root.Attribute(XNamespace.Get("http://schemas.openxmlformats.org/markup-compatibility/2006")+"Ignorable")?.Value??"");
        // Templates that bind to their DataContext need a DataType for the designer; keyed visual templates (icons) only bind to their control.
        static bool UsesDataContext(XElement template)=>template.Descendants().SelectMany(e=>e.Attributes()).Any(a=>a.Value.TrimStart().StartsWith("{Binding",StringComparison.Ordinal)&&
            !a.Value.Contains("RelativeSource",StringComparison.Ordinal)&&!a.Value.Contains("ElementName",StringComparison.Ordinal));
        Assert.All(root.Descendants(Presentation+"DataTemplate").Where(UsesDataContext),t=>Assert.NotNull(t.Attribute("DataType")));
    }

    [Theory][MemberData(nameof(Views))]
    public void EveryBindingPathResolvesOnItsDataContext(string view,Type model)
    {
        var root=XDocument.Load(XamlPath(view)).Root!;
        var errors=new List<string>();int checkedPaths=0;
        void Visit(XElement element,Type? context)
        {
            if(element.Attribute(Design+"DataContext")?.Value is {} design)context=ResolveType(root,DesignInstance().Match(design).Groups["type"].Value);
            if(element.Name==Presentation+"DataTemplate")
                context=element.Attribute("DataType")?.Value is {} dataType?ResolveType(root,TypeMarkup().Match(dataType).Groups["type"].Value):RowType(element,context);
            else if(element.Parent?.Name.LocalName.EndsWith(".Columns",StringComparison.Ordinal)==true)context=RowType(element,context);
            foreach(var attribute in element.Attributes())
            {
                if(BindingMarkup().Match(attribute.Value.Trim()) is not {Success:true} binding)continue;
                checkedPaths++;Check(element,attribute.Name.LocalName,binding.Groups["args"].Value,context);
            }
            if(element.Name==Presentation+"Binding"&&element.Attribute("Path")?.Value is {} path){checkedPaths++;Check(element,"Binding",path,context);}
            // DataContext="{Binding X}" is resolved against the outer context and becomes the context of the element's content.
            if(element.Attribute("DataContext")?.Value is {} dataContext&&BindingMarkup().Match(dataContext.Trim()) is {Success:true} switched&&
                !switched.Groups["args"].Value.Contains("RelativeSource",StringComparison.Ordinal)&&!switched.Groups["args"].Value.Contains("ElementName",StringComparison.Ordinal))
                context=ResolvePath(PathOf(switched.Groups["args"].Value),context,out _);
            // ItemsSource-backed display paths are plain strings, so check them against the item type too.
            if(element.Attribute("ItemsSource")?.Value is {} items&&BindingMarkup().Match(items.Trim()) is {Success:true} source&&
                ElementType(ResolvePath(PathOf(source.Groups["args"].Value),context,out _)) is {} item)
                foreach(var name in new[]{"DisplayMemberPath","SelectedValuePath"})
                    if(element.Attribute(name)?.Value is {} member&&item.GetProperty(member,BindingFlags.Public|BindingFlags.Instance) is null)
                        errors.Add($"{element.Name.LocalName}.{name}=\"{member}\" is not on {item.Name}");
            foreach(var child in element.Elements())Visit(child,context);
        }
        void Check(XElement element,string attribute,string args,Type? context)
        {
            var parts=SplitArguments(args);
            if(parts.Any(p=>p.StartsWith("ElementName=",StringComparison.Ordinal)||p.StartsWith("Source=",StringComparison.Ordinal)))return;
            var path=PathOf(args);
            if(string.IsNullOrEmpty(path)||path.Contains('(')||path==".")return;
            if(parts.FirstOrDefault(p=>p.StartsWith("RelativeSource=",StringComparison.Ordinal)) is {} relative)
            {
                var ancestor=Regex.Match(relative,@"AncestorType=(?:\{x:Type\s+)?(?<name>[\w:.]+)").Groups["name"].Value;
                if(ancestor.Length==0||!path.StartsWith("DataContext.",StringComparison.Ordinal))return;
                var owner=element.Ancestors().FirstOrDefault(a=>a.Name.LocalName==ancestor.Split(':').Last());
                if(owner is null){errors.Add($"{element.Name.LocalName}.{attribute}: no ancestor {ancestor}");return;}
                context=ContextOf(owner,root,model);path=path["DataContext.".Length..];
            }
            if(context is null)return;
            ResolvePath(path,context,out var missing);
            if(missing is not null)errors.Add($"{element.Name.LocalName}.{attribute}=\"{path}\": {missing}");
        }
        Visit(root,model);
        Assert.True(checkedPaths>0);
        Assert.Empty(errors);
    }

    /// <summary>The DataContext type at <paramref name="target"/>: the nearest template or design-time context above it.</summary>
    private static Type? ContextOf(XElement target,XElement root,Type model)
    {
        Type? context=model;
        foreach(var element in target.AncestorsAndSelf().Reverse())
        {
            if(element.Attribute(Design+"DataContext")?.Value is {} design)context=ResolveType(root,DesignInstance().Match(design).Groups["type"].Value);
            if(element.Name==Presentation+"DataTemplate"&&element.Attribute("DataType")?.Value is {} dataType)context=ResolveType(root,TypeMarkup().Match(dataType).Groups["type"].Value);
        }
        return context;
    }

    /// <summary>Row type of the nearest items control above a DataTemplate or DataGrid column.</summary>
    private static Type? RowType(XElement element,Type? context)
    {
        var owner=element.Ancestors().FirstOrDefault(a=>a.Attribute("ItemsSource") is not null);
        if(owner?.Attribute("ItemsSource")?.Value is not {} items||BindingMarkup().Match(items.Trim()) is not {Success:true} binding)return null;
        return ElementType(ResolvePath(PathOf(binding.Groups["args"].Value),context,out _));
    }

    private static string[] SplitArguments(string args)
    {
        var parts=new List<string>();int depth=0;var current=new System.Text.StringBuilder();
        foreach(char c in args)
        {
            if(c=='{')depth++;else if(c=='}')depth--;
            if(c==','&&depth==0){parts.Add(current.ToString().Trim());current.Clear();continue;}
            current.Append(c);
        }
        if(current.Length>0)parts.Add(current.ToString().Trim());
        return [..parts.Where(p=>p.Length>0)];
    }

    private static string PathOf(string args)
    {
        var parts=SplitArguments(args);
        if(parts.FirstOrDefault(p=>p.StartsWith("Path=",StringComparison.Ordinal)) is {} named)return named["Path=".Length..].Trim();
        return parts.FirstOrDefault() is {} first&&!first.Contains('=')?first.Trim():"";
    }

    private static Type? ResolvePath(string path,Type? context,out string? missing)
    {
        missing=null;var type=context;
        if(type is null||string.IsNullOrEmpty(path))return type;
        foreach(var raw in path.Split('.'))
        {
            var name=raw;bool indexed=name.Contains('[');
            if(indexed)name=name[..name.IndexOf('[')];
            if(type is null||type==typeof(object))return null;
            if(name.Length>0)
            {
                var property=Properties(type).FirstOrDefault(p=>p.Name==name&&p.GetIndexParameters().Length==0);
                if(property is null){missing=$"{type.Name} has no property {name}";return null;}
                type=Nullable.GetUnderlyingType(property.PropertyType)??property.PropertyType;
            }
            if(indexed)type=ElementType(type);
        }
        return type;
    }

    private static IEnumerable<PropertyInfo> Properties(Type type)=>type.IsInterface?
        new[]{type}.Concat(type.GetInterfaces()).SelectMany(t=>t.GetProperties(BindingFlags.Public|BindingFlags.Instance)):
        type.GetProperties(BindingFlags.Public|BindingFlags.Instance|BindingFlags.FlattenHierarchy);

    private static Type? ElementType(Type? type)
    {
        if(type is null||type==typeof(string))return null;
        if(type.IsArray)return type.GetElementType();
        return (type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(IEnumerable<>)?type:
            type.GetInterfaces().FirstOrDefault(i=>i.IsGenericType&&i.GetGenericTypeDefinition()==typeof(IEnumerable<>)))?.GetGenericArguments()[0];
    }

    /// <summary>Resolves "prefix:Name" through the root element's clr-namespace declarations.</summary>
    private static Type ResolveType(XElement root,string qualified)
    {
        var split=qualified.Split(':');Assert.Equal(2,split.Length);
        var ns=root.Attributes().Single(a=>a.IsNamespaceDeclaration&&a.Name.LocalName==split[0]).Value;
        var match=Regex.Match(ns,@"^clr-namespace:(?<ns>[\w.]+)(;assembly=(?<asm>[\w.]+))?$");
        Assert.True(match.Success,$"{split[0]} is not a clr-namespace");
        var assembly=Assembly.Load(match.Groups["asm"].Value);
        return assembly.GetType(match.Groups["ns"].Value+"."+split[1],throwOnError:true)!;
    }

    [Fact]
    public void NewEditorControlsAreBound()
    {
        var surface=File.ReadAllText(XamlPath("SurfaceEditorWindow"));
        Assert.Contains("SelectedValue=\"{Binding FillContinuity}\"",surface);
        Assert.Contains("ItemsSource=\"{Binding Continuities}\"",surface);
        Assert.Contains("{Binding UnfoldKFactor",surface);Assert.Contains("{Binding ExtendFreeBoundary}",surface);
        var sheet=File.ReadAllText(XamlPath("SheetMetalEditorWindow"));
        Assert.Contains("{Binding StartInset",sheet);Assert.Contains("{Binding EndInset",sheet);
        Assert.Contains("{Binding Cutouts",sheet);Assert.Contains("{Binding CloseCorners}",sheet);
        var extrusion=File.ReadAllText(XamlPath("ExtrusionEditorWindow"));
        Assert.Contains("SelectedValue=\"{Binding BackwardTermination}\"",extrusion);Assert.Contains("{Binding BackwardZ}",extrusion);
    }
}
