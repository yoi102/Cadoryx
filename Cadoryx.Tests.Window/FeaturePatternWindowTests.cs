using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// "Repeat features" in the pattern editor window (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): the check box shows the
/// features to tick, the layout picker shows the fields of the chosen layout only, a table takes rows, and after a preview the copies are
/// listed to be ticked out.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static readonly BoxRecipe Plate=new(60,60,5,RigidTransform3d.Identity);

    [Fact]
    public Task RepeatedFeaturesShowTheFieldsOfTheirLayoutAndListTheirCopies()=>Show(async ()=>
    {
        var d=await Document((Plate,"Plate"));var body=d.Session.Snapshot.Bodies.Values.Single();
        await d.Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,5),new(20,20),2,true,0),"Hole"));
        return(new RepetitionEditorWindow(new(d,Kernel)),d);
    },async (window,document)=>
    {
        var editor=((RepetitionEditorWindow)window).Editor;
        bool Shown(string name)=>Find<FrameworkElement>(window,name).IsVisible;
        Assert.False(Shown("SeedList"));Assert.True(Shown("KindPicker"));Assert.False(Shown("PatternKindPicker"));Assert.False(Shown("CopyList"));
        Find<CheckBox>(window,"RepeatFeaturesInput").IsChecked=true;await HiddenDesktop.Settle();
        Assert.True(editor.RepeatFeatures);Assert.True(Shown("SeedList"));Assert.False(Shown("KindPicker"));Assert.True(Shown("PatternKindPicker"));
        Assert.Equal(1,Find<ListBox>(window,"SeedList").Items.Count);Assert.True(Shown("SecondSymmetricInput"));Assert.True(Shown("CountInput"));
        // A table: no count, spacing or layout frame; its rows, and the origin and rotation its X and Y are measured from.
        Find<ComboBox>(window,"PatternKindPicker").SelectedValue=FeaturePatternKind.Table;await HiddenDesktop.Settle();
        Assert.Equal(FeaturePatternKind.Table,editor.PatternKind);
        Assert.True(Shown("TableRowList"));Assert.False(Shown("CountInput"));Assert.False(Shown("PickEdgeButton"));Assert.True(Shown("OriginXInput"));Assert.True(Shown("ReferencePicker"));
        await Press(Find<Button>(window,"AddRowButton"));
        Assert.Equal(2,editor.TableRows.Count);Assert.Equal(2,Find<ItemsControl>(window,"TableRowList").Items.Count);
        // A fill of polygons: their size and sides, no seeds and no reference point.
        Find<ComboBox>(window,"PatternKindPicker").SelectedValue=FeaturePatternKind.Fill;await HiddenDesktop.Settle();
        Find<ComboBox>(window,"FillShapePicker").SelectedValue=PatternFillShape.Polygon;await HiddenDesktop.Settle();
        Assert.True(Shown("FillSpacingInput"));Assert.True(Shown("FillSidesInput"));Assert.True(Shown("FillSizeInput"));Assert.False(Shown("SeedList"));Assert.False(Shown("ReferencePicker"));
        Assert.False(Shown("TableRowList"));
        // Back to a row of three: the preview lists two copies, and one ticked in the list is left out.
        Find<ComboBox>(window,"FillShapePicker").SelectedValue=PatternFillShape.Seeds;
        Find<ComboBox>(window,"PatternKindPicker").SelectedValue=FeaturePatternKind.Linear;await HiddenDesktop.Settle();
        editor.Count=3;editor.Step=10;await editor.PreviewCommand.ExecuteAsync(null);await HiddenDesktop.Settle();
        Assert.True(editor.CanConfirm,editor.Status);Assert.True(Shown("CopyList"));
        var copies=Find<ListBox>(window,"CopyList");Assert.Equal(2,copies.Items.Count);
        var tick=Tree(copies).OfType<CheckBox>().First();tick.IsChecked=true;await HiddenDesktop.Settle();
        Assert.Equal(1,editor.SkippedCount);Assert.False(editor.CanConfirm);
        await Press(Find<Button>(window,"CancelButton"));
    });
}
