using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// P12 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): a parameter's name typed in a value box of the tool form or as the value of a sketch
/// dimension, alone or in a formula, keeps the value linked to it when the feature or the sketch is confirmed, in the same step of the
/// history; a number typed takes the link away. Here what the number boxes tell the slots (the boxes themselves are in the window tests).
/// </summary>
public sealed class ParameterLinkTests
{
    private static CadParameter Parameter(string name,ParameterDimension dimension,string expression)=>new(Guid.NewGuid(),name,dimension,expression);
    private static CadParameter? BoundTo(DocumentSnapshot snapshot,ParameterTarget target)=>
        snapshot.Parameters.Bindings.SingleOrDefault(b=>b.Target==target) is {} binding?snapshot.Parameters.Parameters.Single(p=>p.Id==binding.Parameter):null;
    private static async Task SetAsync(CadDocumentSession session,params (string Name,string Expression)[] values)
    {
        var book=session.Snapshot.Parameters;
        await session.ExecuteAsync(new SetParametersCommand(book with{Parameters=[..book.Parameters.Select(p=>
            values.FirstOrDefault(v=>v.Name==p.Name) is {Name:not null} v?p with{Expression=v.Expression}:p)]}));
    }

    [Fact]
    public async Task FormulasTypedInTheToolFormStayLinkedToTheirParameters()
    {
        var(initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new SetParametersCommand(new([Parameter("W",ParameterDimension.Length,"40mm"),Parameter("N",ParameterDimension.Scalar,"3")],[])));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartTool("Box");vm.UseTypedValues();
            // What a number box does with a formula: its value first, then the formula to the box's slot.
            vm.SizeX=40;vm.SizeXLink.Typed("W");
            vm.SizeY=3;vm.SizeYLink.Typed("N");
            vm.SizeZ=15;vm.SizeZLink.Typed("N*5");
            Assert.Equal("= W",vm.SizeXLink.Tip);Assert.Equal("= N*5",vm.SizeZLink.Tip);
            await vm.ApplyToolCommand.ExecuteAsync(null);
            var feature=Assert.Single(session.Snapshot.Features.Values).Id;
            DocumentSnapshot Linked()=>session.Snapshot;
            ParameterTarget Field(string property)=>ParameterTarget.Feature(feature,property);
            // A parameter's name binds it; a scalar for a length, or a formula, is a parameter of the field's own, in millimetres.
            Assert.Equal("W",BoundTo(Linked(),Field("X"))?.Name);
            var y=Assert.IsType<CadParameter>(BoundTo(Linked(),Field("Y")));Assert.Equal(("(N)*mm",ParameterDimension.Length),(y.Expression,y.Dimension));
            var z=Assert.IsType<CadParameter>(BoundTo(Linked(),Field("Z")));Assert.Equal(("(N*5)*mm",ParameterDimension.Length),(z.Expression,z.Dimension));
            Assert.StartsWith(session.Snapshot.Features[feature].Name,z.Name,StringComparison.Ordinal);
            Assert.Equal(4,session.Snapshot.Parameters.Parameters.Length);
            // The body and its links are one step of the history.
            await session.UndoAsync();
            Assert.Empty(session.Snapshot.Features);Assert.Empty(session.Snapshot.Parameters.Bindings);Assert.Equal(2,session.Snapshot.Parameters.Parameters.Length);
            await session.RedoAsync();
            Assert.Equal(3,session.Snapshot.Parameters.Bindings.Length);

            // The parameters drive the box.
            await SetAsync(session,("W","70mm"),("N","4"));
            var box=(BoxRecipe)session.Snapshot.Features[feature].Recipe;Assert.Equal((70d,4d,20d),(box.X,box.Y,box.Z));

            // Opened again, the boxes say what drives them; a number typed takes the link away, and the field's own parameter goes with it.
            vm.EditFeature(feature);
            Assert.Equal("= W",vm.SizeXLink.Tip);Assert.Equal("= N",vm.SizeYLink.Tip);Assert.Null(vm.SizeWLink.Tip);
            vm.SizeX=50;vm.SizeY=6;
            Assert.Null(vm.SizeXLink.Tip);Assert.Null(vm.SizeYLink.Tip);
            await vm.ApplyToolCommand.ExecuteAsync(null);
            Assert.Null(BoundTo(session.Snapshot,Field("X")));Assert.Null(BoundTo(session.Snapshot,Field("Y")));
            Assert.Contains(session.Snapshot.Parameters.Parameters,p=>p.Name=="W");Assert.DoesNotContain(session.Snapshot.Parameters.Parameters,p=>p.Id==y.Id);
            box=(BoxRecipe)session.Snapshot.Features[feature].Recipe;Assert.Equal((50d,6d,20d),(box.X,box.Y,box.Z));

            // A new formula for a field with a parameter of its own is that parameter's new formula, whose value goes in at once.
            vm.EditFeature(feature);
            vm.SizeZ=35;vm.SizeZLink.Typed("W/2");
            await vm.ApplyToolCommand.ExecuteAsync(null);
            var again=Assert.IsType<CadParameter>(BoundTo(session.Snapshot,Field("Z")));
            Assert.Equal((z.Id,z.Name,"W/2"),(again.Id,again.Name,again.Expression));
            Assert.Equal(35,((BoxRecipe)session.Snapshot.Features[feature].Recipe).Z,9);
            await SetAsync(session,("W","90mm"));
            Assert.Equal(45,((BoxRecipe)session.Snapshot.Features[feature].Recipe).Z,9);

            // A formula whose value is the one the field has already is still a change: it is previewed and its link confirmed.
            await SetAsync(session,("W","50mm"));
            vm.EditFeature(feature);Assert.False(vm.IsPreviewWanted);
            vm.SizeXLink.Typed("W");
            Assert.True(vm.IsPreviewWanted);
            await vm.ApplyToolCommand.ExecuteAsync(null);
            Assert.Equal("W",BoundTo(session.Snapshot,Field("X"))?.Name);Assert.Equal(50,((BoxRecipe)session.Snapshot.Features[feature].Recipe).X,9);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task AFormulaOfAnotherQuantityIsRefusedAndNothingIsChanged()
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(10,20,RigidTransform3d.Identity),"Pin",part));
        await session.ExecuteAsync(new SetParametersCommand(new([Parameter("A",ParameterDimension.Angle,"30deg"),Parameter("W",ParameterDimension.Length,"40mm")],[])));
        var feature=session.Snapshot.Features.Values.Single().Id;
        // Through the command: a length formula for a radius, and an angle where a length is wanted.
        var radius=ParameterTarget.Feature(feature,"Radius");
        var book=ParameterLinks.Apply(session.Snapshot,[new(radius,"W/4")]);
        Assert.Equal("W/4",book.Parameters.Single(p=>p.Id==book.Bindings.Single().Parameter).Expression);
        var error=Assert.Throws<CadValidationException>(()=>ParameterLinks.Apply(session.Snapshot,[new(radius,"A*2")]));
        Assert.Equal("Commands.ParameterLinkDimension",Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key);
        // A link taken away from a field that has none changes nothing.
        var unchanged=ParameterLinks.Apply(session.Snapshot,[new(radius,null)]);
        Assert.Equal(session.Snapshot.Parameters.Parameters.AsEnumerable(),unchanged.Parameters);Assert.Empty(unchanged.Bindings);
        var before=session.Snapshot;
        await Assert.ThrowsAnyAsync<CadValidationException>(()=>session.ExecuteAsync(new LinkParametersCommand(
            new RecomputeCommand(feature,new CylinderRecipe(10,20,RigidTransform3d.Identity),null),(_,_)=>[new(radius,"A")])));
        Assert.Same(before,session.Snapshot);
    }

    [Fact]
    public async Task ADimensionTypedAsAParameterInTheSketchStaysLinked()
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();var solver=new ManagedSketchConstraintSolver();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new SetParametersCommand(new([Parameter("Width",ParameterDimension.Length,"60mm")],[])));
        var draft=new SketchDraft(CadSketch.Create(part,"Input",RigidTransform3d.Identity));draft.AddRectangle(new(0,0),new(50,40));
        await session.ExecuteAsync(new UpsertSketchCommand(draft.Value,solver));
        var sketchId=draft.Value.Id;
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            // The rectangle's width is its X offset dimension.
            var length=session.Snapshot.Sketches[sketchId].Constraints.OfType<OffsetXConstraint>().Single().Id;string status="";
            await using(var editor=new SketchEditorViewModel(document,kernel,solver,session.Snapshot.Sketches[sketchId],false))
            {
                await Idle(editor);
                editor.SelectDimension(length);Assert.Equal(length,editor.SelectedConstraint?.Id);Assert.Equal(50,editor.DimensionValue,9);
                Assert.Null(editor.DimensionLink.Tip);
                // What the box beside the dimension does with a formula: its value, the formula to the slot, then Enter applies it.
                editor.DimensionValue=60;editor.DimensionLink.Typed("Width");editor.ApplyDimensionCommand.Execute(null);
                Assert.Equal("= Width",editor.DimensionLink.Tip);
                await editor.PreviewCommand.ExecuteAsync(null);status=editor.Status;await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var target=ParameterTarget.Sketch(sketchId,length);
            Assert.True(BoundTo(session.Snapshot,target)?.Name=="Width",status);
            double Length()=>session.Snapshot.Sketches[sketchId].Constraints.OfType<OffsetXConstraint>().Single(c=>c.Id==length).Offset;
            Assert.Equal(60,Length(),9);
            await SetAsync(session,("Width","80mm"));
            Assert.Equal(80,Length(),9);

            // Opened again, the dimension says what drives it; a number typed takes the link away.
            await using(var editor=new SketchEditorViewModel(document,kernel,solver,session.Snapshot.Sketches[sketchId],false))
            {
                await Idle(editor);
                editor.SelectDimension(length);Assert.Equal("= Width",editor.DimensionLink.Tip);
                editor.DimensionValue=70;Assert.Null(editor.DimensionLink.Tip);editor.ApplyDimensionCommand.Execute(null);
                await editor.PreviewCommand.ExecuteAsync(null);await editor.ConfirmCommand.ExecuteAsync(null);
            }
            Assert.Null(BoundTo(session.Snapshot,target));Assert.Equal(70,Length(),9);
            Assert.Contains(session.Snapshot.Parameters.Parameters,p=>p.Name=="Width");
        }
        finally{document.Detach();}
    }
    private static async Task Idle(SketchEditorViewModel editor)
    {
        for(int i=0;i<200&&editor.IsWorking;i++)await Task.Delay(20);
        Assert.False(editor.IsWorking,editor.Status);
    }
}
