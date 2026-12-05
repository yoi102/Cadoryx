using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, from the user's look at the panels: the modeling values belong to the Properties panel while a tool is at work
/// and to nothing otherwise, and the status bar switches the hover highlight and the move gizmo, both settings of the
/// application that are saved at once.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task TheModelingValuesBelongToThePropertiesPanelWhileAToolIsAtWork()
    {
        await using var f=new Fixture();await New(f.Main);
        var document=f.Main.ActiveDocument!;var properties=f.Main.Properties;
        // The panel knows the document, and with nothing selected and no tool it shows nothing.
        Assert.Same(document,properties.Document);
        Assert.Equal(CadModelingMode.None,document.ModelingMode);
        Assert.False(properties.IsModeling);Assert.False(properties.ShowsSelection);
        var changed=new List<string>();properties.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);

        // A tool from the ribbon: the panel is told, and names the tool.
        await f.Main.StartToolCommand.ExecuteAsync("Cylinder");
        Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.True(document.IsViewportConstructing);
        Assert.True(properties.IsModeling);Assert.False(properties.ShowsSelection);Assert.Contains(nameof(properties.IsModeling),changed);
        Assert.Equal(Strings.Cylinder,document.ModelingTitle);
        // Drawing given up for typed values: the tool is still at work.
        document.CancelViewportConstruction();
        Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.True(properties.IsModeling);
        // Another tool takes its place, under its own name.
        var titles=new List<string>();document.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(document.ModelingTitle))titles.Add(document.ModelingTitle);};
        await f.Main.StartToolCommand.ExecuteAsync("Sphere");
        Assert.Equal(Strings.Sphere,document.ModelingTitle);Assert.Contains(Strings.Sphere,titles);

        // Cancel ends the tool: nothing is being drawn, no feature is open, and the panel is told.
        changed.Clear();document.CancelCommand.Execute(null);
        Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(document.IsViewportConstructing);Assert.Null(document.EditingFeature);
        Assert.False(properties.IsModeling);Assert.Contains(nameof(properties.IsModeling),changed);Assert.Contains(nameof(properties.ShowsSelection),changed);

        // The panel follows the document that is active: a tool at work in one is not at work in the other.
        await f.Main.StartToolCommand.ExecuteAsync("Box");Assert.True(properties.IsModeling);
        await New(f.Main);var second=f.Main.ActiveDocument!;
        Assert.Same(second,properties.Document);Assert.False(properties.IsModeling);Assert.Equal(CadModelingMode.Tool,document.ModelingMode);
    }

    [Fact]
    public async Task TheStatusBarSwitchesTheHoverHighlightAndTheMoveGizmoForEveryDocumentAndSavesThem()
    {
        await using var f=new Fixture();await New(f.Main);await New(f.Main);
        var interaction=f.Main.ApplicationSettings.Interaction;
        Assert.True(f.Main.HoverHighlight);Assert.True(f.Main.ShowMoveGizmo);Assert.True(interaction.EnablePreselection);Assert.True(interaction.ShowMoveGizmo);
        Assert.All(f.Main.Documents,d=>Assert.True(d.Review.HighlightWhileHover));
        var changed=new List<string>();f.Main.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);

        // The hover highlight: every open document follows, the setting is saved, and the status bar says so.
        f.Main.ToggleHoverHighlightCommand.Execute(null);
        Assert.False(f.Main.HoverHighlight);Assert.False(interaction.EnablePreselection);Assert.Equal(1,f.SettingsSaves);
        Assert.All(f.Main.Documents,d=>Assert.False(d.Review.HighlightWhileHover));
        Assert.Contains(nameof(f.Main.HoverHighlight),changed);Assert.Contains(nameof(f.Main.ApplicationSettings),changed);
        Assert.Equal(Strings.HoverHighlightOffStatus,f.Main.StatusText);
        // A document opened afterwards starts with it off.
        await New(f.Main);Assert.False(f.Main.ActiveDocument!.Review.HighlightWhileHover);
        f.Main.ToggleHoverHighlightCommand.Execute(null);
        Assert.True(f.Main.HoverHighlight);Assert.All(f.Main.Documents,d=>Assert.True(d.Review.HighlightWhileHover));
        Assert.Equal(Strings.HoverHighlightOnStatus,f.Main.StatusText);Assert.Equal(2,f.SettingsSaves);

        // The move gizmo: saved, and the views are told to read the settings anew.
        changed.Clear();f.Main.ToggleMoveGizmoCommand.Execute(null);
        Assert.False(f.Main.ShowMoveGizmo);Assert.False(interaction.ShowMoveGizmo);Assert.Equal(3,f.SettingsSaves);
        Assert.Contains(nameof(f.Main.ShowMoveGizmo),changed);Assert.Contains(nameof(f.Main.ApplicationSettings),changed);
        Assert.Equal(Strings.MoveGizmoOffStatus,f.Main.StatusText);

        // The settings window is given both and gives them back unchanged; the hover highlight is one of its own switches.
        f.Main.OpenApplicationSettingsCommand.Execute(null);var offered=f.SettingsOffered!;
        Assert.False(offered.Interaction.ShowMoveGizmo);Assert.True(offered.Interaction.EnablePreselection);
        offered.Interaction.EnablePreselection=false;f.SettingsApply!(offered);
        Assert.False(f.Main.ShowMoveGizmo);Assert.False(f.Main.HoverHighlight);Assert.All(f.Main.Documents,d=>Assert.False(d.Review.HighlightWhileHover));
        f.Main.ToggleMoveGizmoCommand.Execute(null);
        Assert.True(f.Main.ShowMoveGizmo);Assert.Equal(Strings.MoveGizmoOnStatus,f.Main.StatusText);
    }

    /// <summary>
    /// 2026-12-05 (user: "不要这些吧、都没用的"): the tool's values have no status line of their own; what the tool at work says is
    /// told in the status bar, for the document that is active.
    /// </summary>
    [Fact]
    public async Task WhatTheToolAtWorkSaysIsToldInTheStatusBar()
    {
        await using var f=new Fixture();await New(f.Main);
        var first=f.Main.ActiveDocument!;
        first.ToolStatus="Preview ready";Assert.Equal("Preview ready",f.Main.StatusText);
        // A status taken away leaves the status bar as it is.
        first.ToolStatus="";Assert.Equal("Preview ready",f.Main.StatusText);
        // Only the active document speaks.
        await New(f.Main);var second=f.Main.ActiveDocument!;Assert.NotSame(first,second);
        f.Main.StatusText="kept";first.ToolStatus="from the document behind";Assert.Equal("kept",f.Main.StatusText);
        second.ToolStatus="from the active one";Assert.Equal("from the active one",f.Main.StatusText);
        // Back on the first document, it speaks again.
        f.Main.ActiveDocument=first;first.ToolStatus="again";Assert.Equal("again",f.Main.StatusText);
        second.ToolStatus="silent now";Assert.Equal("again",f.Main.StatusText);
    }
}
