using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Xml.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Localization;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Ribbon;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.Shell.ShellUi;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// The ribbon (Cadoryx.wpf/Views/MainRibbonView.xaml) in the real main window on the real main view model: its tabs, every command of the
/// WPF ribbon with the same parameter, automation id, tooltip, name and keys, what needs a document, the toggles, the menus, the repeated
/// command and the section plane options.
/// </summary>
public sealed class RibbonTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly Regex BindingPath=new(@"^\{Binding\s+([\w.]+)",RegexOptions.CultureInvariant);
    private static readonly Regex TextKey=new(@"^\{I18N \{x:Static r:LangKeys\.(\w+)\}\}$",RegexOptions.CultureInvariant);

    private static MainRibbonView RibbonOf(Window window)=>Assert.IsType<MainRibbonView>(Assert.Single(Tree(window).OfType<MainRibbonView>()));
    private static string? Text(XAttribute? attribute)=>attribute is null?null:TextKey.Match(attribute.Value) is {Success:true} m?Localizer.Get(m.Groups[1].Value):null;
    private static string? Attribute(XElement element,string name)=>element.Attributes().FirstOrDefault(a=>a.Name.LocalName==name)?.Value;

    /// <summary>One command element of the WPF ribbon: its binding path, parameter, and what it shows.</summary>
    private sealed record WpfCommand(string Element,string? Path,string? Parameter,string? AutomationId,XElement Source);

    private static List<WpfCommand> WpfCommands()
    {
        var xaml=XDocument.Load(WpfView("MainRibbonView.xaml"));
        return [..xaml.Descendants().Where(e=>e.Name.Namespace==Presentation&&e.Name.LocalName is "Button" or "CheckBox" or "MenuItem")
            .Select(e=>new WpfCommand(e.Name.LocalName,Attribute(e,"Command") is {} command?BindingPath.Match(command).Groups[1].Value:null,
                Attribute(e,"CommandParameter"),Attribute(e,"AutomationProperties.AutomationId"),e))];
    }

    [AvaloniaFact]
    public async Task TheRibbonShowsItsTabsInTheWpfOrder()
    {
        using var data=new TestUserData();
        var (services,window,_)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                var ribbon=RibbonOf(window);
                Assert.Equal("MainRibbon",AutomationProperties.GetAutomationId(ribbon));
                Assert.Same(window.Ribbon,ribbon);
                var tabs=ribbon.RibbonTabs.Items.Cast<TabItem>().ToArray();
                Assert.Equal(new[]{"HomeTab","ModelingTab","SketchTab","AdvancedTab","AssemblyTab","AnalysisTab","ViewTab","InspectTab"},tabs.Select(t=>t.Name));
                Assert.Equal(new[]{"Home","Modeling","Sketch","RibbonAdvancedModeling","RibbonAssembly","RibbonAnalysisManufacturing","View","RibbonInspect"}.Select(Localizer.Get),
                    tabs.Select(t=>t.Header as string));
                Assert.Same(tabs[0],ribbon.RibbonTabs.SelectedItem);
                // Every tab is a row of groups that scrolls sideways, never down.
                foreach(var tab in tabs)
                {
                    var scroll=Assert.IsType<ScrollViewer>(tab.Content);
                    Assert.Equal(ScrollBarVisibility.Auto,scroll.HorizontalScrollBarVisibility);Assert.Equal(ScrollBarVisibility.Disabled,scroll.VerticalScrollBarVisibility);
                    Assert.NotEmpty(Tree(scroll).OfType<HeaderedContentControl>());
                }
                // The groups are named as in the WPF ribbon, in the same order.
                var wpfGroups=XDocument.Load(WpfView("MainRibbonView.xaml")).Descendants(Presentation+"HeaderedContentControl").Select(g=>Text(g.Attribute("Header"))).ToArray();
                var groups=tabs.SelectMany(t=>Tree(t).OfType<HeaderedContentControl>().Where(g=>g is not TabItem)).Select(g=>g.Header as string).ToArray();
                Assert.Equal(wpfGroups,groups);
                // Large buttons show their icon over their name, small ones beside it.
                var paste=ById<RibbonButton>(ribbon,"PasteBodies");Assert.True(paste.IsLarge);
                var pasteContent=Assert.IsType<StackPanel>(paste.Content);Assert.Equal(Avalonia.Layout.Orientation.Vertical,pasteContent.Orientation);
                Assert.Equal(Localizer.Get("RibbonPaste"),Assert.IsType<TextBlock>(pasteContent.Children[1]).Text);
                var copy=ById<RibbonButton>(ribbon,"CopyBodies");Assert.False(copy.IsLarge);
                Assert.Equal(Avalonia.Layout.Orientation.Horizontal,Assert.IsType<StackPanel>(copy.Content).Orientation);
                Assert.IsType<StrokeIcon>(Assert.IsType<StackPanel>(ById<RibbonToggle>(ribbon,"DisplayWireframe").Content).Children[0]);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// Every button, toggle and menu item of the WPF ribbon is on this ribbon: bound to the same command of the view model with the same
    /// parameter, with the same automation id, tooltip, automation name, header, label and keys. The list is read from the WPF XAML.
    /// </summary>
    [AvaloniaFact]
    public async Task EveryCommandOfTheWpfRibbonIsOnTheRibbon()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                Assert.NotNull(main.ActiveDocument);
                var ribbon=RibbonOf(window);
                var controls=Tree(ribbon).OfType<Control>().Distinct().Where(c=>c is Button or MenuItem).ToArray();
                var wpf=WpfCommands();
                Assert.True(wpf.Count(c=>c.Path is not null)>=100,$"{wpf.Count(c=>c.Path is not null)} commands read from the WPF ribbon.");
                var problems=new List<string>();var matched=new HashSet<Control>();
                foreach(var command in wpf)
                {
                    string what=$"{command.Element} {command.Path ?? "(click)"} {command.Parameter} {command.AutomationId}";
                    Control? control;
                    if(command.Path is not null&&Resolve(main,command.Path) is ICommand expected)
                    {
                        var candidates=controls.Where(c=>ReferenceEquals(CommandOf(c),expected)&&Equals(ParameterOf(c),command.Parameter)).ToArray();
                        if(candidates.Length!=1){problems.Add($"{what}: {candidates.Length} controls");continue;}
                        control=candidates[0];
                    }
                    else if(command.AutomationId is not null)
                    {
                        control=controls.SingleOrDefault(c=>AutomationProperties.GetAutomationId(c)==command.AutomationId);
                        if(control is null){problems.Add($"{what}: missing");continue;}
                        if(command.Path is not null&&CommandOf(control) is not null)problems.Add($"{what}: has a command where WPF's resolves to none");
                        if(command.Path is null&&CommandOf(control) is not null)problems.Add($"{what}: has a command where WPF's has none");
                    }
                    else{problems.Add($"{what}: no command that resolves and no automation id");continue;}
                    matched.Add(control);
                    if(command.AutomationId is not null&&AutomationProperties.GetAutomationId(control)!=command.AutomationId)problems.Add($"{what}: id {AutomationProperties.GetAutomationId(control)}");
                    if(Text(command.Source.Attribute("ToolTip")) is {} tip&&!Equals(ToolTip.GetTip(control),tip))problems.Add($"{what}: tooltip {ToolTip.GetTip(control)} for {tip}");
                    if(Attribute(command.Source,"ToolTip") is {} tipBinding&&BindingPath.Match(tipBinding) is {Success:true} tipPath&&!Equals(ToolTip.GetTip(control),Resolve(main,tipPath.Groups[1].Value)))
                        problems.Add($"{what}: tooltip {ToolTip.GetTip(control)}");
                    if(Text(command.Source.Attributes().FirstOrDefault(a=>a.Name.LocalName=="AutomationProperties.Name")) is {} name&&AutomationProperties.GetName(control)!=name)
                        problems.Add($"{what}: name {AutomationProperties.GetName(control)} for {name}");
                    if(Attribute(command.Source,"ShortcutHint.Gesture") is {} gesture&&ShortcutHint.GetGesture(control)!=gesture)problems.Add($"{what}: keys {ShortcutHint.GetGesture(control)} for {gesture}");
                    if(control is MenuItem item&&Text(command.Source.Attribute("Header")) is {} header&&!Equals(item.Header,header))problems.Add($"{what}: header {item.Header} for {header}");
                    if(control is MenuItem checkable&&command.Source.Attribute("IsCheckable")?.Value=="True"&&checkable.ToggleType==MenuItemToggleType.None)problems.Add($"{what}: not checkable");
                    // The name under the icon (WPF: a TextBlock beside the icon in the button).
                    var label=command.Source.Descendants(Presentation+"TextBlock").Select(t=>t.Attribute("Text")).FirstOrDefault();
                    string? labelText=Text(label)??(label?.Value is {} labelBinding&&BindingPath.Match(labelBinding) is {Success:true} lp?Resolve(main,lp.Groups[1].Value) as string:null);
                    string? shown=control switch{RibbonButton b=>b.Label,RibbonToggle t=>t.Label,_=>null};
                    if(labelText is not null&&shown!=labelText)problems.Add($"{what}: label {shown} for {labelText}");
                    if(command.Element=="CheckBox"&&control is not ToggleButton)problems.Add($"{what}: not a toggle");
                }
                Assert.True(problems.Count==0,string.Join(Environment.NewLine,problems));
                // Nothing more than the WPF ribbon has.
                var extra=controls.Where(c=>!matched.Contains(c)).Select(c=>$"{c.GetType().Name} {AutomationProperties.GetAutomationId(c)} {ToolTip.GetTip(c)}").ToArray();
                Assert.True(extra.Length==0,string.Join(Environment.NewLine,extra));
                // Every automation id of the WPF ribbon, and the named parts the WPF tests reach by name.
                var ids=XDocument.Load(WpfView("MainRibbonView.xaml")).Descendants().Select(e=>Attribute(e,"AutomationProperties.AutomationId")).OfType<string>().ToArray();
                var avaloniaIds=Tree(ribbon).OfType<Control>().Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();
                var missingIds=ids.Where(id=>!avaloniaIds.Contains(id)).ToArray();
                Assert.True(missingIds.Length==0,string.Join(", ",missingIds));
                Assert.NotNull(ribbon.FocusButton);Assert.NotNull(ribbon.FitButton);Assert.NotNull(ribbon.SplitCheck);Assert.NotNull(ribbon.ExplodeSlider);
                Assert.NotNull(ribbon.SelectShapeColumn);Assert.NotNull(ribbon.ScreenColumn);Assert.NotNull(ribbon.ViewPaperColumn);
                // The search of the commands finds them all, those of the menus too.
                var palette=CommandPalette.Collect([ribbon],null);
                Assert.Contains(palette,c=>ReferenceEquals(c.Command,main.SetViewCommand)&&Equals(c.Parameter,"Trimetric"));
                Assert.Contains(palette,c=>ReferenceEquals(c.Command,main.StartToolCommand)&&Equals(c.Parameter,"Wedge")&&c.Name==Localizer.Get("Wedge"));
                Assert.Contains(palette,c=>ReferenceEquals(c.Command,main.StartBooleanCommand)&&c.Name==Localizer.Get("Difference"));
            }
            finally{window.CloseAfterSmoke();}
        }
    }
    private static ICommand? CommandOf(Control control)=>control switch{Button b=>b.Command,MenuItem m=>m.Command,_=>null};
    private static object? ParameterOf(Control control)=>control switch{Button b=>b.CommandParameter,MenuItem m=>m.CommandParameter,_=>null};

    /// <summary>
    /// A group's content row is 66 px (WPF's RibbonGroup): one large 58 px button, or three small 22 px ones in a column. Every button and
    /// toggle of every tab stays in its group's row.
    /// </summary>
    [AvaloniaFact]
    public async Task EveryButtonStaysInItsGroupsRow()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);window.Width=1280;Settle(window);
                var ribbon=RibbonOf(window);var problems=new List<string>();int checkedButtons=0;
                foreach(var tab in ribbon.RibbonTabs.Items.Cast<TabItem>())
                {
                    tab.IsSelected=true;Settle(window);
                    foreach(var group in Tree(tab).OfType<HeaderedContentControl>().Where(g=>g is not TabItem))
                        foreach(var button in Tree(group).OfType<Button>().Where(b=>b.IsEffectivelyVisible))
                        {
                            checkedButtons++;
                            bool large=button is RibbonButton {IsLarge:true} or RibbonToggle {IsLarge:true};
                            if(Math.Abs(button.Bounds.Height-(large?58:22))>0.5)problems.Add($"{tab.Name} {group.Header} {ToolTip.GetTip(button)}: {button.Bounds.Height:0} px high");
                            var top=button.TranslatePoint(new Avalonia.Point(0,0),group)!.Value.Y;
                            if(top< -0.5||top+button.Bounds.Height>66.5)problems.Add($"{tab.Name} {group.Header} {ToolTip.GetTip(button)}: at {top:0}..{top+button.Bounds.Height:0} px");
                        }
                }
                Assert.True(problems.Count==0,string.Join(Environment.NewLine,problems));
                Assert.True(checkedButtons>=100,$"{checkedButtons} buttons");
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>Without a document the document's commands and the toggles cannot be used; the search can. With one they can.</summary>
    [AvaloniaFact]
    public async Task TheDocumentsCommandsWaitForADocument()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                var ribbon=RibbonOf(window);
                Assert.Null(main.ActiveDocument);
                string[] documentControls=["ViewSectionButton","SectionAddXButton","SectionClearButton","SectionFillToggle","SectionSettingsButton","ViewMeasureButton",
                    "AxonometricMenuButton","VisualEffectsMenuButton","DisplayShaded","PerspectiveToggle","LassoSelectToggle","MarkupRectangle","ReviewSplitToggle","RibbonMate","ExplodedViewsButton"];
                foreach(var id in documentControls)Assert.False(ById<Button>(ribbon,id).IsEffectivelyEnabled,id+" is enabled without a document");
                Assert.False(ribbon.FocusButton.IsEffectivelyEnabled);Assert.Null(ribbon.FocusButton.Command);
                Assert.True(ById<Button>(ribbon,"SearchCommandsButton").IsEffectivelyEnabled);
                Assert.True(ById<Button>(ribbon,"ResetWindowLayoutButton").IsEffectivelyEnabled);

                main.NewCommand.Execute(null);Settle(window);
                foreach(var id in documentControls.Except(["RibbonMate"]))Assert.True(ById<Button>(ribbon,id).IsEffectivelyEnabled,id+" is disabled with a document");
                // A command of the document that cannot run now (nothing selected to focus on) keeps its button disabled.
                Assert.Same(main.ActiveDocument!.Review.FocusCommand,ribbon.FocusButton.Command);
                Assert.Equal(main.ActiveDocument.Review.FocusCommand.CanExecute(null),ribbon.FocusButton.IsEffectivelyEnabled);
                // The mate needs an assembly: as in WPF, its command is that of the document's assembly relations, when there are any.
                Assert.Equal(main.ActiveDocument!.AssemblyConstraints?.StartMateCommand is {} mate&&mate.CanExecute(null),ById<Button>(ribbon,"RibbonMate").IsEffectivelyEnabled);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>The display toggles show the active document's mode; a click sets it, also on the mode that is on (WPF's test of the toggles).</summary>
    [AvaloniaFact]
    public async Task TheDisplayModeTogglesShowTheActiveDocumentsMode()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                var ribbon=RibbonOf(window);ribbon.ViewTab.IsSelected=true;Settle(window);
                var (shaded,wireframe,xray,hiddenLine)=(ById<ToggleButton>(ribbon,"DisplayShaded"),ById<ToggleButton>(ribbon,"DisplayWireframe"),
                    ById<ToggleButton>(ribbon,"DisplayXRay"),ById<ToggleButton>(ribbon,"DisplayHiddenLine"));
                string Checked()=>string.Concat(new[]{shaded,wireframe,xray}.Select(c=>c.IsChecked==true?"1":"0"));
                void Press(ToggleButton toggle){Assert.True(toggle.IsEffectivelyEnabled);Click(window,toggle);}

                var document=main.ActiveDocument!;
                Assert.Equal(CadDisplayMode.Shaded,document.CurrentDisplayMode);Assert.Equal("100",Checked());
                Press(wireframe);Assert.Equal(CadDisplayMode.Wireframe,document.CurrentDisplayMode);Assert.Equal("010",Checked());
                // Clicking the mode that is on leaves it on.
                Press(wireframe);Assert.Equal(CadDisplayMode.Wireframe,document.CurrentDisplayMode);Assert.Equal("010",Checked());
                // The mode set elsewhere (DISPLAY XRAY on the command line) shows too.
                document.SetDisplay(CadDisplayMode.XRay);Settle(window);Assert.Equal("001",Checked());Assert.False(hiddenLine.IsChecked);
                Press(hiddenLine);Assert.Equal(CadDisplayMode.HiddenLine,document.CurrentDisplayMode);Assert.Equal("000",Checked());Assert.True(hiddenLine.IsChecked);
                Press(xray);Assert.Equal("001",Checked());Assert.False(hiddenLine.IsChecked);
                // Each document has its own mode.
                main.NewCommand.Execute(null);Settle(window);Assert.Equal(2,main.Documents.Count);Assert.NotSame(document,main.ActiveDocument);
                Assert.Equal("100",Checked());
                main.ActiveDocument=document;document.IsActive=true;Settle(window);Assert.Equal("001",Checked());
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// A click on a modeling command is remembered for Space and Enter in the viewport, under the button's name; history and view commands
    /// are not. The lasso is armed by its toggle and shows it; the two-way section fill toggle writes to the review.
    /// </summary>
    [AvaloniaFact]
    public async Task TheRibbonRemembersItsModelingCommandsAndItsTogglesFollowTheDocument()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                var ribbon=RibbonOf(window);var document=main.ActiveDocument!;
                ribbon.ModelingTab.IsSelected=true;Settle(window);
                Click(window,ById<Button>(ribbon,"PrimitiveBox"));
                Assert.Equal(Localizer.Get("Box"),main.LastCommandName);
                Assert.True(main.RepeatLastCommandCommand.CanExecute(null));
                document.CancelModeling();Settle(window);
                Assert.True(RibbonCommands.Repeatable.All(entry=>entry.Value(main) is not null));

                ribbon.HomeTab.IsSelected=true;Settle(window);
                var lasso=ById<ToggleButton>(ribbon,"LassoSelectToggle");
                Click(window,lasso);
                Assert.Equal(CadSelectionShape.Lasso,document.SelectionShape);Assert.True(lasso.IsChecked);
                // The lasso and a view command are not modeling commands: the remembered one stays.
                ribbon.ViewTab.IsSelected=true;Settle(window);
                Click(window,ribbon.FitButton);
                Assert.Equal(Localizer.Get("Box"),main.LastCommandName);

                ribbon.InspectTab.IsSelected=true;Settle(window);
                var fill=ById<ToggleButton>(ribbon,"SectionFillToggle");
                bool before=document.Review.SectionFillEnabled;Assert.Equal(before,fill.IsChecked);
                Click(window,fill);Assert.Equal(!before,document.Review.SectionFillEnabled);
                Click(window,fill);Assert.Equal(before,document.Review.SectionFillEnabled);
                Click(window,ById<Button>(ribbon,"SectionAddXButton"));
                Assert.True(document.Review.IsViewportSection);Assert.True(ById<ToggleButton>(ribbon,"ViewSectionButton").IsChecked);
                Click(window,ById<Button>(ribbon,"SectionClearButton"));
                Assert.False(document.Review.IsViewportSection);Assert.False(ById<ToggleButton>(ribbon,"ViewSectionButton").IsChecked);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>The buttons without a command open their menus while a document is open; the menus' items run the view model's commands.</summary>
    [AvaloniaFact]
    public async Task TheMenuButtonsOpenTheirMenus()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                var ribbon=RibbonOf(window);
                foreach(var (tab,id) in new[]{(ribbon.InspectTab,"ViewMeasureButton"),(ribbon.ViewTab,"AxonometricMenuButton"),(ribbon.ViewTab,"VisualEffectsMenuButton")})
                {
                    tab.IsSelected=true;Settle(window);
                    var button=ById<Button>(ribbon,id);Assert.True(button.IsEffectivelyEnabled,id);Assert.Null(button.Command);
                    Click(window,button);
                    Assert.True(button.ContextMenu!.IsOpen,id+" did not open its menu");
                    Assert.All(button.ContextMenu.Items.OfType<MenuItem>(),item=>Assert.NotNull(item.Command));
                    button.ContextMenu.Close();Settle(window);
                }
                // The lights: one at a time, the one in use checked.
                var effects=ById<Button>(ribbon,"VisualEffectsMenuButton").ContextMenu!.Items.OfType<MenuItem>().Where(i=>ReferenceEquals(i.Command,main.SetLightingCommand)).ToArray();
                Assert.Equal(4,effects.Length);
                Assert.Equal(new[]{main.Lighting.ToString()},effects.Where(i=>i.IsChecked).Select(i=>(string)i.CommandParameter!));
                var shadows=ById<MenuItem>(ribbon,"VisualEffectsShadows");Assert.Equal(main.ShowShadows,shadows.IsChecked);
                main.ToggleShadowsCommand.Execute(null);Settle(window);Assert.Equal(main.ShowShadows,shadows.IsChecked);
                main.ToggleShadowsCommand.Execute(null);Settle(window);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>The section plane options open over the window from the ribbon with the review's values, change them at once, and close.</summary>
    [AvaloniaFact]
    public async Task TheSectionSettingsOpenWithTheirValuesAndApplyAtOnce()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                var ribbon=RibbonOf(window);var review=main.ActiveDocument!.Review;
                ribbon.InspectTab.IsSelected=true;Settle(window);
                Click(window,ById<Button>(ribbon,"SectionSettingsButton"));
                var options=Assert.IsType<SectionSettingsWindow>(Assert.Single(window.OwnedWindows));
                Assert.True(options.IsVisible);Assert.Equal("SectionSettingsWindow",AutomationProperties.GetAutomationId(options));
                Assert.Equal(Localizer.Get("SectionSettingsTitle"),options.Title);
                var cap=review.SectionCap;
                Assert.Equal(cap.Fill,options.FillEnabledCheck.IsChecked);
                Assert.Equal(Color.FromUInt32(0xFF000000u|cap.FillArgb),options.FillColorPicker.Color);
                Assert.Equal((decimal)cap.FillAlpha,options.FillAlphaInput.Value);
                Assert.Equal(cap.Pattern,options.PatternEnabledCheck.IsChecked);
                Assert.Equal(cap.Hatch,options.PatternStyleCombo.SelectedValue);
                Assert.Equal(Enum.GetValues<SectionHatch>().Length,options.PatternStyleCombo.ItemCount);
                Assert.Equal(cap.Fill,options.FillAlphaInput.IsEffectivelyEnabled);

                // A half-transparent fill and a checkerboard, seen at once (2026-12-06: one Close, where OK, Close and Apply were).
                options.FillAlphaInput.Value=128;
                options.PatternEnabledCheck.IsChecked=true;
                options.PatternStyleCombo.SelectedValue=SectionHatch.Checkerboard;
                options.PatternColorPicker.Color=Color.FromRgb(0x10,0x80,0x20);
                Settle(options);
                Assert.Equal(128,review.SectionCap.FillAlpha);Assert.True(review.SectionCap.Pattern);Assert.Equal(SectionHatch.Checkerboard,review.SectionCap.Hatch);
                Assert.Equal(0xFF108020u,review.SectionCap.PatternArgb);
                Assert.Null(options.FindControl<Button>("OkButton"));Assert.Null(options.FindControl<Button>("ApplyButton"));
                Assert.True(options.CloseButton.IsDefault);Assert.True(options.CloseButton.IsCancel);
                Click(options,options.CloseButton);
                Assert.False(options.IsVisible);Assert.Empty(window.OwnedWindows);
                Assert.Equal(128,review.SectionCap.FillAlpha);Assert.Equal(SectionHatch.Checkerboard,review.SectionCap.Hatch);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
