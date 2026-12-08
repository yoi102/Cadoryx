using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db.Features;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// P11 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): an extrusion or revolution added to or cut from a body is one feature, and in the
/// form an addition being edited can become a cut and back; one that makes a body of its own keeps doing so, and its choice is not offered.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task AnAdditionOrACutBeingEditedCanBecomeTheOtherAndABodyOfItsOwnStaysOne()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        // A 10 x 10 square on the XY plane, extruded 5 each way: half of it is in the block, so it can be cut from it or added to it.
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        document.StartSketchFeature("Extrude");document.SketchFeatureResult="Cut";document.ExtrusionEnd="Symmetric";document.SizeZ=10;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var cut=document.Session.Snapshot.Bodies.Values.Single().Producer!.Value;
        Assert.Equal(ExtrusionOperation.Cut,((ExtrudeRecipe)document.Session.Snapshot.Features[cut].Recipe).Options!.Operation);
        Assert.Equal(40*30*20-10*10*5,document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,3);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var modeling=(ModelingToolboxView)properties.FindName("ModelingParameters");
        var result=(ComboBox)modeling.FindName("SketchFeatureResultInput");

        // Opened for editing, the cut can be made an addition in the form.
        document.EditFeature(cut);await HiddenDesktop.Settle(300);
        Assert.True(result.IsVisible);Assert.True(result.IsEnabled);Assert.Equal("Cut",result.SelectedValue);
        result.SelectedValue="Add";Assert.Equal("Add",document.SketchFeatureResult);
        await document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(ExtrusionOperation.Fuse,((ExtrudeRecipe)document.Session.Snapshot.Features[cut].Recipe).Options!.Operation);
        Assert.Equal(40*30*20+10*10*5,document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,3);

        // An extrusion that made a body of its own: the choice is shown and cannot be changed.
        document.StartSketchFeature("Extrude");document.SketchFeatureResult="NewBody";document.SizeZ=5;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var own=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is ExtrudeRecipe {Options:null or {Operation:ExtrusionOperation.NewBody}}).Id;
        document.EditFeature(own);await HiddenDesktop.Settle(300);
        Assert.True(result.IsVisible);Assert.False(result.IsEnabled);Assert.Equal("NewBody",result.SelectedValue);
        document.CancelModeling();
    });
}
