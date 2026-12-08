using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Application;
using Cadoryx.Ava.Themes;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Tests.Ava.Panels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Ui=Cadoryx.Tests.Ava.Dialogs.Ui;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-08: the WPF interface's windows drawn to pictures in both themes (Cadoryx.Tests.Window, LookPictureWindowTests, with the brushes
/// as WPF resolves them) against the published Avalonia application's: the light theme's window, ribbon, dialogs and panel edges were
/// Fluent's or a little off (#FFFFFF behind the panels for #F2F2F2, #F3F3F3 for #F1F1F1, #E0E0E0 for #D1D1D1); in both themes the
/// title bar was not MetroWindow's primary colour, the ribbon's and flat buttons' text not the primary, the editors' and settings' buttons
/// grey rather than filled, the side buttons, the document tab and the model tree's selected row filled with the accent where the docking
/// theme frames them in grey and the WPF tree shades the row, the documents not a card, and the dialogs dimmed by half where Material
/// Design dims by 31 %. These pin the colours as the WPF interface has them.
/// </summary>
public sealed class LightThemeLookTests
{
    private static Color ColourOf(IBrush? brush)=>Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    private static ContentPresenter Presenter(Visual button)=>button.GetVisualDescendants().OfType<ContentPresenter>().First(p=>p.Name=="PART_ContentPresenter");
    private static readonly Color Primary=Color.Parse("#3F51B5");
    private static readonly Color Secondary=Color.Parse("#03A9F4");

    [Fact]
    public void ThePrimaryColourGivesTheColoursTheWpfInterfaceDerivesFromIt()
    {
        // As MaterialDesign.Brush.Primary, .Primary.Dark and .Primary.Foreground were resolved in the WPF interface's two themes.
        Assert.Equal(Primary,PrimaryPalette.Adjusted(Primary,Color.Parse("#F1F1F1")));
        Assert.Equal(Color.Parse("#7F86F2"),PrimaryPalette.Adjusted(Primary,Color.Parse("#323232")));
        Assert.Equal(Color.Parse("#002984"),PrimaryPalette.Darker(Primary));
        Assert.Equal(Colors.White,PrimaryPalette.On(Primary));
        Assert.Equal(Colors.Black,PrimaryPalette.On(Color.Parse("#7F86F2")));
        // A light primary is darkened on the light background until it stands out by 4:1, a dark one lightened on the dark background.
        var amber=Color.Parse("#FFC107");
        var onLight=PrimaryPalette.Adjusted(amber,Color.Parse("#F1F1F1"));
        Assert.True(PrimaryPalette.Contrast(onLight,Color.Parse("#F1F1F1"))>=PrimaryPalette.DesiredContrast,onLight.ToString());
        Assert.True(onLight.R+onLight.G+onLight.B<amber.R+amber.G+amber.B,onLight.ToString());
        Assert.Equal(amber,PrimaryPalette.Adjusted(amber,Color.Parse("#323232")));
        // The secondary as MaterialDesign.Brush.Secondary was resolved: darkened on the light background (Material Design's search, which a plain
        // search in tenths of a step missed by one: #007BC2), kept on the dark one.
        Assert.Equal(Color.Parse("#007AC1"),PrimaryPalette.Adjusted(Secondary,Color.Parse("#F1F1F1")));
        Assert.Equal(Secondary,PrimaryPalette.Adjusted(Secondary,Color.Parse("#323232")));
        Assert.InRange(PrimaryPalette.Contrast(onLight,Color.Parse("#F1F1F1")),PrimaryPalette.DesiredContrast,PrimaryPalette.DesiredContrast+0.1);
    }

