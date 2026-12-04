using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, second batch (the hand of FreeCAD and Blender): the navigation style is a setting, and the status bar says what the
/// mouse and the keys do in the 3D view now, the current mode's click first and then the style's navigation.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private static string Shown(IEnumerable<InputHint> hints)=>string.Join(" | ",hints.Select(h=>h.Keys+" "+h.Action));

    [Fact]
    public async Task TheStatusBarSaysWhatTheMouseDoesInTheCurrentModeAndNavigationStyle()
    {
        await using var f=new Fixture();
        Assert.Empty(f.Main.InputHints);
        int changes=0;f.Main.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(f.Main.InputHints))changes++;};
        await New(f.Main);var doc=f.Main.ActiveDocument!;
        string left=Strings.HintLeftButton,middle=Strings.HintMiddleButton,right=Strings.HintRightButton;
        // The plain view, in the program's own style: select, pan, orbit, the wheel, the menu.
        Assert.Equal(Shown([new(left,Strings.HintSelect),new(middle,Strings.HintPan),new(right,Strings.HintOrbit),new(Strings.HintWheel,Strings.HintZoom),
            new(Strings.HintRightClick,Strings.HintMenu)]),Shown(f.Main.InputHints));
        Assert.Equal(1,changes);

        // An armed zoom window says what the left drag does and how to leave; the navigation stays, the menu and H go.
        f.Main.ZoomWindowCommand.Execute(null);
        Assert.Equal(Shown([new(Strings.HintLeftDrag,Strings.HintZoomWindow),new("Esc",Strings.HintCancel),new(middle,Strings.HintPan),new(right,Strings.HintOrbit),
            new(Strings.HintWheel,Strings.HintZoom)]),Shown(f.Main.InputHints));
        Assert.Equal(2,changes);
        f.Main.ZoomWindowCommand.Execute(null);Assert.Equal(left,f.Main.InputHints[0].Keys);Assert.Equal(3,changes);

        // Drawing a box places points; measuring picks; the section planes are moved.
        await f.Main.StartToolCommand.ExecuteAsync("Box");Assert.True(doc.IsViewportConstructing);
        Assert.Equal(new InputHint(left,Strings.HintPlacePoint),f.Main.InputHints[0]);Assert.Equal(new InputHint("Esc",Strings.HintCancel),f.Main.InputHints[1]);
        doc.CancelViewportConstruction();Assert.Equal(new InputHint(left,Strings.HintSelect),f.Main.InputHints[0]);

        // A move or a turn steered from the keyboard has the keys and the buttons to itself: its own keys, and the wheel.
        int before=changes;doc.ReportKeyedTransform(true);Assert.True(doc.IsKeyedTransform);Assert.Equal(before+1,changes);
        Assert.Equal(Shown([new("X Y Z",Strings.HintChooseAxis),new("0–9",Strings.HintTypeAmount),new("Ctrl",Strings.HintSteps),new("Enter",Strings.HintConfirm),new("Esc",Strings.HintCancel),
            new(Strings.HintWheel,Strings.HintZoom)]),Shown(f.Main.InputHints));
        doc.ReportKeyedTransform(true);Assert.Equal(before+1,changes);
        doc.ReportKeyedTransform(false);Assert.Equal(before+2,changes);Assert.Equal(new InputHint(left,Strings.HintSelect),f.Main.InputHints[0]);

        // The navigation style: Blender orbits with the middle button, pans with Shift and zooms with Ctrl.
        f.Main.OpenApplicationSettingsCommand.Execute(null);var settings=f.SettingsOffered!;
        settings.Interaction.NavigationStyle=CadoryxNavigationStyle.Blender;f.SettingsApply!(settings);
        Assert.Equal(Shown([new(left,Strings.HintSelect),new(middle,Strings.HintOrbit),new("Shift+"+middle,Strings.HintPan),new("Ctrl+"+middle,Strings.HintZoom),
            new(Strings.HintWheel,Strings.HintZoom),new(Strings.HintRightClick,Strings.HintMenu)]),Shown(f.Main.InputHints));
        settings.Interaction.NavigationStyle=CadoryxNavigationStyle.SolidWorks;f.SettingsApply(settings);
        Assert.Contains(new InputHint("Ctrl+"+middle,Strings.HintPan),f.Main.InputHints);Assert.Contains(new InputHint("Shift+"+middle,Strings.HintZoom),f.Main.InputHints);
        settings.Interaction.NavigationStyle=CadoryxNavigationStyle.FreeCad;f.SettingsApply(settings);
        Assert.Contains(new InputHint(middle,Strings.HintPan),f.Main.InputHints);Assert.Contains(new InputHint("Shift+"+right,Strings.HintOrbit),f.Main.InputHints);
        Assert.Contains(new InputHint("Ctrl+"+right,Strings.HintZoom),f.Main.InputHints);

        // Another document has its own mode; no document, no hints.
        doc.BeginZoomWindow();Assert.Equal(Strings.HintZoomWindow,f.Main.InputHints[0].Action);
        await New(f.Main);Assert.Equal(new InputHint(left,Strings.HintSelect),f.Main.InputHints[0]);
        f.Main.ActiveDocument=doc;Assert.Equal(Strings.HintZoomWindow,f.Main.InputHints[0].Action);
    }

    [Fact]
    public void TheNavigationStyleIsASettingWithItsButtonsSpelledOut()
    {
        var settings=new CadoryxApplicationSettings();
        Assert.Equal(CadoryxNavigationStyle.Cadoryx,settings.Interaction.NavigationStyle);
        // A value another version wrote and this one does not know reads as the program's own style.
        settings.Interaction.NavigationStyle=(CadoryxNavigationStyle)99;settings.Normalize();
        Assert.Equal(CadoryxNavigationStyle.Cadoryx,settings.Interaction.NavigationStyle);

        settings.Interaction.NavigationStyle=CadoryxNavigationStyle.SolidWorks;
        var page=new InteractionApplicationSettingsViewModel(settings.Interaction);
        Assert.Equal(Enum.GetValues<CadoryxNavigationStyle>(),page.NavigationStyleOptions.Select(o=>o.Style));
        Assert.All(page.NavigationStyleOptions,o=>{Assert.NotEmpty(o.DisplayName);Assert.NotEmpty(o.Hint);});
        Assert.Equal(page.NavigationStyleOptions.Count,page.NavigationStyleOptions.Select(o=>o.Hint).Distinct().Count());
        Assert.Equal(CadoryxNavigationStyle.SolidWorks,page.SelectedNavigationStyle!.Style);
        Assert.Equal(Strings.NavigationStyleSolidWorksHint,page.SelectedNavigationStyle.Hint);

        page.SelectedNavigationStyle=page.NavigationStyleOptions.Single(o=>o.Style==CadoryxNavigationStyle.Blender);
        var saved=new CadoryxApplicationSettings();Assert.True(page.TryApplyTo(saved));
        Assert.Equal(CadoryxNavigationStyle.Blender,saved.Interaction.NavigationStyle);
        // A copy keeps it (the settings dialog works on a copy).
        Assert.Equal(CadoryxNavigationStyle.Blender,saved.Clone().Interaction.NavigationStyle);
        // Nothing chosen is not saved; the defaults are the program's own style.
        page.SelectedNavigationStyle=null;Assert.False(page.TryApplyTo(new CadoryxApplicationSettings()));
        page.ResetToDefaults();Assert.Equal(CadoryxNavigationStyle.Cadoryx,page.SelectedNavigationStyle!.Style);
    }
}
