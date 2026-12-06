using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04 (user: "软件打开时候应该是开始导航的…而不是直接一个空的3d的document"): the start page stands in place of the documents
/// while none is open, and the program opens on it unless that is turned off.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task TheStartPageStandsInForTheDocumentsWhileNoneIsOpen()
    {
        await using var f=new Fixture();
        var changed=new List<string>();f.Main.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);
        // No document: the start page. It offers what always worked without one.
        Assert.True(f.Main.IsStartPageVisible);Assert.True(f.Main.ShowStartPage);Assert.True(f.Main.ApplicationSettings.General.ShowStartPage);
        Assert.True(f.Main.NewCommand.CanExecute(null));Assert.True(f.Main.OpenFileCommand.CanExecute(null));
        // A document: the page goes; all documents closed without leaving: it is back.
        await New(f.Main);
        Assert.False(f.Main.IsStartPageVisible);Assert.Contains(nameof(f.Main.IsStartPageVisible),changed);
        await New(f.Main);Assert.False(f.Main.IsStartPageVisible);
        f.BatchReply=rows=>Task.FromResult<IReadOnlyList<SaveDecision>?>(rows.Select(_=>SaveDecision.Discard).ToArray());
        changed.Clear();Assert.True(await f.Main.CloseAllAsync());
        Assert.Empty(f.Main.Documents);Assert.True(f.Main.IsStartPageVisible);Assert.Contains(nameof(f.Main.IsStartPageVisible),changed);

        // The setting says how the program opens, and is saved when it is changed on the page; the page itself stays while no document is open.
        changed.Clear();int saves=f.SettingsSaves;
        f.Main.ShowStartPage=false;
        Assert.False(f.Main.ApplicationSettings.General.ShowStartPage);Assert.Equal(saves+1,f.SettingsSaves);Assert.Contains(nameof(f.Main.ShowStartPage),changed);
        Assert.True(f.Main.IsStartPageVisible);
        f.Main.ShowStartPage=false;Assert.Equal(saves+1,f.SettingsSaves);
        // The settings window shows it and gives it back.
        f.Main.OpenApplicationSettingsCommand.Execute(null);var offered=f.SettingsOffered!;
        Assert.Null(f.SettingsPage);
        // The start page's own settings button opens them on the page of the mouse and the keys (2026-12-06).
        f.Main.OpenApplicationSettingsCommand.Execute("Interaction");Assert.Equal("Interaction",f.SettingsPage);
        f.Main.OpenApplicationSettingsCommand.Execute(null);offered=f.SettingsOffered!;
        Assert.False(offered.General.ShowStartPage);offered.General.ShowStartPage=true;
        changed.Clear();f.SettingsApply!(offered);
        Assert.True(f.Main.ShowStartPage);Assert.Contains(nameof(f.Main.ShowStartPage),changed);

        // The page says how the mouse navigates in the chosen style, by the style's name.
        string middle=Strings.HintMiddleButton,right=Strings.HintRightButton;
        Assert.Equal(Shown([new(middle,Strings.HintPan),new(right,Strings.HintOrbit),new(Strings.HintWheel,Strings.HintZoom)]),Shown(f.Main.StartNavigationHints));
        Assert.Equal(string.Format(Strings.StartPageNavigationFormat,Strings.NavigationStyleCadoryx),f.Main.StartNavigationTitle);
        offered.Interaction.NavigationStyle=CadoryxNavigationStyle.Blender;changed.Clear();f.SettingsApply(offered);
        Assert.Equal(Shown([new(middle,Strings.HintOrbit),new("Shift+"+middle,Strings.HintPan),new("Ctrl+"+middle,Strings.HintZoom),new(Strings.HintWheel,Strings.HintZoom)]),
            Shown(f.Main.StartNavigationHints));
        Assert.Equal(string.Format(Strings.StartPageNavigationFormat,Strings.NavigationStyleBlender),f.Main.StartNavigationTitle);
        Assert.Contains(nameof(f.Main.StartNavigationHints),changed);Assert.Contains(nameof(f.Main.StartNavigationTitle),changed);
        // The status bar's hints of an open view begin with the mode's click and go on with the same navigation.
        await New(f.Main);
        Assert.Equal(Shown(f.Main.StartNavigationHints),Shown(f.Main.InputHints.Skip(1).Take(f.Main.StartNavigationHints.Count)));
        Assert.All(Enum.GetValues<CadoryxNavigationStyle>(),style=>Assert.Equal(new InputHint(Strings.HintWheel,Strings.HintZoom),ViewportInputHints.Navigation(style)[^1]));
    }

    [Fact]
    public void ARecentFileShowsItsNameAndItsFolder()
    {
        var file=new RecentFile(Path.Combine(Path.GetTempPath(),"parts","bracket.cadoryx"));
        Assert.Equal("bracket.cadoryx",file.Name);Assert.Equal(Path.Combine(Path.GetTempPath(),"parts"),file.Folder);
        Assert.Equal("",new RecentFile("bracket.cadoryx").Folder);
        // A new installation opens on the start page; a settings file from before the setting existed reads the same.
        Assert.True(new CadoryxApplicationSettings().General.ShowStartPage);
        var read=System.Text.Json.JsonSerializer.Deserialize<CadoryxApplicationSettings>("""{"General":{"IsDarkTheme":false}}""")!;
        var copy=new CadoryxApplicationSettings();copy.CopyFrom(read);Assert.True(copy.General.ShowStartPage);
        read=System.Text.Json.JsonSerializer.Deserialize<CadoryxApplicationSettings>("""{"General":{"ShowStartPage":false}}""")!;
        copy.CopyFrom(read);Assert.False(copy.General.ShowStartPage);
    }
}