    [AvaloniaFact]
    public void TheButtonsAreFilledOutlinedOrFlatInThePrimaryColourAsTheWpfOnesAre()
    {
        var filled=new[]{"EditorButton","RowButton","MainAction","Filled","accent"}.Select(c=>new Button{Content=c,Classes={c}}).ToArray();
        var flat=new[]{"SecondaryAction","Flat","TreeSearchAction"}.Select(c=>new Button{Content=c,Classes={c}}).ToArray();
        var outlined=new Button{Content="PanelSecondary",Classes={"PanelSecondary"}};
        var flatSecondary=new Button{Content="FlatSecondary",Classes={"FlatSecondary"}};
        var plain=new Button{Content="plain"};
        var panel=new StackPanel();foreach(var b in filled.Concat(flat).Append(outlined).Append(flatSecondary).Append(plain))panel.Children.Add(b);
        var window=new Window{Width=400,Height=600,Content=panel};
        var app=Application.Current!;var before=app.RequestedThemeVariant;
        window.Show();
        try
        {
            void Expect(string fill,string text,string secondary)
            {
                Ui.Settle(window);
                Assert.All(filled,b=>{Assert.Equal(Color.Parse(fill),ColourOf(Presenter(b).Background));Assert.Equal(Color.Parse(text),ColourOf(Presenter(b).Foreground));});
                Assert.All(flat,b=>Assert.Equal(Color.Parse(fill),ColourOf(Presenter(b).Foreground)));
                // Outlined (PanelSecondaryButton, MaterialDesignOutlinedButton): the primary's edge and text on nothing.
                Assert.Equal(0,ColourOf(Presenter(outlined).Background).A);
                Assert.Equal(Color.Parse(fill),ColourOf(Presenter(outlined).BorderBrush));Assert.Equal(Color.Parse(fill),ColourOf(Presenter(outlined).Foreground));
                // Flat secondary (MaterialDesignFlatSecondaryButton): Material Design's secondary on the theme's background.
                Assert.Equal(Color.Parse(secondary),ColourOf(Presenter(flatSecondary).Foreground));Assert.Equal(0,ColourOf(Presenter(flatSecondary).Background).A);
            }
            app.RequestedThemeVariant=ThemeVariant.Light;Expect("#3F51B5","#FFFFFF","#007AC1");
            // Their text in the middle and semibold, as Material Design's buttons draw it in the WPF interface's pictures.
            Assert.All(filled.Append(outlined).Append(flatSecondary),b=>{Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center,b.HorizontalContentAlignment);Assert.Equal(FontWeight.SemiBold,b.FontWeight);});
            Assert.All(flat,b=>{Assert.Equal(FontWeight.SemiBold,b.FontWeight);Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center,b.HorizontalContentAlignment);});
            // Material Design's size: 32 high with 16,4 inside (the outlined PanelSecondaryButton 30 with 10,0), corners of 2, as wide as the
            // panel gives (WPF's button stretches). A button of no class keeps Fluent's, what ButtonClassParityTests takes for it.
            foreach(var b in filled.Concat(flat).Append(flatSecondary))
            {
                Assert.Equal(32,b.Bounds.Height,3);Assert.Equal(new Thickness(16,4),b.Padding);
                Assert.Equal(new CornerRadius(2),b.CornerRadius);Assert.Equal(panel.Bounds.Width,b.Bounds.Width,3);
            }
            Assert.Equal(30,outlined.Bounds.Height,3);Assert.Equal(new Thickness(10,0),outlined.Padding);Assert.Equal(new CornerRadius(2),outlined.CornerRadius);
            Assert.Equal(panel.Bounds.Width,outlined.Bounds.Width,3);
            Assert.Equal(new Thickness(8,5,8,6),plain.Padding);Assert.Equal(new CornerRadius(3),plain.CornerRadius);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Stretch,plain.HorizontalContentAlignment);Assert.Equal(Avalonia.Layout.VerticalAlignment.Stretch,plain.VerticalContentAlignment);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Left,plain.HorizontalAlignment);Assert.Equal(Avalonia.Layout.VerticalAlignment.Center,plain.VerticalAlignment);
            Assert.True(plain.Bounds.Width<panel.Bounds.Width/2);
            // A filled button stands on Material Design's raised shadow; on the pointer it keeps the primary and the shadow darkens to black
            // (in 180 ms); pressed, the white ripple at 26 % over the primary (#717EC8 for #3F51B5), the text as it was, not made smaller.
            Assert.All(filled,b=>Assert.Equal(ButtonShadows.Raised,Presenter(b).BoxShadow));
            var pressedOne=filled[3];
            var centre=pressedOne.TranslatePoint(new Point(pressedOne.Bounds.Width/2,pressedOne.Bounds.Height/2),window)!.Value;
            window.MouseMove(centre,RawInputModifiers.None);Ui.Settle(window);
            Assert.True(pressedOne.IsPointerOver);
            Assert.Equal(Primary,ColourOf(Presenter(pressedOne).Background));Assert.Equal(1,Presenter(pressedOne).Background!.Opacity,3);
            // The darker shadow is the style's value; the headless clock does not run the 180 ms transition to it.
            Assert.Equal(ButtonShadows.Darkened,Presenter(pressedOne).GetBaseValue(ContentPresenter.BoxShadowProperty).Value);
            window.MouseDown(centre,MouseButton.Left);Ui.Settle(window);
            Assert.True(pressedOne.IsPressed);
            Assert.Equal(Color.Parse("#717EC8"),ColourOf(Presenter(pressedOne).Background));Assert.Equal(Colors.White,ColourOf(Presenter(pressedOne).Foreground));
            Assert.Equal(1,Presenter(pressedOne).Foreground!.Opacity,3);
            Assert.True(pressedOne.RenderTransform is null||pressedOne.RenderTransform.Value.IsIdentity,"A pressed button is drawn smaller.");
            window.MouseUp(centre,MouseButton.Left);Ui.Settle(window);
            // A flat button pressed: its shade under the ripple of its text colour, 38 %.
            var flatCentre=flat[1].TranslatePoint(new Point(flat[1].Bounds.Width/2,flat[1].Bounds.Height/2),window)!.Value;
            window.MouseMove(flatCentre,RawInputModifiers.None);window.MouseDown(flatCentre,MouseButton.Left);Ui.Settle(window);
            var ripple=Assert.IsAssignableFrom<ISolidColorBrush>(Presenter(flat[1]).Background);
            Assert.Equal(Primary,ripple.Color);Assert.Equal(0.38,ripple.Opacity,3);
            window.MouseUp(flatCentre,MouseButton.Left);Ui.Settle(window);
            // On the pointer a flat or outlined button is shaded with its text colour at 16 %, as Material Design's are.
            foreach(var (button,colour) in new[]{(outlined,"#3F51B5"),(flat[1],"#3F51B5"),(flatSecondary,"#007AC1")})
            {
                var middle=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
                window.MouseMove(middle,RawInputModifiers.None);Ui.Settle(window);
                Assert.True(button.IsPointerOver);
                var shade=Assert.IsAssignableFrom<ISolidColorBrush>(Presenter(button).Background);
                Assert.Equal(Color.Parse(colour),shade.Color);Assert.Equal(0.16,shade.Opacity,3);
                Assert.Equal(Color.Parse(colour),ColourOf(Presenter(button).Foreground));
            }
            window.MouseMove(new Point(390,590),RawInputModifiers.None);Ui.Settle(window);
            app.RequestedThemeVariant=ThemeVariant.Dark;Expect("#7F86F2","#000000","#03A9F4");
            // Other colours of the settings: the theme service derives the same colours from them in both themes.
            var teal=Color.Parse("#009688");var amber=Color.Parse("#FFC107");
            ApplicationThemeService.ApplyPalette(app,teal,amber);
            app.RequestedThemeVariant=ThemeVariant.Light;
            var light=PrimaryPalette.Adjusted(teal,Color.Parse("#F1F1F1"));
            Expect(light.ToString(),PrimaryPalette.On(light).ToString(),PrimaryPalette.Adjusted(amber,Color.Parse("#F1F1F1")).ToString());
            app.RequestedThemeVariant=ThemeVariant.Dark;
            var dark=PrimaryPalette.Adjusted(teal,Color.Parse("#323232"));
            Expect(dark.ToString(),PrimaryPalette.On(dark).ToString(),amber.ToString());
            ApplicationThemeService.ApplyPalette(app,Primary,Secondary);
            // A button that cannot run is drawn at 38 %, a filled one still in the primary with its text (the WPF pictures: the drawing
            // window's Add view is #ADB4DA on the light #F1F1F1), not Fluent's grey disabled button.
            app.RequestedThemeVariant=ThemeVariant.Light;
            foreach(var b in filled.Concat(flat).Append(outlined).Append(flatSecondary))b.IsEnabled=false;
            Ui.Settle(window);
            Assert.All(filled.Concat(flat).Append(outlined).Append(flatSecondary),b=>Assert.Equal(0.38,b.Opacity,3));
            Assert.All(filled,b=>{Assert.Equal(Primary,ColourOf(Presenter(b).Background));Assert.Equal(Colors.White,ColourOf(Presenter(b).Foreground));});
            Assert.Equal(Primary,ColourOf(Presenter(outlined).BorderBrush));Assert.Equal(Primary,ColourOf(Presenter(outlined).Foreground));
        }
        finally{ApplicationThemeService.ApplyPalette(app,Primary,Secondary);app.RequestedThemeVariant=before;window.Close();}
    }

    [AvaloniaFact]
    public void TheInputsAreAsHighAsTheWpfOnes()
    {
        // Material Design's text box and combo box are 25 high at the WPF windows' font, MahApps' number box 28 with or without its buttons
        // (2026-12-08); Fluent's were 32 (TextControlThemeMinHeight, ComboBoxMinHeight). The text keeps Fluent's size and fits in them.
        var text=new TextBox{Text="Sketch 1"};
        var combo=new ComboBox{ItemsSource=new[]{"Document work plane"},SelectedIndex=0};
        var bare=new NumericUpDown{Value=0,ShowButtonSpinner=false};
        var number=new NumericUpDown{Value=10};
        var window=new Window{Width=400,Height=300,Content=new StackPanel{Width=323,Children={text,combo,bare,number}}};
        window.Show();
        try
        {
            Ui.Settle(window);
            Assert.Equal([25d,25,28,28],new Control[]{text,combo,bare,number}.Select(c=>c.Bounds.Height));
            var shown=new List<(Control Inner,Control Box)>();
            foreach(var box in new[]{text,Ui.All<TextBox>(bare).Single(),Ui.All<TextBox>(number).Single()})
                shown.Add((box.GetVisualDescendants().OfType<TextPresenter>().Single(),box));
            shown.Add((combo.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text=="Document work plane"),combo));
            Assert.All(shown,s=>
            {
                var top=s.Inner.TranslatePoint(default,s.Box)!.Value.Y;
                Assert.True(top>=1&&top+s.Inner.Bounds.Height<=s.Box.Bounds.Height-1,$"{s.Box.GetType().Name}: text at {top}, {s.Inner.Bounds.Height} high, in {s.Box.Bounds.Height}.");
            });
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task TheMainWindowHasTheWpfInterfacesColoursInTheLightAndTheDarkTheme()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            var before=Application.Current!.RequestedThemeVariant;
            try
            {
                window.Width=1450;window.Height=900;
                main.NewCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                // The focus on the document's tab, in no panel.
                Ui.All<ToggleButton>(window.DocumentTabs).First(b=>b.Classes.Contains("DocumentTab")).Focus();
                foreach(var dark in new[]{false,true})
                {
                    Application.Current.RequestedThemeVariant=dark?ThemeVariant.Dark:ThemeVariant.Light;Ui.Settle(window);
                    string Pick(string light,string darkValue)=>dark?darkValue:light;
                    // Behind the panels and documents: the docking theme's background; the ribbon and the dialogs: Material Design's.
                    Assert.Equal(Color.Parse(Pick("#F2F2F2","#252729")),ColourOf(window.Background));
                    var ribbon=Assert.IsType<Border>(window.Ribbon.Content);
                    Assert.Equal(Color.Parse(Pick("#F1F1F1","#323232")),ColourOf(ribbon.Background));
                    // The panels and the documents are cards with the docking theme's edge.
                    var cards=window.Dock.GetVisualDescendants().OfType<Border>().Where(b=>b.IsVisible&&b.Classes.Contains("DockFrame")).ToArray();
                    Assert.Contains(cards,c=>AutomationProperties.GetAutomationId(c)=="DocumentsCard");
                    Assert.True(cards.Length>=3,$"{cards.Length} cards");
                    Assert.All(cards,c=>
                    {
                        Assert.Equal(Color.Parse(Pick("#FFFFFF","#1C1E21")),ColourOf(c.Background));Assert.Equal(Color.Parse(Pick("#D1D1D1","#141517")),ColourOf(c.BorderBrush));
                        Assert.Equal(new Thickness(1),c.BorderThickness);Assert.Equal(new CornerRadius(4),c.CornerRadius);
                    });
                    // A panel's caption without the focus: grey on the theme's grey.
                    var headers=window.Dock.GetVisualDescendants().OfType<DockPanel>().Where(p=>p.IsVisible&&p.Classes.Contains("DockHeader")).ToArray();
                    Assert.NotEmpty(headers);
                    Assert.All(headers,h=>Assert.Equal(Color.Parse(Pick("#F2F2F2","#1C1E21")),ColourOf(h.Background)));
                    Assert.All(window.Dock.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.IsVisible&&t.Classes.Contains("DockTitle")),
                        t=>Assert.Equal(Color.Parse(Pick("#616161","#8C8C8C")),ColourOf(t.Foreground)));
                    // The side buttons: grey, framed while their panel is open; not filled with the accent.
                    var side=window.Dock.GetVisualDescendants().OfType<ToggleButton>().Where(b=>b.Classes.Contains("DockSideButton")).ToArray();
                    Assert.Contains(side,b=>b.IsChecked==true);Assert.Contains(side,b=>b.IsChecked!=true);
                    foreach(var button in side)
                    {
                        var presenter=Presenter(button);
                        Assert.Equal(Color.Parse(Pick("#616161","#8C8C8C")),ColourOf(presenter.Foreground));
                        if(button.IsChecked==true)
                        {
                            Assert.Equal(Color.Parse(Pick("#F2F2F2","#252729")),ColourOf(presenter.Background));
                            Assert.Equal(Color.Parse(Pick("#D1D1D1","#4D4F54")),ColourOf(presenter.BorderBrush));
                        }
                        else Assert.Equal(0,ColourOf(presenter.Background).A);
                    }
                    // The document's tab: the theme's grey box framed in darker grey.
                    var tab=Presenter(Ui.All<ToggleButton>(window.DocumentTabs).Single(b=>b.Classes.Contains("DocumentTab")&&b.IsChecked==true));
                    Assert.Equal(Color.Parse(Pick("#DADADA","#303134")),ColourOf(tab.Background));
                    Assert.Equal(Color.Parse("#6B6B6B"),ColourOf(tab.BorderBrush));
                    Assert.Equal(Color.Parse(Pick("#616161","#BBBBBB")),ColourOf(tab.Foreground));
                    // The ribbon: tabs 48 px high in 14 px, buttons in the primary colour.
                    var home=Ui.All<TabItem>(window.Ribbon).First(t=>t.IsSelected);
                    Assert.Equal(48,home.Bounds.Height,0.5);Assert.Equal(14,home.FontSize);Assert.True(home.Bounds.Width>=90);
                    var undo=Ui.All<Button>(window.Ribbon).First(b=>b.GetType().Name=="RibbonButton"&&b.IsEffectivelyVisible);
                    Assert.Equal(Color.Parse(Pick("#3F51B5","#7F86F2")),ColourOf(Presenter(undo).Foreground));
                    // The title bar: MetroWindow's darker primary while the window is active, grey while another is; its text white.
                    window.TitleBar.Classes.Set("inactive",false);Ui.Settle(window);
                    Assert.Equal(Color.Parse("#002984"),ColourOf(window.TitleBar.Background));
                    Assert.Equal(Colors.White,ColourOf(window.TitleText.Foreground));
                    window.TitleBar.Classes.Set("inactive",true);Ui.Settle(window);
                    Assert.Equal(Color.Parse("#808080"),ColourOf(window.TitleBar.Background));
                    window.TitleBar.Classes.Set("inactive",!window.IsActive);
                    // Text in Material Design's 90 % black or white.
                    Assert.Equal(Color.Parse(Pick("#E5000000","#E5FFFFFF")),ColourOf(window.Foreground));
                }
                // A dialog dims the window as Material Design's does once it has faded in.
                Assert.Equal(Color.Parse("#50000000"),DialogHost.DimColour);
            }
            finally{Application.Current.RequestedThemeVariant=before;window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task TheModelTreesSelectedRowIsAFaintGreyUnderThePrimaryMarkerAsInTheWpfTree()
    {
        var session=await PanelSession.OpenAsync();
        await using(session)
        {
            var before=Application.Current!.RequestedThemeVariant;
            try
            {
                await session.AddBoxAsync("Block");
                var view=session.View<ModelTreeToolboxView>();
                var tree=PanelSession.Named<TreeView>(view,"ModelTree");
                static IEnumerable<ModelTreeItemViewModel> All(IEnumerable<ModelTreeItemViewModel> rows)
                {foreach(var row in rows){yield return row;foreach(var child in All(row.Children))yield return child;}}
                foreach(var row in All(session.Main.ModelTree.Items).ToList())row.IsExpanded=true;
                await PanelSession.Settle();
                session.Document.Selection.Replace([session.Target("Block")]);
                await PanelSession.Until(()=>tree.SelectedItem is ModelTreeItemViewModel {Name:"Block"},"the tree to select Block");
                foreach(var dark in new[]{false,true})
                {
                    Application.Current.RequestedThemeVariant=dark?ThemeVariant.Dark:ThemeVariant.Light;await PanelSession.Settle();
                    // WPF's template: #1F808080 under the row and a 3 px marker in the primary colour; not Fluent's accent fill.
                    var item=tree.GetVisualDescendants().OfType<TreeViewItem>().Single(i=>i.IsSelected);
                    var root=item.GetVisualDescendants().OfType<Border>().First(b=>b.TemplatedParent==item&&(b.Name=="PART_LayoutRoot"||b.Classes.Contains("TreeViewItemLayoutRoot")));
                    Assert.Equal(Color.Parse("#1F808080"),ColourOf(root.Background));
                    var marker=item.GetVisualDescendants().OfType<Border>().First(b=>b.Classes.Contains("RowMarker"));
                    Assert.True(marker.IsVisible);
                    Assert.Equal(Color.Parse(dark?"#7F86F2":"#3F51B5"),ColourOf(marker.Background));
                }
            }
            finally{Application.Current.RequestedThemeVariant=before;}
        }
    }

    [AvaloniaFact]
    public async Task APanelWithTheFocusHasTheActiveCaptionAndItsSideButtonTheAccent()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            var before=Application.Current!.RequestedThemeVariant;
            try
            {
                Application.Current.RequestedThemeVariant=ThemeVariant.Light;
                main.NewCommand.Execute(null);Dispatcher.UIThread.RunJobs();Ui.Settle(window);
                var frame=window.Dock.GetVisualDescendants().OfType<Border>().First(b=>b.IsVisible&&b.Classes.Contains("DockFrame")&&Ui.All<TextBox>(b).Any(t=>t.IsEffectivelyVisible));
                var id=AutomationProperties.GetAutomationId(frame);
                Ui.All<TextBox>(frame).First(t=>t.IsEffectivelyVisible).Focus();Ui.Settle(window);
                Assert.True(frame.IsKeyboardFocusWithin);
                var header=frame.GetVisualDescendants().OfType<DockPanel>().First(p=>p.Classes.Contains("DockHeader"));
                Assert.Equal(Color.Parse("#E8E8E8"),ColourOf(header.Background));
                Assert.Equal(Colors.Black,ColourOf(header.GetVisualDescendants().OfType<TextBlock>().First(t=>t.Classes.Contains("DockTitle")).Foreground));
                var button=window.Dock.GetVisualDescendants().OfType<ToggleButton>().Single(b=>AutomationProperties.GetAutomationId(b)=="ToggleDockButton_"+id);
                Assert.Contains("focused",button.Classes);
                Assert.Equal(Color.Parse("#3574F0"),ColourOf(Presenter(button).Background));
                Assert.Equal(Colors.White,ColourOf(Presenter(button).Foreground));
                // The focus elsewhere (the document's tab): the caption and the button go back.
                Ui.All<ToggleButton>(window.DocumentTabs).First(b=>b.Classes.Contains("DocumentTab")).Focus();Ui.Settle(window);
                Assert.False(frame.IsKeyboardFocusWithin);
                Assert.DoesNotContain("focused",button.Classes);
                Assert.Equal(Color.Parse("#F2F2F2"),ColourOf(header.Background));
            }
            finally{Application.Current.RequestedThemeVariant=before;window.CloseAfterSmoke();}
        }
    }
}
