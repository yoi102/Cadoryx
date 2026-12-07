using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls.Pickers;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Ava.Views.Settings;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Tests.Ava.Dialogs;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Xunit;

namespace Cadoryx.Tests.Ava.Parity;

/// <summary>
/// The recent colours of the colour pickers (MahApps' ColorPicker in the WPF interface: one list for every picker, kept for the session,
/// the latest first, at most ten, a colour added when the picker's drop-down closes). Avalonia's picker has none; a row beside each picker
/// shows them and gives one back to its picker on a click.
/// </summary>
public sealed class RecentColorTests
{
    private static readonly Color Blue=Color.FromRgb(0x33,0x66,0x99),Green=Color.FromRgb(0x10,0x80,0x20);
    private static Button[] Swatches(RecentColorRow row)=>[..row.Children.OfType<Button>()];
    private static DropDownButton DropDown(ColorPicker picker)=>picker.GetVisualDescendants().OfType<DropDownButton>().Single();
    /// <summary>Opens the picker's drop-down with a click, picks <paramref name="color"/> in it and closes it, as the user does.</summary>
    private static void Choose(ColorPicker picker,Color color)
    {
        var dropDown=DropDown(picker);
        Ui.Click(dropDown);
        Assert.True(dropDown.Flyout!.IsOpen,"The picker's drop-down did not open.");
        picker.Color=color;
        dropDown.Flyout.Hide();
        Ui.Settle(TopLevel.GetTopLevel(picker)!);
    }

    [Fact]
    public void TheListKeepsTheLatestFirstMovesAColourChosenAgainAndHoldsTen()
    {
        RecentColors.Items.Clear();
        try
        {
            foreach(byte r in new byte[]{1,2,3,2})RecentColors.Add(Color.FromRgb(r,0,0));
            // MahApps' AddColorToRecentColors gave 1; 2,1; 3,2,1; 2,3,1.
            Assert.Equal(new byte[]{2,3,1},RecentColors.Items.Select(c=>c.R));
            for(byte r=10;r<30;r++)RecentColors.Add(Color.FromRgb(r,0,0));
            Assert.Equal(RecentColors.Maximum,RecentColors.Items.Count);
            Assert.Equal(Enumerable.Range(20,10).Reverse().Select(i=>(byte)i),RecentColors.Items.Select(c=>c.R));
        }
        finally{RecentColors.Items.Clear();}
    }

    [AvaloniaFact]
    public void AColourChosenInOnePickerIsOfferedBesideEveryPickerAndGivenBackOnAClick()
    {
        RecentColors.Items.Clear();
        var first=new ColorPicker{Color=Colors.White};var second=new ColorPicker{Color=Colors.Black};
        var firstRow=new RecentColorRow{Picker=first};var secondRow=new RecentColorRow{Picker=second};
        var firstLine=new DockPanel();firstLine.Children.Add(first);firstLine.Children.Add(firstRow);DockPanel.SetDock(first,Avalonia.Controls.Dock.Left);
        var secondLine=new DockPanel();secondLine.Children.Add(second);secondLine.Children.Add(secondRow);DockPanel.SetDock(second,Avalonia.Controls.Dock.Left);
        var panel=new StackPanel();panel.Children.Add(firstLine);panel.Children.Add(secondLine);
        var window=new Window{Width=700,Height=400,Content=panel};
        window.Show();Ui.Settle(window);
        try
        {
            // Nothing chosen yet: no row; a colour set by the program (a binding) is not a choice.
            Assert.False(firstRow.IsVisible);Assert.False(secondRow.IsVisible);
            first.Color=Colors.Red;Ui.Settle(window);
            Assert.Empty(RecentColors.Items);
            // A colour chosen in the first picker's drop-down is added when it closes, and both rows show it.
            Choose(first,Blue);
            Assert.Equal(new[]{Blue},RecentColors.Items);
            Assert.True(firstRow.IsVisible);Assert.True(secondRow.IsVisible);
            var swatch=Assert.Single(Swatches(secondRow));
            Assert.Equal("#336699",ToolTip.GetTip(swatch));Assert.Equal("RecentColor",Avalonia.Automation.AutomationProperties.GetAutomationId(swatch));
            // A click on it gives it to the second picker.
            Ui.Click(swatch);
            Assert.Equal(Blue,second.Color);Assert.Single(Swatches(firstRow));
            // Closing a drop-down adds the picker's colour even unchanged (as MahApps); a colour chosen again moves to the front.
            Choose(second,Green);Choose(first,Blue);
            Assert.Equal(new[]{Blue,Green},RecentColors.Items);
            Assert.Equal(new[]{"#336699","#108020"},Swatches(firstRow).Select(s=>(string?)ToolTip.GetTip(s)));
        }
        finally{window.Close();}
        // A row that is gone is not kept by the session's list: it no longer follows it.
        int shown=Swatches(firstRow).Length;
        RecentColors.Add(Colors.Gold);
        Assert.Equal(shown,Swatches(firstRow).Length);
        RecentColors.Items.Clear();
    }

