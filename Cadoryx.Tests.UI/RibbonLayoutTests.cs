using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Static layout checks of the ribbon XAML. A ribbon group's content row is 66 px high: it fits three small 22 px buttons (an icon beside its
/// name) over each other or one large 58 px button with its name under the icon. A group lays large buttons and columns of small ones side by
/// side in a horizontal panel with inner panels, so the height of every nested panel is checked, not only the group's own.
/// </summary>
public sealed class RibbonLayoutTests
{
    private const double ContentRow=66,Small=22,Large=58+2,IconOnly=28+2;
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument Ribbon([CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views","MainRibbonView.xaml"));

    private static IEnumerable<(string Header,XElement Panel)> Groups(XContainer root)=>
        root.Descendants(Presentation+"HeaderedContentControl")
            .Where(g=>((string?)g.Attribute("Style")??"").Contains("RibbonGroup",StringComparison.Ordinal))
            .Select(g=>((string?)g.Attribute("Header")??"?",Content(g)));
    private static XElement Content(XElement element)=>element.Elements().First(e=>!e.Name.LocalName.Contains('.'));

    private static bool IsControl(XElement e)=>e.Name.LocalName is "Button" or "ToggleButton" or "CheckBox" or "RadioButton";
    private static string Style(XElement e)=>(string?)e.Attribute("Style")??"";
    private static bool IsLarge(XElement e)=>Style(e).Contains("RibbonLargeButton",StringComparison.Ordinal)||Style(e).Contains("RibbonModeToggle",StringComparison.Ordinal);
    // A small toggle (2026-12-04: the section fill switch) is a small button that stays down while on.
    private static bool IsSmall(XElement e)=>Style(e).Contains("RibbonSmallButton",StringComparison.Ordinal)||Style(e).Contains("RibbonSmallToggle",StringComparison.Ordinal);

    /// <summary>The height an element takes in its panel, margins included; <paramref name="problems"/> gets the panels that cannot show all their buttons.</summary>
    private static double Height(XElement e,string header,List<string> problems)
    {
        if(IsControl(e))
            return (string?)e.Attribute("Height") is {} h?double.Parse(h,CultureInfo.InvariantCulture)+2:IsLarge(e)?Large:IsSmall(e)?Small:IconOnly;
        var children=e.Elements().Where(c=>!c.Name.LocalName.Contains('.')).ToList();
        switch(e.Name.LocalName)
        {
            case "StackPanel" when (string?)e.Attribute("Orientation")=="Horizontal":
                return children.Count==0?0:children.Max(c=>Height(c,header,problems));
            case "StackPanel":
                return children.Sum(c=>Height(c,header,problems));
            case "UniformGrid":
                int rows=(int?)e.Attribute("Rows")??0,columns=(int?)e.Attribute("Columns")??0;
                if(rows==0||columns==0){problems.Add($"{header}: a UniformGrid without Rows and Columns");return 0;}
                if(children.Count>rows*columns)problems.Add($"{header}: {children.Count} buttons in a {rows}x{columns} grid");
                return rows*children.Select(c=>Height(c,header,problems)).DefaultIfEmpty(0).Max();
            case "WrapPanel":
                problems.Add($"{header}: a WrapPanel moves its buttons out of the row");return 0;
            default:
                return (string?)e.Attribute("Height") is {} height?double.Parse(height,CultureInfo.InvariantCulture):0;
        }
    }

    [Fact]
    public void EveryRibbonGroupShowsAllOfItsButtons()
    {
        var problems=new List<string>();
        foreach(var (header,panel) in Groups(Ribbon()))
            if(Height(panel,header,problems) is var height&&height>ContentRow)problems.Add($"{header}: {height} px in the {ContentRow} px row");
        Assert.Empty(problems);
    }

    /// <summary>Large buttons are only laid out side by side: in a vertical panel or a grid a second one would leave the row.</summary>
    [Fact]
    public void LargeButtonsStandSideBySide()
    {
        var misplaced=Ribbon().Descendants().Where(e=>IsControl(e)&&IsLarge(e)&&e.Parent is {} p&&
            !(p.Name.LocalName=="StackPanel"&&(string?)p.Attribute("Orientation")=="Horizontal")).Select(e=>(string?)e.Attribute("Command")).ToList();
        Assert.Empty(misplaced);
    }

    [Theory]
    [InlineData("SurfaceSew")][InlineData("SurfaceTrim")][InlineData("SurfaceExtend")][InlineData("SurfaceFill")][InlineData("SurfaceRepair")]
    [InlineData("SheetMetal")][InlineData("SheetMetalUnfold")][InlineData("SheetMetalConvert")][InlineData("SketchedBend")][InlineData("SheetMetalEdgeFlange")][InlineData("WeldmentMember")][InlineData("FilletWeld")][InlineData("Configurations")][InlineData("StaticStudy")][InlineData("Sketch3D")][InlineData("Pipe")][InlineData("OffsetFaces")][InlineData("Mechanism")][InlineData("Cam")][InlineData("StandardParts")][InlineData("Loft")][InlineData("Sweep")][InlineData("Helix")][InlineData("Spring")][InlineData("SheetMetalForm")]
    public void ExtendedModelingButtonsAreInTheRibbon(string automationId)
    {
        var button=Ribbon().Descendants(Presentation+"Button").SingleOrDefault(b=>
            (string?)b.Attribute(XName.Get("AutomationProperties.AutomationId"))==automationId);
        Assert.NotNull(button);
        Assert.False(string.IsNullOrEmpty((string?)button.Attribute("Command")));
    }

    private static string Key(XElement control)=>((string?)control.Attribute("Command")??"Click:"+(string?)control.Attribute(XName.Get("AutomationProperties.AutomationId")))+
        ((string?)control.Attribute("CommandParameter") is {} p?" "+p:"");
    private static string Bound(string command,string? parameter)=>"{Binding "+command+"}"+(parameter is null?"":" "+parameter);

    /// <summary>Every command the ribbon offered before the regrouping of 2026-11-27 is still on it, besides the clipboard commands it added then.</summary>
    [Fact]
    public void NoRibbonCommandWasLostInTheRegrouping()
    {
        string[] commands=
        [
            // 2026-12-06: New, Open, Save, Save as, Export and the delivery are in the File menu only (see TheFileCommandsAreInTheFileMenuOnly).
            "OpenTechnicalDrawingCommand","UndoCommand","RedoCommand",
            "ManageResourcesCommand","OpenDocumentSettingsCommand","EditParametersCommand","ConfigurationsCommand","EditDatumsCommand","EditRepetitionsCommand",
            "EditAssemblyRepetitionsCommand","EditHolesCommand","EditExtrusionsCommand","SweepCommand","ShellCommand","DraftCommand","SolidOffsetCommand",
            "PlanarPushPullCommand","DefeatureCommand","OffsetFacesCommand","ContourFilletCommand","ContourChamferCommand","LoftCommand",
            "SurfaceEditCommand Sew","SurfaceEditCommand Trim","SurfaceEditCommand Extend","SurfaceEditCommand Fill","SurfaceEditCommand Repair","SurfaceEditCommand Unfold",
            "SheetMetalCommand","WeldmentCommand Member","WeldmentCommand FilletWeld","WeldmentCommand Sketch3D","WeldmentCommand Pipe",
            "MechanismCommand","StandardPartsCommand","CamCommand","StaticStudyCommand",
            "StartToolCommand Box","StartToolCommand Cylinder","StartToolCommand Sphere","StartToolCommand Cone","StartToolCommand Torus","StartToolCommand Wedge",
            // 2026-12-06: "Fillet / chamfer" (LocalFeatureCommand) left the ribbon; a fillet and a chamfer are the two contour commands above.
            // 2026-12-09: one extrude and one revolve (StartSketchFeatureCommand, below); the polygon pair and the sketch tab's pair are gone.
            "HistoryQueryCommand",
            "NewSketchCommand","SketchOnFaceCommand","ActiveDocument.StartViewportSketchCommand Line","ActiveDocument.StartViewportSketchCommand Arc",
            "ActiveDocument.StartViewportSketchCommand Circle","ActiveDocument.StartViewportSketchCommand Rectangle","ActiveDocument.StartViewportSketchCommand Ellipse",
            "ActiveDocument.StartViewportSketchCommand Spline","EditSketchCommand","DeleteSketchCommand","StartSketchFeatureCommand Extrude","StartSketchFeatureCommand Revolve",
            // 2026-12-06: the seven view buttons are rows of the "Standard views" list (TheStandardViewsAreOneListWithTheirKeys).
            "ActiveDocument.Review.FocusCommand","FitViewCommand","SetDisplayCommand Shaded","SetDisplayCommand Wireframe","SetDisplayCommand XRay",
            "ActiveDocument.Review.ToggleViewportSectionCommand","ShowReviewCommand",
            "CopyBodiesCommand","PasteBodiesCommand","SelectAllCommand",
            "ResetWindowLayoutCommand","StartBooleanCommand Fuse","StartBooleanCommand Cut","StartBooleanCommand Common",
        ];
        var offered=Ribbon().Descendants().Where(IsControl).Select(Key).ToHashSet();
        var missing=commands.Select(c=>c.Split(' ') is var p?Bound(p[0],p.Length>1?p[1]:null):"").Except(offered).ToList();
        Assert.Empty(missing);
        Assert.Contains("Click:ViewMeasureButton",offered);
    }

    /// <summary>Two commands never look the same: each shows its own icon (2026-11-27: sweep, contour fillet and sketch arc had all shown a curve).</summary>
    [Fact]
    public void EveryRibbonCommandHasItsOwnIcon()
    {
        var icons=Ribbon().Descendants().Where(IsControl).Select(c=>(Key:Key(c),
                Icon:c.Descendants().FirstOrDefault(i=>i.Name.LocalName=="PackIcon")?.Attribute("Kind")?.Value??(string?)c.Attribute("ContentTemplate")??
                    c.Descendants().FirstOrDefault(i=>i.Name.LocalName=="ContentControl")?.Attribute("ContentTemplate")?.Value))
            .Where(x=>x.Icon is not null).ToList();
        Assert.True(icons.Count>=85,$"{icons.Count} ribbon controls with an icon");
        var shared=icons.GroupBy(x=>x.Icon).Where(g=>g.Select(x=>x.Key).Distinct().Count()>1).Select(g=>g.Key+": "+string.Join(", ",g.Select(x=>x.Key))).ToList();
        Assert.Empty(shared);
    }

    /// <summary>
    /// Every ribbon command shows its name (2026-12-01: 56 of them were icons that named themselves only in a tooltip): a large button under its
    /// icon, a small one beside it, each from the resources or the view model's localized title.
    /// </summary>
    [Fact]
    public void EveryRibbonCommandShowsItsName()
    {
        var unnamed=Ribbon().Descendants().Where(IsControl).Where(c=>c.Descendants(Presentation+"TextBlock").SingleOrDefault() is not {} label||
            (string?)label.Attribute("Text") is not {} text||!(text.StartsWith("{I18N {x:Static r:LangKeys.",StringComparison.Ordinal)||
                text.StartsWith("{Binding ",StringComparison.Ordinal)&&text.EndsWith("Title}",StringComparison.Ordinal))).Select(Key).ToList();
        Assert.Empty(unnamed);
        Assert.All(Ribbon().Descendants().Where(IsControl),c=>Assert.True(IsLarge(c)||IsSmall(c),Key(c)+" is neither a large nor a small ribbon button"));
    }

    /// <summary>The booleans are on the ribbon (2026-12-01: only at the foot of the modeling panel); each names itself and says in its tooltip what it keeps.</summary>
    [Theory][InlineData("Fuse","Union","BooleanUnionTip")][InlineData("Cut","Difference","BooleanDifferenceTip")][InlineData("Common","Intersection","BooleanIntersectionTip")]
    public void TheBooleansAreOnTheModelingTab(string operation,string name,string tip)
    {
        var button=Assert.Single(Ribbon().Descendants().Where(IsControl),c=>Key(c)==Bound("StartBooleanCommand",operation));
        Assert.Equal("ModelingTab",(string?)button.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
        Assert.Equal("{I18N {x:Static r:LangKeys."+name+"}}",(string?)button.Attribute(XName.Get("AutomationProperties.Name")));
        Assert.Equal("{I18N {x:Static r:LangKeys."+tip+"}}",(string?)button.Attribute("ToolTip"));
    }

    /// <summary>
    /// The edits of one body that were only in the 3D view's menu "Edit body ▸" (2026-12-08) are a group of the advanced modeling tab, in
    /// the menu's order, through the same command as the menu; the menu's rows still offer them.
    /// </summary>
    [Fact]
    public void TheBodyEditsAreOnTheAdvancedTabAsInTheMenu()
    {
        var buttons=Ribbon().Descendants().Where(c=>IsControl(c)&&(string?)c.Attribute("Command")=="{Binding BodyEditCommand}").ToList();
        Assert.Equal(new[]{"Move","Scale","Split","Thicken","CurvePattern","Rib"},buttons.Select(b=>(string?)b.Attribute("CommandParameter")));
        Assert.All(buttons,b=>Assert.Equal("AdvancedTab",(string?)b.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name")));
        Assert.Single(buttons.Select(b=>b.Ancestors(Presentation+"HeaderedContentControl").First()).Distinct());
        var menu=XDocument.Load(Path.Combine(Path.GetDirectoryName(Source())!,"..","Cadoryx.wpf","Views","ViewportPane.xaml"));
        Assert.Equal(new[]{"BodyEdit:Move","BodyEdit:Scale","BodyEdit:Split","BodyEdit:Thicken","BodyEdit:CurvePattern","BodyEdit:Rib"},
            menu.Descendants(Presentation+"MenuItem").Where(m=>(string?)m.Attribute("Click")=="OnBodyEditClicked").Select(m=>(string?)m.Attribute("Tag")));
        // Space or Enter in the view runs it again, as the other ribbon commands that start an editor.
        Assert.Contains("\"BodyEditCommand\"",File.ReadAllText(Path.Combine(Path.GetDirectoryName(Source())!,"..","Cadoryx.wpf","Views","MainRibbonView.xaml.cs")));
    }
    private static string Source([CallerFilePath] string source="")=>source;

    /// <summary>The standard views are named alike in each language (2026-12-01: "前视" and "后视" beside a bare "顶" and "右").</summary>
    [Theory][InlineData("zh-CN","视")][InlineData("ja-JP","面")]
    public void TheStandardViewsAreNamedAlike(string culture,string ending)
    {
        var language=CultureInfo.GetCultureInfo(culture);
        foreach(var key in new[]{"Front","ViewBack","ViewLeft","Right","Top","ViewBottom"})
            Assert.EndsWith(ending,Cadoryx.Lang.Strings.Strings.ResourceManager.GetString(key,language));
    }

    /// <summary>The commands used most show their name under a large icon; the others show it beside a small icon.</summary>
    [Theory]
    [InlineData("StartToolCommand","Box")][InlineData("StartToolCommand","Cylinder")][InlineData("StartToolCommand","Sphere")][InlineData("StartToolCommand","Cone")]
    [InlineData("StartToolCommand","Torus")][InlineData("StartToolCommand","Wedge")]
    [InlineData("SweepCommand",null)][InlineData("LoftCommand",null)][InlineData("EditHolesCommand",null)][InlineData("EditRepetitionsCommand",null)]
    [InlineData("ContourFilletCommand",null)][InlineData("ContourChamferCommand",null)][InlineData("ShellCommand",null)][InlineData("NewSketchCommand",null)][InlineData("SketchOnFaceCommand",null)]
    [InlineData("StartSketchFeatureCommand","Extrude")][InlineData("StartSketchFeatureCommand","Revolve")][InlineData("EditDatumsCommand",null)]
    [InlineData("MechanismCommand",null)][InlineData("StaticStudyCommand",null)][InlineData("CamCommand",null)][InlineData("PasteBodiesCommand",null)]
    [InlineData("EditParametersCommand",null)][InlineData("ConfigurationsCommand",null)]
    [InlineData("SetDisplayCommand","Shaded")][InlineData("SetDisplayCommand","Wireframe")][InlineData("SetDisplayCommand","HiddenLine")][InlineData("SetDisplayCommand","XRay")]
    public void TheMostUsedCommandsShowTheirName(string command,string? parameter)
    {
        var control=Assert.Single(Ribbon().Descendants().Where(IsControl),c=>Key(c)==Bound(command,parameter));
        Assert.True(IsLarge(control),Key(control)+" is not a large button");
        var label=Assert.Single(control.Descendants(Presentation+"TextBlock"));
        Assert.StartsWith("{I18N {x:Static r:LangKeys.",(string?)label.Attribute("Text"));
        Assert.StartsWith("{I18N {x:Static r:LangKeys.",(string?)control.Attribute("ToolTip"));
    }

    [Fact]
    public void EveryRibbonButtonSaysItsNameInTheInterfaceLanguage()
    {
        var unnamed=Ribbon().Descendants().Where(IsControl).Where(c=>(string?)c.Attribute("ToolTip") is not {} tip||
            !(tip.StartsWith("{I18N {x:Static r:LangKeys.",StringComparison.Ordinal)||tip.StartsWith("{Binding ",StringComparison.Ordinal)&&tip.EndsWith("Title}",StringComparison.Ordinal)))
            .Select(Key).ToList();
        Assert.Empty(unnamed);
    }

    /// <summary>
    /// Home holds the file, the history, the clipboard and the document; modeling the solid features and the booleans; advanced modeling direct
    /// editing, surfaces, sheet metal and weldments; assembly the standard parts and instance arrays; analysis and manufacturing the mechanism,
    /// the study and the machining.
    /// </summary>
    [Theory]
    [InlineData("HomeTab","OpenTechnicalDrawingCommand")][InlineData("HomeTab","UndoCommand")][InlineData("HomeTab","PasteBodiesCommand")]
    [InlineData("HomeTab","EditParametersCommand")][InlineData("HomeTab","ConfigurationsCommand")][InlineData("HomeTab","OpenDocumentSettingsCommand")][InlineData("HomeTab","ManageResourcesCommand")]
    [InlineData("ModelingTab","StartToolCommand")][InlineData("ModelingTab","SweepCommand")][InlineData("ModelingTab","LoftCommand")][InlineData("ModelingTab","EditHolesCommand")]
    [InlineData("ModelingTab","EditRepetitionsCommand")][InlineData("ModelingTab","ShellCommand")][InlineData("ModelingTab","DraftCommand")][InlineData("ModelingTab","ContourFilletCommand")]
    [InlineData("ModelingTab","ContourChamferCommand")][InlineData("SketchTab","EditDatumsCommand")][InlineData("ModelingTab","StartBooleanCommand")]
    [InlineData("AdvancedTab","PlanarPushPullCommand")][InlineData("AdvancedTab","SurfaceEditCommand")][InlineData("AdvancedTab","SheetMetalCommand")][InlineData("AdvancedTab","SheetMetalFormCommand")][InlineData("AdvancedTab","ActiveDocument.SheetMetalConversionTool.StartCommand")][InlineData("AdvancedTab","WeldmentCommand")]
    [InlineData("AssemblyTab","StandardPartsCommand")][InlineData("AssemblyTab","EditAssemblyRepetitionsCommand")]
    [InlineData("SketchTab","NewSketchCommand")][InlineData("ModelingTab","StartSketchFeatureCommand")]
    [InlineData("SketchTab","ActiveDocument.DatumTool.StartPlaneCommand")][InlineData("SketchTab","ActiveDocument.DatumTool.StartAxisCommand")][InlineData("SketchTab","ActiveDocument.DatumTool.StartPointCommand")]
    [InlineData("AdvancedTab","ActiveDocument.SketchedBend.StartCommand")]
    [InlineData("AnalysisTab","MechanismCommand")][InlineData("AnalysisTab","StaticStudyCommand")][InlineData("AnalysisTab","CamCommand")]
    [InlineData("ViewTab","SetDisplayCommand")]
    [InlineData("ViewTab","ZoomWindowCommand")][InlineData("ViewTab","TogglePerspectiveCommand")]
    [InlineData("InspectTab","SaveViewImageCommand")][InlineData("InspectTab","CopyViewImageCommand")]
    [InlineData("InspectTab","ExportViewPdfCommand")][InlineData("InspectTab","PrintViewCommand")]
    
    [InlineData("HomeTab","SelectWithShapeCommand")][InlineData("ViewTab","WalkViewCommand")]
    [InlineData("InspectTab","ShowReviewCommand")][InlineData("InspectTab","ActiveDocument.Review.ToggleViewportSectionCommand")]
    [InlineData("InspectTab","ActiveDocument.Review.AddViewportSectionCommand")][InlineData("InspectTab","ActiveDocument.Review.ResetSectionCommand")]
    public void EachTabHoldsItsCommands(string tab,string command)
    {
        var controls=Ribbon().Descendants().Where(c=>IsControl(c)&&(string?)c.Attribute("Command")=="{Binding "+command+"}").ToList();
        Assert.NotEmpty(controls);
        Assert.All(controls,c=>Assert.Equal(tab,(string?)c.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name")));
    }

    /// <summary>The display modes are toggles: the one of the active document's mode is checked, and a click sets its mode.</summary>
    [Theory][InlineData("Shaded")][InlineData("Wireframe")][InlineData("HiddenLine")][InlineData("XRay")]
    public void EachDisplayModeIsAToggleThatShowsTheCurrentMode(string mode)
    {
        var ribbon=Ribbon();
        Assert.DoesNotContain(ribbon.Descendants(Presentation+"Button"),b=>(string?)b.Attribute("Command")=="{Binding SetDisplayCommand}");
        var toggle=Assert.Single(ribbon.Descendants(Presentation+"CheckBox"),c=>Key(c)==Bound("SetDisplayCommand",mode));
        Assert.Contains("RibbonModeToggle",Style(toggle));
        var isChecked=(string?)toggle.Attribute("IsChecked")??"";
        Assert.StartsWith("{Binding ActiveDocument.CurrentDisplayMode,Mode=OneWay,",isChecked);
        Assert.Contains("EnumToBooleanConverter",isChecked);Assert.Contains("ConverterParameter="+mode+",",isChecked);
    }

    private static readonly XNamespace Controls="clr-namespace:Cadoryx.wpf.Controls";

    /// <summary>
    /// The view commands of 2026-12-04 (after ODA Viewer's Navigation group): zoom to a window, in and out, and the projection switch are
    /// in the navigation group beside focus and fit; the pictures of the view have their own group. Each names the key that runs it.
    /// </summary>
    [Theory]
    [InlineData("ZoomWindowCommand",null,"Ctrl+B")]
    [InlineData("TogglePerspectiveCommand",null,"Num 5")][InlineData("FitViewCommand",null,"F")]
    [InlineData("SetDisplayCommand","Shaded","1")][InlineData("SetDisplayCommand","Wireframe","2")][InlineData("SetDisplayCommand","HiddenLine","3")][InlineData("SetDisplayCommand","XRay","4")]
    public void TheViewCommandsNameTheirKeys(string command,string? parameter,string gesture)
    {
        var control=Assert.Single(Ribbon().Descendants().Where(IsControl),c=>Key(c)==Bound(command,parameter));
        Assert.Equal(gesture,(string?)control.Attribute(Controls+"ShortcutHint.Gesture"));
        Assert.Equal("ViewTab",(string?)control.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
    }

    /// <summary>
    /// Measuring, the section planes, the exploded view and the pictures of the view are on the inspect tab (2026-12-04: with the zoom,
    /// projection and hidden line commands the view tab no longer fitted in 1280 px, in English by almost 300 px).
    /// </summary>
    [Theory][InlineData("ViewMeasureButton")][InlineData("ViewSectionButton")][InlineData("SectionSettingsButton")][InlineData("SectionFillToggle")]
    [InlineData("SaveViewImageButton")][InlineData("CopyViewImageButton")][InlineData("ExportViewPdfButton")][InlineData("PrintViewButton")]
    public void TheInspectTabHoldsMeasuringSectionsAndPictures(string automationId)
    {
        var control=Assert.Single(Ribbon().Descendants().Where(IsControl),c=>(string?)c.Attribute(XName.Get("AutomationProperties.AutomationId"))==automationId);
        Assert.Equal("InspectTab",(string?)control.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
        var slider=Assert.Single(Ribbon().Descendants(Presentation+"Slider"),s=>(string?)s.Attribute(Xaml+"Name")=="ExplodeSlider");
        Assert.Equal("InspectTab",(string?)slider.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
    }

    /// <summary>The projection switch shows the active document's projection, as the display mode toggles show its mode.</summary>
    [Fact]
    public void TheProjectionSwitchShowsTheActiveDocumentsProjection()
    {
        var toggle=Assert.Single(Ribbon().Descendants(Presentation+"CheckBox"),c=>Key(c)==Bound("TogglePerspectiveCommand",null));
        Assert.Contains("RibbonSmallToggle",Style(toggle));
        Assert.Equal("{Binding ActiveDocument.IsPerspective,Mode=OneWay,FallbackValue=False}",(string?)toggle.Attribute("IsChecked"));
    }

    /// <summary>
    /// 2026-12-06 (user: "“视图”选项卡里和别处重复的按钮"): the six sides and the axonometric view were seven buttons of a group of
    /// their own, which the view cube and Ctrl+1 to Ctrl+7 show too. They are the first rows of one list, each with its key; zoom in
    /// and out (the wheel, the keypad) and the two screen modes (the status bar) are not on the ribbon any more.
    /// </summary>
    [Fact]
    public void TheStandardViewsAreOneListWithTheirKeys()
    {
        var ribbon=Ribbon();
        Assert.DoesNotContain(ribbon.Descendants().Where(IsControl),c=>(string?)c.Attribute("Command") is "{Binding SetViewCommand}" or "{Binding ZoomViewCommand}" or "{Binding ToggleViewMaximizedCommand}" or "{Binding ToggleFullScreenCommand}");
        var button=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>(string?)b.Attribute(XName.Get("AutomationProperties.AutomationId"))=="AxonometricMenuButton");
        Assert.True(IsLarge(button));Assert.Equal("ViewTab",(string?)button.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
        Assert.Contains("LangKeys.RibbonStandardViews",(string?)button.Attribute(XName.Get("AutomationProperties.Name")));
        var rows=button.Descendants(Presentation+"MenuItem").Take(7).ToList();
        Assert.All(rows,r=>Assert.Equal("{Binding SetViewCommand}",(string?)r.Attribute("Command")));
        Assert.Equal(new[]{"Front","Back","Left","Right","Top","Bottom","Axonometric"},rows.Select(r=>(string?)r.Attribute("CommandParameter")));
        Assert.Equal(Enumerable.Range(1,7).Select(i=>"Ctrl+"+i),rows.Select(r=>(string?)r.Attribute("InputGestureText")));
        // The view tab has three groups where it had four.
        Assert.Equal(3,button.Ancestors(Presentation+"TabItem").Single().Descendants(Presentation+"HeaderedContentControl").Count());
    }

    /// <summary>
    /// The axonometric menu offers the four upper corners first, each by the view command with its direction (its later entries, the
    /// opposite side, the quarter turns and the remembered view, are checked in ViewerReferenceXamlTests).
    /// </summary>
    [Fact]
    public void TheAxonometricMenuOffersTheFourUpperCorners()
    {
        var button=Assert.Single(Ribbon().Descendants(Presentation+"Button"),b=>(string?)b.Attribute(XName.Get("AutomationProperties.AutomationId"))=="AxonometricMenuButton");
        var items=button.Descendants(Presentation+"MenuItem").Skip(6).Take(4).Select(i=>((string?)i.Attribute("Command"),(string?)i.Attribute("CommandParameter"),(string?)i.Attribute("Header"))).ToList();
        Assert.Equal(new[]{"Axonometric","AxonometricFrontLeft","AxonometricBackRight","AxonometricBackLeft"},items.Select(i=>i.Item2));
        Assert.All(items,i=>Assert.Equal("{Binding SetViewCommand}",i.Item1));
        Assert.Equal(new[]{"AxonometricFrontRight","AxonometricFrontLeft","AxonometricBackRight","AxonometricBackLeft"}.Select(k=>"{I18N {x:Static r:LangKeys."+k+"}}"),items.Select(i=>i.Item3));
    }
}
