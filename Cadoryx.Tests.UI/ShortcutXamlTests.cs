using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (FreeCAD's Customize, Keyboard): the table of the main window's shortcuts and the window's XAML say the same,
/// and the settings have a page that lists the shortcuts.
/// </summary>
public sealed class ShortcutXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Design="http://schemas.microsoft.com/expression/blend/2008";
    private static string Path(string relative,[CallerFilePath] string source="")=>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source)!,"..","Cadoryx.wpf",relative);

    [Fact]
    public void TheTableOfTheShortcutsHasTheKeysTheWindowsXamlBinds()
    {
        var window=XDocument.Load(Path("MainWindow.xaml"));
        // The XAML's bindings as the table writes them: the command without its braces, the keys as text.
        string Keys(XElement binding)
        {
            string key=(string)binding.Attribute("Key")!;
            key=key.Length==2&&key[0]=='D'&&char.IsDigit(key[1])?key[1..]:key=="Oem3"?"`":key;
            string modifiers=((string?)binding.Attribute("Modifiers")??"").Replace("Control","Ctrl",StringComparison.Ordinal);
            Assert.True(ShortcutText.TryParse(modifiers.Length==0?key:modifiers+"+"+key,out var keys),key);
            return keys.ToString();
        }
        var xaml=window.Descendants(Presentation+"KeyBinding").Select(b=>
            (Command:((string)b.Attribute("Command")!)["{Binding ".Length..^1],Parameter:(string?)b.Attribute("CommandParameter"),Keys:Keys(b))).ToList();
        // In the same order; the search of the commands is the window's own and only in the table.
        var table=WindowShortcuts.All.Where(s=>s.Command!="SearchCommands").Select(s=>(s.Command,s.Parameter,Keys:s.DefaultKeys)).ToList();
        Assert.Equal(table,xaml);
        // The window makes its bindings from the table, at start and when the settings are applied, and tells the 3D views the keys.
        string code=File.ReadAllText(Path("MainWindow.xaml.cs"));
        Assert.Contains("WindowShortcutBindings.Apply(this, _viewModel, _viewModel.ApplicationSettings.Shortcuts, _searchCommand)",code);
        Assert.Contains("nameof(MainWindowViewModel.ApplicationSettings)) ApplyShortcuts();",code);
        Assert.Contains("Controls.OcctViewportHost.WindowKeys =",code);Assert.Contains("WindowShortcutBindings.ShowKeys(SearchRoots, bound)",code);
    }

    [Fact]
    public void TheSettingsHaveAPageOfTheShortcuts()
    {
        var settings=XDocument.Load(Path(System.IO.Path.Combine("Views","Settings","ApplicationSettingsView.xaml")));
        var template=Assert.Single(settings.Descendants(Presentation+"DataTemplate"),t=>((string?)t.Attribute("DataType"))?.Contains("ShortcutsApplicationSettingsViewModel")==true);
        Assert.Single(template.Descendants(),e=>e.Name.LocalName=="ShortcutsSettingsView");
        // The page scrolls: the list is longer than the dialog.
        Assert.Single(template.Elements(Presentation+"ScrollViewer"));

        var view=XDocument.Load(Path(System.IO.Path.Combine("Views","Settings","ShortcutsSettingsView.xaml")));
        Assert.Contains("ShortcutsApplicationSettingsViewModel",(string)view.Root!.Attribute(Design+"DataContext")!);
        var rows=Assert.Single(view.Descendants(Presentation+"ItemsControl"));
        Assert.Equal("{Binding Rows}",(string?)rows.Attribute("ItemsSource"));
        var row=Assert.Single(rows.Descendants(Presentation+"DataTemplate"));
        Assert.Contains("ShortcutRowViewModel",(string)row.Attribute("DataType")!);
        // The keys are edited in a box that takes the keys pressed in it and tells the view model at once.
        var box=Assert.Single(row.Descendants(Presentation+"TextBox"));
        Assert.Equal("{Binding Keys, UpdateSourceTrigger=PropertyChanged}",(string?)box.Attribute("Text"));Assert.Equal("OnKeysPreviewKeyDown",(string?)box.Attribute("PreviewKeyDown"));
        Assert.Equal("{Binding Name}",(string?)box.Attribute(XName.Get("AutomationProperties.Name")));
        // The name, the default keys, what is wrong, and the two buttons, each with a name for the tooltip and for screen readers.
        var texts=row.Descendants(Presentation+"TextBlock").Select(t=>(string?)t.Attribute("Text")).ToList();
        Assert.Equal(new[]{"{Binding Name}","{Binding DefaultKeys}","{Binding Error}"},texts);
        var buttons=row.Descendants(Presentation+"Button").ToList();
        Assert.Equal(new[]{"{Binding ResetCommand}","{Binding ClearCommand}"},buttons.Select(b=>(string?)b.Attribute("Command")));
        Assert.All(buttons,b=>{Assert.NotNull(b.Attribute("ToolTip"));Assert.Equal((string?)b.Attribute("ToolTip"),(string?)b.Attribute(XName.Get("AutomationProperties.Name")));});
        Assert.Equal("{Binding IsChanged}",(string?)buttons[0].Attribute("IsEnabled"));
        // The hint says how keys are given and that the 3D view's own keys are not here.
        Assert.Single(view.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute(X+"Name")=="ShortcutsHintText");
    }
}