    /// <summary>The views of the interface with their colour pickers shown (the pickers in templates made by their view models).</summary>
    private static IEnumerable<(string Name,Control View)> ViewsWithPickers()
    {
        yield return("DocumentResourcesDialog",new DocumentResourcesDialog());
        var material=new MaterialAppearanceEditor();
        material.FindControl<StackPanel>("AppearanceFields")!.DataContext=new MaterialAppearanceEditorViewModel();
        foreach(var expander in material.GetLogicalDescendants().OfType<Expander>())expander.IsExpanded=true;
        yield return("MaterialAppearanceEditor",material);
        yield return("SectionSettingsWindow",new SectionSettingsWindow());
        var settings=new ApplicationSettingsView();
        settings.FindControl<ContentControl>("SectionContent")!.Content=new GeneralApplicationSettingsViewModel(new CadoryxGeneralSettings());
        yield return("ApplicationSettingsView",settings);
        yield return("DocumentSettingsWindow",new DocumentSettingsWindow());
        yield return("PropertiesToolboxView",new PropertiesToolboxView());
    }

    [AvaloniaFact]
    public void EveryColourPickerOfTheInterfaceHasItsRecentColoursBesideIt()
    {
        int pickers=0;
        foreach(var (name,view) in ViewsWithPickers())
        {
            var window=view as Window??new Window{Width=1000,Height=900,Content=view};
            window.Show();Ui.Settle(window);
            try
            {
                var found=Ui.Logical<ColorPicker>(window).ToArray();
                var rows=Ui.Logical<RecentColorRow>(window).ToArray();
                Assert.NotEmpty(found);
                foreach(var picker in found)
                {
                    var row=Assert.Single(rows,r=>ReferenceEquals(r.Picker,picker));
                    // Beside it: in the same panel.
                    Assert.Same(picker.GetVisualParent(),row.GetVisualParent());
                }
                Assert.Equal(found.Length,rows.Length);
                pickers+=found.Length;
            }
            finally{window.Close();}
        }
        // Nine pickers in six views; the material's surface template is shown twice (front and back).
        Assert.Equal(10,pickers);
    }

    [AvaloniaFact]
    public void TheSettingsPickersShareTheirRecentColoursAndAClickSetsTheSetting()
    {
        RecentColors.Items.Clear();
        var general=new GeneralApplicationSettingsViewModel(new CadoryxGeneralSettings());
        var view=new ApplicationSettingsView();
        var window=new Window{Width=900,Height=900,Content=view};
        window.Show();
        view.FindControl<ContentControl>("SectionContent")!.Content=general;Ui.Settle(window);
        try
        {
            var primary=Ui.ById<ColorPicker>(view,"PrimaryColor");var secondary=Ui.ById<ColorPicker>(view,"SecondaryColor");
            // The WPF settings' pickers add on every change (AddToRecentColorsTrigger SelectedColorChanged): the colours they show are
            // offered from the start, and a colour set in a picker is added without its drop-down.
            Assert.All(Ui.Logical<RecentColorRow>(view),r=>Assert.Equal(RecentColorTrigger.ColorChanged,r.Trigger));
            Assert.Contains(Color.FromUInt32(general.PrimaryColor),RecentColors.Items);Assert.Contains(Color.FromUInt32(general.SecondaryColor),RecentColors.Items);
            primary.Color=Blue;Ui.Settle(window);
            Assert.Equal(Blue,RecentColors.Items[0]);
            Assert.Equal(0xFF336699u,general.PrimaryColor);
            var row=Ui.Logical<RecentColorRow>(view).Single(r=>ReferenceEquals(r.Picker,secondary));
            Ui.Click(Swatches(row).Single(s=>(string?)ToolTip.GetTip(s)=="#336699"));
            Assert.Equal(0xFF336699u,general.SecondaryColor);
            // Closing the drop-down adds nothing more there (MahApps adds on the one trigger chosen).
            RecentColors.Items.Clear();
            var dropDown=DropDown(primary);Ui.Click(dropDown);dropDown.Flyout!.Hide();Ui.Settle(window);
            Assert.Empty(RecentColors.Items);
        }
        finally{window.Close();RecentColors.Items.Clear();}
    }

    /// <summary>Every ColorPicker written in the views' XAML has a row of recent colours bound to it by name, in the same file.</summary>
    [Fact]
    public void NoPickerInTheViewsIsWithoutItsRow()
    {
        var views=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(SourceFile())!,"..","..","Cadoryx.Avalonia","Views"));
        Assert.True(Directory.Exists(views),views);
        int count=0;
        foreach(var file in Directory.EnumerateFiles(views,"*.axaml",SearchOption.AllDirectories))
        {
            var text=File.ReadAllText(file);
            foreach(Match picker in Regex.Matches(text,@"<ColorPicker\b[^>]*>"))
            {
                count++;
                var name=Regex.Match(picker.Value,@"\bName=""([^""]+)""");
                Assert.True(name.Success,$"{Path.GetFileName(file)}: a ColorPicker without a name.");
                Assert.Contains($"Picker=\"{{Binding #{name.Groups[1].Value}}}\"",text);
            }
        }
        Assert.Equal(9,count);
    }
    private static string SourceFile([CallerFilePath] string path="")=>path;
}
