using System.Windows;
using System.Windows.Controls;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09; Avalonia: EditorsB.PickInsteadOfTypingTests, view models: Editors.MainViewPickTests):
/// the mechanism's joints and loops take their axis from an edge picked in the main view and a cam's lift table is rows, the weldment's
/// path points are picked, and the sheet's outline comes from a sketch.
/// </summary>
public sealed partial class EditorWindowTests
{
    [Fact]
    public Task TheMechanismPicksItsAxesAndShowsACamsLiftsAsRows()=>Show(async ()=>
    {var d=await Document((Block,"Block"),(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));return(new MechanismEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=(MechanismEditorViewModel)window.DataContext;
        await Press(Find<Button>(window,"AddJointButton"));
        var pick=Find<Button>(window,"PickJointAxisButton");
        Assert.Same(editor.PickJointAxisCommand,pick.Command);Assert.True(pick.IsEnabled);
        await Press(pick);
        Assert.True(editor.IsPicking);Assert.True(document.IsModelPickPending);
        document.CancelModelPick();await HiddenDesktop.Settle();Assert.False(editor.IsPicking);
        Assert.Same(editor.PickLoopAxisCommand,Find<Button>(window,"PickLoopAxisButton").Command);
        // A cam's lift table is shown under the relations as rows; a gear has none.
        var cam=new MechanismRelationViewModel{Kind=MechanismRelationKind.Cam};editor.Relations.Add(cam);editor.SelectedRelation=cam;await HiddenDesktop.Settle();
        var panel=Find<StackPanel>(window,"CamTablePanel");
        Assert.Equal(Visibility.Visible,panel.Visibility);Assert.Same(cam.CamPoints,Find<DataGrid>(window,"CamTableGrid").ItemsSource);
        Assert.Same(editor.AddCamPointCommand,Find<Button>(window,"AddCamPointButton").Command);
        cam.Kind=MechanismRelationKind.Gear;await HiddenDesktop.Settle();Assert.Equal(Visibility.Collapsed,panel.Visibility);
        await Press(Find<Button>(window,"CloseButton"));
    });

    [Fact]
    public Task TheWeldmentsPathPointsArePickedInTheMainView()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new WeldmentEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=(WeldmentEditorViewModel)window.DataContext;
        var pick=Find<Button>(window,"PickPathPointsButton");Assert.Same(editor.PickPathPointsCommand,pick.Command);
        await Press(pick);
        Assert.True(editor.IsPickingPoints);Assert.True(document.IsModelPickPending);Assert.False(pick.IsEnabled);
        document.CancelModelPick();await HiddenDesktop.Settle();Assert.False(editor.IsPickingPoints);Assert.True(pick.IsEnabled);
    });

    [Fact]
    public Task TheSheetsOutlineIsTakenFromASketch()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,_)=>
    {
        var editor=(SheetMetalEditorViewModel)window.DataContext;
        Assert.Same(editor.OutlineSketches,Find<ComboBox>(window,"SheetOutlineSketchPicker").ItemsSource);
        var use=Find<Button>(window,"UseSketchOutlineButton");Assert.Same(editor.UseSketchOutlineCommand,use.Command);
        // Without a sketch chosen there is nothing to take.
        Assert.False(use.IsEnabled);
        await Task.CompletedTask;
    });
}
