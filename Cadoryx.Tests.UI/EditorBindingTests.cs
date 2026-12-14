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

    /// <summary>
    /// Every view under Cadoryx.wpf/Views whose data context is a view model (2026-12-05: every one, not only the editor windows;
    /// "绑定错误的要修正，都要设置好 d:DataContext"). <see cref="EveryViewIsListed"/> fails when a new view is in neither list.
    /// </summary>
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
        {"ExplodedViewEditorWindow",typeof(ExplodedViewEditorViewModel)},
        {"PdmVaultWindow",typeof(PdmVaultViewModel)},
        {"FaceFeatureEditorWindow",typeof(FaceFeatureEditorViewModel)},
        {"GuidedEditorWindow",typeof(GuidedEditorViewModel)},
        {"RepetitionEditorWindow",typeof(RepetitionEditorViewModel)},
        {"AssemblyRepetitionEditorWindow",typeof(AssemblyRepetitionEditorViewModel)},
        {"DatumEditorWindow",typeof(DatumEditorViewModel)},
        {"DatumAxisEditorPanel",typeof(DatumEditorViewModel)},
        {"DatumPointEditorPanel",typeof(DatumEditorViewModel)},
        {"HoleEditorWindow",typeof(HoleEditorViewModel)},
        {"ThreadFeatureEditorWindow",typeof(ThreadFeatureEditorViewModel)},
        {"ContourLocalEditorWindow",typeof(ContourLocalEditorViewModel)},
        {"LocalFeatureWindow",typeof(LocalFeatureViewModel)},
        {"ParameterEditorWindow",typeof(ParameterEditorViewModel)},
        {"HistoryQueryWindow",typeof(HistoryQueryViewModel)},
        {"DeliveryWindow",typeof(DeliveryViewModel)},
        {"CustomPropertiesWindow",typeof(CustomPropertiesViewModel)},
        {"SketchEditorWindow",typeof(SketchEditorViewModel)},
        {"SketchNativeProjectionWindow",typeof(SketchNativeProjectionPickerViewModel)},
        {"SketchRegionSourceSelectionWindow",typeof(SketchRegionSourceSelectionViewModel)},
        {"TechnicalDrawingWindow",typeof(CadDocumentViewModel)},
        {"MainRibbonView",typeof(MainWindowViewModel)},
        {"MainStatusBarView",typeof(MainWindowViewModel)},
        {"StartPageView",typeof(MainWindowViewModel)},
        {"ViewportView",typeof(CadDocumentViewModel)},
        {"ViewportPane",typeof(CadDocumentViewModel)},
        {"DocumentReviewView",typeof(DocumentReviewViewModel)},
        {"InstancePlacementView",typeof(InstancePlacementViewModel)},
        {"AssemblyConstraintsView",typeof(AssemblyConstraintsViewModel)},
        {"AssemblyMateOptionsView",typeof(AssemblyMateOptionsViewModel)},
        {"ComponentInsertionView",typeof(ComponentInsertionViewModel)},
        {"DatumToolView",typeof(DatumToolViewModel)},
        {"SheetMetalConversionToolView",typeof(SheetMetalConversionToolViewModel)},
        {"SketchedBendToolView",typeof(SketchedBendToolViewModel)},
        {"EdgeFlangeToolView",typeof(SheetMetalEdgeFlangeToolViewModel)},
        {"SectionSettingsWindow",typeof(SectionCapSettingsViewModel)},
        {"TextPromptWindow",typeof(TextPromptViewModel)},
        {"Toolboxes/ModelTreeToolboxView",typeof(ModelTreeToolboxViewModel)},
        {"Toolboxes/PropertiesToolboxView",typeof(PropertiesToolboxViewModel)},
        {"Toolboxes/ModelingToolboxView",typeof(PropertiesToolboxViewModel)},
        {"Toolboxes/ReviewToolboxView",typeof(ReviewToolboxViewModel)},
        {"Toolboxes/BomToolboxView",typeof(BomToolboxViewModel)},
        {"Toolboxes/MessagesToolboxView",typeof(MessagesToolboxViewModel)},
        {"Toolboxes/CommandLineToolboxView",typeof(CommandLineToolboxViewModel)},
        {"Toolboxes/AiAssistantToolboxView",typeof(AiAssistantToolboxViewModel)},
        {"Toolboxes/AiAssistantSettingsWindow",typeof(AiAssistantToolboxViewModel)},
        {"Settings/ApplicationSettingsView",typeof(Cadoryx.ViewModels.Settings.ApplicationSettingsViewModel)},
        {"Settings/ApplicationSettingsWindow",typeof(Cadoryx.ViewModels.Settings.ApplicationSettingsViewModel)},
        {"Settings/DocumentSettingsWindow",typeof(Cadoryx.ViewModels.Settings.DocumentSettingsViewModel)},
        {"Settings/RadialMenuSettingsView",typeof(Cadoryx.ViewModels.Settings.RadialMenuApplicationSettingsViewModel)},
        {"Settings/ShortcutsSettingsView",typeof(Cadoryx.ViewModels.Settings.ShortcutsApplicationSettingsViewModel)},
        {"Dialogs/DocumentResourcesDialog",typeof(DocumentResourcesViewModel)},
        {"Dialogs/MaterialAppearanceEditor",typeof(DocumentResourcesViewModel)},
        {"Dialogs/RecoveryDialog",typeof(RecoveryCenterViewModel)},
    };

    /// <summary>
    /// The views whose data context is a type of the application itself: a dialog that is its own model, the notification. This
    /// project does not load the application (it is an exe with the native viewer), so here they are checked by name, and their
    /// binding paths are resolved where the application is loaded: this file is compiled into Cadoryx.Tests.Window too.
    /// </summary>
    public static TheoryData<string,string> AppViews=>new()
    {
        {"Dialogs/ConfirmationDialog","Cadoryx.wpf.Views.Dialogs.ConfirmationDialog"},
        {"Dialogs/ExportOptionsDialog","Cadoryx.wpf.Views.Dialogs.ExportOptionsDialog"},
        {"Dialogs/ImportOptionsDialog","Cadoryx.wpf.Views.Dialogs.ImportOptionsDialog"},
        {"Dialogs/MessageDialog","Cadoryx.wpf.Views.Dialogs.MessageDialog"},
        {"Dialogs/ProgressDialog","Cadoryx.wpf.Views.Dialogs.ProgressDialog"},
        {"Dialogs/UnsavedDocumentsDialog","Cadoryx.wpf.Views.Dialogs.UnsavedDocumentsDialog"},
        {"Notifications/CadNotification","Cadoryx.wpf.Views.Toasts.NotificationModel"},
    };

    private const string Application="Cadoryx.wpf";
    private static void DeclaresDesignContext(XElement root)
    {
        Assert.Contains("d",root.Attribute(XNamespace.Get("http://schemas.openxmlformats.org/markup-compatibility/2006")+"Ignorable")?.Value??"");
        // Templates that bind to their DataContext need a DataType for the designer; keyed visual templates (icons) only bind to their control.
        static bool UsesDataContext(XElement template)=>template.Descendants().SelectMany(e=>e.Attributes()).Any(a=>a.Value.TrimStart().StartsWith("{Binding",StringComparison.Ordinal)&&
            !a.Value.Contains("RelativeSource",StringComparison.Ordinal)&&!a.Value.Contains("ElementName",StringComparison.Ordinal));
        Assert.All(root.Descendants(Presentation+"DataTemplate").Where(UsesDataContext),t=>Assert.NotNull(t.Attribute("DataType")));
    }

