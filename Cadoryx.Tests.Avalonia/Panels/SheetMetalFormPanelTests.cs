using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; WPF: EditorWindowTests.TheFormToolTakesItsFaceAndPlacesFromTheViewAndEnterKeepsIt):
/// the Form button of the sheet-metal group starts the forming tool, its values are in the Properties panel's tool form (by the tool chosen),
/// the face and the places are picked in the view, Enter in the form keeps the form, the tree opens it again and Esc closes it.
/// </summary>
public sealed class SheetMetalFormPanelTests
{
    /// <summary>A click on the plate's top at (<paramref name="x"/>, <paramref name="y"/>), as the view gives it: on the body the view shows,
    /// which is the preview's formed body once there is a preview.</summary>
    private static ModelPick TopAt(PanelSession session,double x,double y)
    {
        var document=session.Document;var found=session.Body("Plate");double top=found.Geometry.Bounds.Max.Z;int index;string fingerprint;
        var shown=document.PreviewScene?.Items.SingleOrDefault(i=>!document.Session.Snapshot.Bodies.ContainsKey(i.BodyId));
        var geometry=shown?.Geometry??found.Geometry;var body=shown?.BodyId??found.Id;
        using(var shape=OcctGeometryBridge.ReadShape(geometry,document.Session.Assets))
        using(var map=TopologySnapshot.Create(shape))
        {
            index=map.Topology.First(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
                using var face=map.CopySubshape(t.Selection);var box=face.GetBoundingBox();
                return Math.Abs(box.Minimum.Z-top)<1e-6&&Math.Abs(box.Maximum.Z-top)<1e-6&&box.Maximum.X-box.Minimum.X>50;
            }).Selection.Index;
            fingerprint=map.Fingerprint;
        }
        var path=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==found.PartId).Path;
        return new(path,body,index,fingerprint,new(x,y,top),new(x,y,top));
    }

    [AvaloniaFact]
    public async Task TheFormToolTakesItsFaceAndPlacesFromTheViewAndEnterKeepsIt()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;
        await document.Session.ExecuteAsync(new AddBodyCommand(new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,.44,[],RigidTransform3d.Identity),"Plate"));
        await PanelSession.Settle();
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        Control Named(string name)=>PanelSession.Named<Control>(modeling,name);

        // The button of the sheet-metal group starts the tool; the form shows its values in place of a new body's position and target.
        var button=Shell.ShellUi.ById<Button>(session.Window,"SheetMetalForm");
        Assert.Equal(CadDocumentViewModel.SheetMetalFormKind,button.CommandParameter);
        button.Command!.Execute(button.CommandParameter);
        await PanelSession.Until(()=>document.IsSheetMetalFormTool&&document.IsModelPickPending,"the tool to wait for its face");
        await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("SheetMetalFormSection")));
        Assert.False(PanelSession.Shown(Named("ModelingPositionRow")));Assert.False(PanelSession.Shown(Named("CreationTargetExpander")));
        var tool=(ComboBox)Named("SheetMetalFormToolInput");Assert.Equal("Dimple",tool.SelectedValue);Assert.Equal(4,tool.ItemCount);
        Assert.True(PanelSession.Shown(Named("SheetMetalFormDraftInput")));Assert.False(PanelSession.Shown(Named("SheetMetalFormLengthInput")));
        tool.SelectedIndex=document.SheetMetalFormTools.ToList().FindIndex(c=>c.Key=="Louver");await PanelSession.Settle();
        Assert.Equal("Louver",document.SheetMetalFormTool);
        Assert.True(PanelSession.Shown(Named("SheetMetalFormLengthInput")));Assert.False(PanelSession.Shown(Named("SheetMetalFormDiameterInput")));
        tool.SelectedIndex=document.SheetMetalFormTools.ToList().FindIndex(c=>c.Key=="Dimple");await PanelSession.Settle();
        Assert.Equal("Dimple",document.SheetMetalFormTool);

        // The face and two places picked on the plate's top.
        document.ReceiveModelPick(TopAt(session,30,30));
        await PanelSession.Until(()=>document.SheetMetalFormPoints.Count==1&&document.IsModelPickPending&&!document.IsWorking,()=>document.ToolStatus);
        await PanelSession.Settle();
        Assert.True(document.HasSheetMetalFormFace);Assert.Contains("Plate",((TextBlock)Named("SheetMetalFormPlacementText")).Text);
        // The second click lands on the preview's formed body, which the document does not have yet.
        await PanelSession.Until(()=>document.HasPreview,()=>document.ToolStatus);
        var second=TopAt(session,70,30);Assert.False(document.Session.Snapshot.Bodies.ContainsKey(second.Body));
        document.ReceiveModelPick(second);
        await PanelSession.Until(()=>document.SheetMetalFormPoints.Count==2&&document.IsModelPickPending&&!document.IsWorking,()=>document.ToolStatus);
        var height=(NumericUpDown)Named("SheetMetalFormHeightInput");height.Value=5;await PanelSession.Settle();
        Assert.Equal(5,document.SheetMetalFormHeight);

        // Enter in the form keeps it.
        await session.PressAsync(height,Key.Enter);
        await PanelSession.Until(()=>document.Session.Snapshot.Features.Values.Any(f=>f.Recipe is SheetMetalFormRecipe)&&!document.IsWorking,()=>"Enter to keep the form: "+document.ToolStatus);
        await PanelSession.Settle();
        var feature=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalFormRecipe);var recipe=(SheetMetalFormRecipe)feature.Recipe;
        Assert.Equal((SheetMetalFormTool.Dimple,2,5.0),(recipe.Tool,recipe.Points.Length,recipe.Height));
        Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(PanelSession.Shown(Named("SheetMetalFormSection")));

        // Opened from the tree, the form shows its values again; Esc in the form closes it as it was.
        var kept=document.Session.Snapshot;
        document.EditFeature(feature.Id);await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("SheetMetalFormSection")));Assert.Equal(5m,height.Value);Assert.Equal(2,document.SheetMetalFormPoints.Count);
        await session.PressAsync(height,Key.Escape);await PanelSession.Settle();
        Assert.Null(document.EditingFeature);Assert.Same(kept,document.Session.Snapshot);
    }
}
