using System.Text.Json;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (FreeCAD's Customize, Keyboard; the last of the candidates left): the main window's shortcuts are a table,
/// the user gives a shortcut other keys or none in the settings, and only keys the window can use are taken.
/// </summary>
public sealed class WindowShortcutsTests
{
    [Theory]
    [InlineData("Ctrl+N",2,"N","Ctrl+N")][InlineData("ctrl + shift + s",3,"S","Ctrl+Shift+S")][InlineData("Shift+Control+K",3,"K","Ctrl+Shift+K")]
    [InlineData("Alt+F11",4,"F11","Alt+F11")][InlineData("F3",0,"F3","F3")][InlineData("Ctrl+`",2,"`","Ctrl+`")][InlineData("Ctrl+1",2,"1","Ctrl+1")]
    [InlineData("alt+left",4,"Left","Alt+Left")][InlineData("Ctrl+Alt+Shift+PageDown",7,"PageDown","Ctrl+Alt+Shift+PageDown")][InlineData(" ctrl+space ",2,"Space","Ctrl+Space")]
    public void ACombinationIsReadInAnyOrderAndCaseAndWrittenOneWay(string text,int modifiers,string key,string written)
    {
        Assert.True(ShortcutText.TryParse(text,out var keys));
        Assert.Equal(new ShortcutKeys(modifiers,key),keys);Assert.Equal(written,keys.ToString());
        // What is written is read back as the same.
        Assert.True(ShortcutText.TryParse(written,out var again));Assert.Equal(keys,again);
    }

    [Theory]
    [InlineData(null)][InlineData("")][InlineData("  ")][InlineData("Ctrl")][InlineData("Ctrl+Shift")][InlineData("Ctrl+N+M")][InlineData("Ctrl+Ctrl+N")]
    [InlineData("Ctrl+F13")][InlineData("Ctrl+Num5")][InlineData("Ctrl++")][InlineData("Win+K")][InlineData("Ctrl+é")][InlineData("K+")]
    public void TextThatIsNoCombinationIsRefused(string? text)=>Assert.False(ShortcutText.TryParse(text,out _));

    [Theory]
    // With Ctrl or Alt, or a function key.
    [InlineData("Ctrl+K",true)][InlineData("Ctrl+Shift+K",true)][InlineData("Ctrl+5",true)][InlineData("Alt+Left",true)][InlineData("Alt+F11",true)][InlineData("Ctrl+Space",true)]
    [InlineData("F6",true)][InlineData("Shift+F6",true)][InlineData("Ctrl+F4",true)][InlineData("Ctrl+`",true)]
    // A letter or a digit alone or with Shift is typing and the 3D view's own keys; so are the named keys alone.
    [InlineData("K",false)][InlineData("Shift+K",false)][InlineData("5",false)][InlineData("Space",false)][InlineData("Delete",false)][InlineData("Shift+Left",false)]
    // The system's: help and the menu, closing the window, the menus' letters, and the characters some keyboards type with Ctrl+Alt.
    [InlineData("F1",false)][InlineData("F10",false)][InlineData("Alt+F4",false)][InlineData("Alt+K",false)][InlineData("Alt+5",false)][InlineData("Ctrl+Alt+K",false)]
    [InlineData("Shift+F1",true)][InlineData("Ctrl+Alt+F4",true)]
    public void TheWindowTakesOnlyKeysItCanUse(string text,bool allowed)
    {
        Assert.True(ShortcutText.TryParse(text,out var keys),text);
        Assert.Equal(allowed,ShortcutText.IsAllowed(keys));
    }

    [Theory][InlineData("en-US")][InlineData("zh-CN")][InlineData("ja-JP")]
    public void TheTableIsSoundAndEveryShortcutHasANameInEveryLanguage(string culture)
    {
        var all=WindowShortcuts.All;
        Assert.Equal(all.Count,all.Select(s=>s.Id).Distinct().Count());
        // Every default is a combination, written the one way, that no other shortcut has; nothing is wrong with the table as it is.
        Assert.All(all,s=>{Assert.True(ShortcutText.TryParse(s.DefaultKeys,out var keys),s.Id);Assert.Equal(s.DefaultKeys,keys.ToString());});
        Assert.Equal(all.Count,all.Select(s=>s.DefaultKeys).Distinct().Count());
        Assert.Empty(WindowShortcuts.Problems(null));Assert.Empty(WindowShortcuts.Problems(new Dictionary<string,string>()));
        // The defaults that hold neither Ctrl nor Alt are function keys.
        Assert.All(all,s=>{ShortcutText.TryParse(s.DefaultKeys,out var keys);Assert.True(ShortcutText.IsAllowed(keys),s.DefaultKeys);});
        // A second shortcut of a command follows the first and runs the same command.
        foreach(var second in all.Where(s=>s.Id.EndsWith('2')))
        {var first=all.Single(s=>s.Id==second.Id[..^1]);Assert.Equal((first.Command,first.Parameter,first.NameKey),(second.Command,second.Parameter,second.NameKey));}
        var names=new System.Globalization.CultureInfo(culture);
        Assert.All(all,s=>Assert.False(string.IsNullOrWhiteSpace(Strings.ResourceManager.GetString(s.NameKey,names)),s.NameKey));
        foreach(var key in new[]{"Shortcuts","ShortcutsHint","ShortcutCommand","ShortcutKeys","ShortcutDefault","ShortcutReset","ShortcutClear","ShortcutSecond","ShortcutInvalid","ShortcutNotAllowed","ShortcutDuplicate"})
            Assert.False(string.IsNullOrWhiteSpace(Strings.ResourceManager.GetString(key,names)),key);
    }

    [Fact]
    public void TheUsersKeysReplaceTheDefaultsAndWhatIsWrongWithThemIsFound()
    {
        var chosen=new Dictionary<string,string>{["ZoomWindow"]="Ctrl+Shift+W",["PrintView"]="",["MaximizeView"]="F6"};
        var resolved=WindowShortcuts.Resolve(chosen).ToDictionary(r=>r.Shortcut.Id,r=>r.Keys?.ToString());
        Assert.Equal("Ctrl+Shift+W",resolved["ZoomWindow"]);Assert.Null(resolved["PrintView"]);Assert.Equal("F6",resolved["MaximizeView"]);
        // The others keep their defaults, the second shortcut of the changed command too.
        Assert.Equal("Ctrl+N",resolved["New"]);Assert.Equal("Ctrl+Space",resolved["MaximizeView2"]);
        Assert.Empty(WindowShortcuts.Problems(chosen));

        // The same keys twice (here another shortcut's default): both are named. Keys taken away free them for another.
        Assert.Equal(new[]{("New","Duplicate"),("ZoomWindow","Duplicate")},WindowShortcuts.Problems(new Dictionary<string,string>{["ZoomWindow"]="Ctrl+N"}).Order());
        Assert.Empty(WindowShortcuts.Problems(new Dictionary<string,string>{["ZoomWindow"]="Ctrl+N",["New"]=""}));
        Assert.Empty(WindowShortcuts.Problems(new Dictionary<string,string>{["ZoomWindow"]="Ctrl+N",["New"]="Ctrl+B"}));
        // No combination, and one the window cannot use.
        Assert.Equal(new[]{("ZoomWindow","Invalid")},WindowShortcuts.Problems(new Dictionary<string,string>{["ZoomWindow"]="Ctrl+"}));
        Assert.Equal(new[]{("ZoomWindow","NotAllowed")},WindowShortcuts.Problems(new Dictionary<string,string>{["ZoomWindow"]="W"}));
        // Unreadable text has no keys when it is resolved.
        Assert.Null(WindowShortcuts.Resolve(new Dictionary<string,string>{["ZoomWindow"]="nonsense"}).Single(r=>r.Shortcut.Id=="ZoomWindow").Keys);
    }

    [Fact]
    public void SavedShortcutsThatCannotBeUsedAreDroppedAndTheRestIsKeptAsWritten()
    {
        var settings=JsonSerializer.Deserialize<CadoryxApplicationSettings>("{}")!;settings.Normalize();
        Assert.Empty(settings.Shortcuts);
        settings=JsonSerializer.Deserialize<CadoryxApplicationSettings>(
            """{"Shortcuts":{"ZoomWindow":"ctrl+shift+w","PrintView":"","New":"N","Gone":"Ctrl+K","Save":"Ctrl+","Undo":null}}""")!;
        settings.Normalize();
        // Kept: a usable combination, written the one way, and keys taken away. Dropped: a shortcut that is not in the table,
        // a letter alone, text that is no combination, and no text at all.
        Assert.Equal(new Dictionary<string,string>{["ZoomWindow"]="Ctrl+Shift+W",["PrintView"]=""},settings.Shortcuts);
        // A copy has its own table, and the settings go through the file as they are.
        var copy=settings.Clone();copy.Shortcuts["ZoomWindow"]="Ctrl+Shift+Q";Assert.Equal("Ctrl+Shift+W",settings.Shortcuts["ZoomWindow"]);
        var again=JsonSerializer.Deserialize<CadoryxApplicationSettings>(JsonSerializer.Serialize(settings))!;again.Normalize();
        Assert.Equal(settings.Shortcuts,again.Shortcuts);
        settings.Shortcuts=null!;settings.Normalize();Assert.Empty(settings.Shortcuts);
    }

    [Fact]
    public void TheSettingsListTheShortcutsAndApplyOnlyKeysWithoutFault()
    {
        var store=new Store();CadoryxApplicationSettings? applied=null;
        var saved=new CadoryxApplicationSettings();saved.Shortcuts["ZoomWindow"]="Ctrl+Shift+W";
        var vm=new ApplicationSettingsViewModel(saved,store,s=>applied=s);
        Assert.Same(vm.Shortcuts,vm.Sections[^1]);Assert.Equal(Strings.Shortcuts,vm.Shortcuts.Title);
        var rows=vm.Shortcuts.Rows;
        Assert.Equal(WindowShortcuts.All.Select(s=>s.Id),rows.Select(r=>r.Shortcut.Id));
        ShortcutRowViewModel Row(string id)=>rows.Single(r=>r.Shortcut.Id==id);
        // A row has the command's name, its keys now and its default keys; a second shortcut of a command says so.
        Assert.Equal((Strings.ZoomWindow,"Ctrl+Shift+W","Ctrl+B",true),(Row("ZoomWindow").Name,Row("ZoomWindow").Keys,Row("ZoomWindow").DefaultKeys,Row("ZoomWindow").IsChanged));
        Assert.Equal((Strings.New,"Ctrl+N",false),(Row("New").Name,Row("New").Keys,Row("New").IsChanged));
        Assert.Equal(Strings.Redo+" "+Strings.ShortcutSecond,Row("Redo2").Name);Assert.Equal(Strings.Redo,Row("Redo").Name);
        Assert.False(vm.Shortcuts.HasErrors);

        // Keys another shortcut has: both rows say so at once, and nothing is applied; the section with the fault is shown.
        Row("PrintView").Keys="ctrl+n";
        Assert.Equal(Strings.ShortcutDuplicate,Row("PrintView").Error);Assert.Equal(Strings.ShortcutDuplicate,Row("New").Error);Assert.True(vm.Shortcuts.HasErrors);
        vm.SelectedSection=vm.General;
        Assert.False(vm.TryApply());Assert.Null(applied);Assert.Same(vm.Shortcuts,vm.SelectedSection);Assert.NotNull(vm.ValidationError);
        // A letter alone, and text that is no combination.
        Row("PrintView").Keys="P";Assert.Equal(Strings.ShortcutNotAllowed,Row("PrintView").Error);Assert.Null(Row("New").Error);
        Row("PrintView").Keys="Ctrl+";Assert.Equal(Strings.ShortcutInvalid,Row("PrintView").Error);
        Assert.False(vm.TryApply());
        // Its button puts a row back; keys taken away are no fault.
        Row("PrintView").ResetCommand.Execute(null);Assert.Equal("Ctrl+P",Row("PrintView").Keys);Assert.False(Row("PrintView").IsChanged);Assert.False(vm.Shortcuts.HasErrors);
        Row("PrintView").ClearCommand.Execute(null);Assert.Equal("",Row("PrintView").Keys);Assert.True(Row("PrintView").IsChanged);Assert.Null(Row("PrintView").Error);
        Row("MaximizeView").Keys="f6";

        // Applied: what differs from the defaults is saved, written the one way, and handed to the application.
        Assert.True(vm.TryApply());Assert.Null(vm.ValidationError);
        var expected=new Dictionary<string,string>{["ZoomWindow"]="Ctrl+Shift+W",["PrintView"]="",["MaximizeView"]="F6"};
        Assert.Equal(expected,applied!.Shortcuts);
        var loaded=store.Load();loaded.Normalize();Assert.Equal(expected,loaded.Shortcuts);

        // Reset to defaults: every row has its default keys again, and nothing is saved for them.
        vm.ResetToDefaults();
        Assert.All(rows,r=>{Assert.Equal(r.DefaultKeys,r.Keys);Assert.False(r.IsChanged);});
        Assert.True(vm.TryApply());Assert.Empty(applied.Shortcuts);
    }

    private sealed class Store : IApplicationSettingsStore
    {
        private string json="{}";
        public CadoryxApplicationSettings Load()=>JsonSerializer.Deserialize<CadoryxApplicationSettings>(json)!;
        public void Save(CadoryxApplicationSettings settings)=>json=JsonSerializer.Serialize(settings);
    }
}