#if !CADORYX_APP_TESTS
    [Fact]
    public void EveryViewIsListed()
    {
        string views=Path.GetDirectoryName(XamlPath("x"))!;
        var files=Directory.EnumerateFiles(views,"*.xaml",SearchOption.AllDirectories)
            .Select(f=>Path.GetRelativePath(views,f).Replace('\\','/')[..^".xaml".Length]).Order(StringComparer.Ordinal).ToArray();
        var listed=Views.Select(row=>(string)row[0]).Concat(AppViews.Select(row=>(string)row[0])).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(files,listed);
    }

    [Theory][MemberData(nameof(Views))]
    public void TheViewDeclaresItsDesignTimeDataContext(string view,Type model)
    {
        var root=XDocument.Load(XamlPath(view)).Root!;
        var declared=root.Attribute(Design+"DataContext")?.Value;
        Assert.NotNull(declared);
        Assert.Equal(model,ResolveType(root,DesignInstance().Match(declared!).Groups["type"].Value));
        DeclaresDesignContext(root);
    }

    [Theory][MemberData(nameof(AppViews))]
    public void TheApplicationsOwnViewDeclaresItsDesignTimeDataContext(string view,string model)
    {
        var root=XDocument.Load(XamlPath(view)).Root!;
        var declared=root.Attribute(Design+"DataContext")?.Value;
        Assert.NotNull(declared);
        Assert.Equal(model,QualifiedName(root,DesignInstance().Match(declared!).Groups["type"].Value).Name);
        DeclaresDesignContext(root);
    }

    [Theory][MemberData(nameof(Views))]
    public void EveryBindingPathResolvesOnItsDataContext(string view,Type model)
    {var errors=BindingErrors(view,model);Assert.True(errors.Count==0,string.Join(Environment.NewLine,errors));}
#else
    [Theory][MemberData(nameof(AppViews))]
    public void EveryBindingPathOfTheApplicationsOwnViewResolves(string view,string model)
    {
        var type=Assembly.Load(Application).GetType(model,throwOnError:true)!;
        var root=XDocument.Load(XamlPath(view)).Root!;
        Assert.Equal(type,ResolveType(root,DesignInstance().Match(root.Attribute(Design+"DataContext")!.Value).Groups["type"].Value));
        var errors=BindingErrors(view,type);Assert.True(errors.Count==0,string.Join(Environment.NewLine,errors));
    }
#endif

    /// <summary>The binding paths of a view that do not exist on the type that is their data context there.</summary>
    private static List<string> BindingErrors(string view,Type model)
    {
        var root=XDocument.Load(XamlPath(view)).Root!;
        var errors=new List<string>();int checkedPaths=0;
        // The data context of each element's content, as found on the way down: a binding to an ancestor's data context reads it.
        var contexts=new Dictionary<XElement,Type?>();
        void Visit(XElement element,Type? context)
        {
            if(element.Attribute(Design+"DataContext")?.Value is {} design)context=ResolveType(root,DesignInstance().Match(design).Groups["type"].Value);
            if(element.Name==Presentation+"DataTemplate"||element.Name==Presentation+"HierarchicalDataTemplate")
                context=element.Attribute("DataType")?.Value is {} dataType?ResolveType(root,TypeMarkup().Match(dataType).Groups["type"].Value):RowType(element,context);
            else if(element.Parent?.Name.LocalName.EndsWith(".Columns",StringComparison.Ordinal)==true)context=RowType(element,context);
            // The style of an item's container is applied to the container, whose data context is the item.
            else if(element.Parent?.Name.LocalName.EndsWith(".ItemContainerStyle",StringComparison.Ordinal)==true)context=RowType(element,context);
            // DataContext="{Binding X}" is resolved against the outer context; the element's other bindings and its content use X.
            var outer=context;
            if(element.Attribute("DataContext")?.Value is {} dataContext&&BindingMarkup().Match(dataContext.Trim()) is {Success:true} switched&&
                !switched.Groups["args"].Value.Contains("RelativeSource",StringComparison.Ordinal)&&!switched.Groups["args"].Value.Contains("ElementName",StringComparison.Ordinal))
                context=ResolvePath(PathOf(switched.Groups["args"].Value),context,out _);
            contexts[element]=context;
            foreach(var attribute in element.Attributes())
            {
                if(BindingMarkup().Match(attribute.Value.Trim()) is not {Success:true} binding)continue;
                checkedPaths++;Check(element,attribute.Name.LocalName,binding.Groups["args"].Value,attribute.Name.LocalName=="DataContext"?outer:context);
            }
            if(element.Name==Presentation+"Binding"&&element.Attribute("Path")?.Value is {} path){checkedPaths++;Check(element,"Binding",path,context);}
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
                if(ancestor.Length==0)return;
                // An ancestor that is a framework control is found in the tree at run time (a template's parent, an item's container),
                // not among the XAML's elements: only what such a binding reads of the ancestor's data context is looked at.
                if(!ancestor.Contains(':')&&!path.StartsWith("DataContext.",StringComparison.Ordinal))return;
                // The root element is written as its base class; it is the ancestor when its x:Class is the type asked for.
                string wanted=ancestor.Split(':').Last();
                var owner=element.Ancestors().FirstOrDefault(a=>a.Name.LocalName==wanted||a==root&&((string?)a.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml")+"Class"))?.EndsWith("."+wanted,StringComparison.Ordinal)==true);
                if(owner is null){errors.Add($"{element.Name.LocalName}.{attribute}: no ancestor {ancestor}");return;}
                if(path.StartsWith("DataContext.",StringComparison.Ordinal)){context=contexts.GetValueOrDefault(owner,model);path=path["DataContext.".Length..];}
                // A property of the ancestor itself: checked when the ancestor is a type of ours (a dialog that binds its own parts
                // to its own properties); a framework control's properties are not this test's business.
                else if(ancestor.Contains(':')&&path!="DataContext"){if(TryResolveType(root,ancestor) is {} own)context=own;else return;}
                else return;
            }
            if(context is null)return;
            ResolvePath(path,context,out var missing);
            if(missing is not null)errors.Add($"{element.Name.LocalName}.{attribute}=\"{path}\": {missing}");
        }
        Visit(root,model);
        // A view without a single binding has nothing to resolve; any other must have had its paths looked at.
        if(root.DescendantsAndSelf().SelectMany(e=>e.Attributes()).Any(a=>a.Value.TrimStart().StartsWith("{Binding",StringComparison.Ordinal)))Assert.True(checkedPaths>0);
        return errors;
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

    /// <summary>The full type name and the assembly that "prefix:Name" stands for, through the root element's clr-namespace declarations.</summary>
    private static (string Name,string Assembly) QualifiedName(XElement root,string qualified)
    {
        var split=qualified.Split(':');Assert.Equal(2,split.Length);
        var ns=root.Attributes().Single(a=>a.IsNamespaceDeclaration&&a.Name.LocalName==split[0]).Value;
        var match=Regex.Match(ns,@"^clr-namespace:(?<ns>[\w.]+)(;assembly=(?<asm>[\w.]+))?$");
        Assert.True(match.Success,$"{split[0]} is not a clr-namespace");
        // A namespace without an assembly is one of the application, whose XAML this is.
        return (match.Groups["ns"].Value+"."+split[1],match.Groups["asm"].Success?match.Groups["asm"].Value:Application);
    }

    /// <summary>As <see cref="ResolveType"/>; null for a type of the application where the application is not loaded (this project's own run).</summary>
    private static Type? TryResolveType(XElement root,string qualified)
    {
        var (name,assembly)=QualifiedName(root,qualified);
        try{return Assembly.Load(assembly).GetType(name,throwOnError:true)!;}
        catch(FileNotFoundException) when(assembly==Application){return null;}
    }

    /// <summary>Resolves "prefix:Name" through the root element's clr-namespace declarations.</summary>
    private static Type ResolveType(XElement root,string qualified)
    {
        var (name,assembly)=QualifiedName(root,qualified);
        return Assembly.Load(assembly).GetType(name,throwOnError:true)!;
    }

#if !CADORYX_APP_TESTS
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
#endif
}
