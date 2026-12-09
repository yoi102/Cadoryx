using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Sketches;

/// <summary>
/// Reference (driven) dimensions, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): a dimension that shows what the
/// geometry measures without driving it, as SOLIDWORKS' driven dimensions and FreeCAD's reference constraints.
/// </summary>
public sealed class SketchReferenceDimensionTests
{
    private static async Task WithEditor(Func<SketchEditorViewModel,CadDocumentSession,MemoryAssetStore,Task> body)
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using var editor=new SketchEditorViewModel(document,kernel,new ManagedSketchConstraintSolver(),CadSketch.Create(part,"Reference",RigidTransform3d.Identity),true);
            await body(editor,session,assets);
        }
        finally{document.Detach();}
    }
    private static async Task Until(Func<bool> condition)
    {
        for(int i=0;i<200&&!condition();i++)await Task.Delay(20);
        Assert.True(condition());
    }
    /// <summary>An L of a 10 mm horizontal and a 6 mm vertical line from a fixed corner at the origin: fully constrained.</summary>
    private static async Task<(SketchEntityId Start,SketchEntityId End)> FixedL(SketchEditorViewModel editor)
    {
        var corner=editor.DrawLine(new(0,0),new(10,0),null,null);Assert.NotNull(corner);
        var end=editor.DrawLine(new(10,0),new(10,6),corner,null);Assert.NotNull(end);
        Assert.True(editor.AddDimension([editor.Sketch.Lines[0].Id]));await editor.ReferenceCheck;
        Assert.True(editor.AddDimension([editor.Sketch.Lines[1].Id]));await editor.ReferenceCheck;
        // Neither length was fixed by anything else: both drive.
        Assert.All(editor.Sketch.Constraints.OfType<LengthConstraint>(),c=>{Assert.True(c.IsEnabled);Assert.False(c.IsReference);});
        var start=editor.Sketch.Lines[0].Start;
        editor.Select(start);editor.ConstraintKind="FixPoint";editor.AddConstraintCommand.Execute(null);
        await Until(()=>editor.ConstraintState==SketchConstraintState.FullyConstrained);
        return(start,end!.Value);
    }

    [Fact]
    public Task ADimensionTheSketchAlreadyFixesIsAddedAsAReferenceThatCanBeMadeDrivingInstead()=>WithEditor(async (editor,session,assets)=>
    {
        var (start,end)=await FixedL(editor);
        var made=new List<SketchConstraintId>();editor.DimensionMadeReference+=(_,id)=>made.Add(id);

        // The distance between the ends is fixed by the two lengths: it comes in as a reference, with the value the geometry has.
        Assert.True(editor.AddDimension([start,end]));await editor.ReferenceCheck;
        var distance=Assert.Single(editor.Sketch.Constraints.OfType<DistanceConstraint>());
        Assert.True(distance.IsReference);Assert.False(distance.IsEnabled);Assert.Equal(Math.Sqrt(136),distance.Distance,9);
        Assert.Equal(new[]{distance.Id},made);Assert.Equal(Strings.SketchDimensionMadeReference,editor.Status);
        var label=editor.Constraints.Single(c=>c.Id==distance.Id).Label;
        Assert.Contains($"({Math.Sqrt(136):G6})",label);Assert.Contains(Strings.SketchReferenceDimension,label);
        await Until(()=>editor.ConstraintState==SketchConstraintState.FullyConstrained);

        // A reference dimension is not typed: its value box does not take a value, and a double click says why.
        editor.SelectDimension(distance.Id);
        Assert.False(editor.ApplyDimensionCommand.CanExecute(null));Assert.True(editor.ToggleReferenceCommand.CanExecute(null));
        Assert.Equal(Math.Sqrt(136),editor.DimensionValue,9);
        editor.EditDimension(distance.Id);Assert.Equal(Strings.SketchReferenceNotEditable,editor.Status);

        // The vertical length becomes the reference and the distance drives in its place; nothing moves either way.
        var vertical=editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Line==editor.Sketch.Lines[1].Id);
        var before=editor.Sketch.Points;
        editor.SelectedConstraint=editor.Constraints.Single(c=>c.Id==vertical.Id);editor.ToggleReferenceCommand.Execute(null);
        Assert.Equal(Strings.SketchMadeReference,editor.Status);
        editor.SelectedConstraint=editor.Constraints.Single(c=>c.Id==distance.Id);editor.ToggleReferenceCommand.Execute(null);
        Assert.Equal(Strings.SketchMadeDriving,editor.Status);
        Assert.True(before.SequenceEqual(editor.Sketch.Points));
        var driving=editor.Sketch.Constraints.OfType<DistanceConstraint>().Single();
        Assert.True(driving.IsEnabled);Assert.False(driving.IsReference);Assert.Equal(Math.Sqrt(136),driving.Distance,9);
        Assert.True(editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==vertical.Id).IsReference);
        await Until(()=>editor.ConstraintState==SketchConstraintState.FullyConstrained);

        // The distance typed as 12: the confirmed sketch keeps the vertical length as a reference measuring √(12² − 10²).
        Assert.True(editor.ApplyDimensionCommand.CanExecute(null));
        editor.DimensionValue=12;editor.ApplyDimensionCommand.Execute(null);
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
        await editor.ConfirmCommand.ExecuteAsync(null);
        var sketch=session.Snapshot.Sketches.Values.Single();
        var reference=sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==vertical.Id);
        Assert.True(reference.IsReference);Assert.False(reference.IsEnabled);Assert.Equal(Math.Sqrt(44),reference.Length,7);
        Assert.Equal(12,sketch.Constraints.OfType<DistanceConstraint>().Single().Distance,9);

        // The file declares the capability, is written as 0.7.26 and reads the reference back; without the declaration it is refused.
        using var files=new TestFiles();var storage=new CadDocumentStorage();var path=files.PathFor("reference.cadoryx");
        await session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(ExtendedModelingCapability.SketchReferenceDimensions,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.PartBasicsVersion,manifest.ApplicationVersion);Assert.Equal("0.7.26",manifest.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(path,assets))
        {
            var read=loaded.Snapshot.Sketches[sketch.Id].Constraints.OfType<LengthConstraint>().Single(c=>c.Id==vertical.Id);
            Assert.Equal(reference,read);
        }
        var undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.SketchReferenceDimensions)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(undeclared,assets));
    });

    [Fact]
    public Task ADimensionDrivenByAFormulaIsNotMadeAReference()=>WithEditor(async (editor,_,_)=>
    {
        editor.DrawLine(new(0,0),new(10,0),null,null);
        Assert.True(editor.AddDimension([editor.Sketch.Lines[0].Id]));await editor.ReferenceCheck;
        var length=Assert.Single(editor.Sketch.Constraints.OfType<LengthConstraint>());
        editor.SelectedConstraint=editor.Constraints.Single(c=>c.Id==length.Id);
        editor.DimensionValue=20;editor.DimensionLink.Typed("width*2");editor.ApplyDimensionCommand.Execute(null);
        editor.ToggleReferenceCommand.Execute(null);
        Assert.Equal(Strings.SketchReferenceLinked,editor.Status);
        Assert.False(editor.Sketch.Constraints.OfType<LengthConstraint>().Single().IsReference);
    });

    [Fact]
    public void AReferenceDimensionMeasuresWhatTheSolverWouldAndNeverDrives()
    {
        var (_,part)=TestDocuments.SinglePart();
        var a=new SketchPoint(SketchEntityId.New(),new(0,0));var b=new SketchPoint(SketchEntityId.New(),new(3,4));
        var c=new SketchPoint(SketchEntityId.New(),new(0,5));var d=new SketchPoint(SketchEntityId.New(),new(8,5));
        var p=new SketchPoint(SketchEntityId.New(),new(2,9));
        var first=new SketchLine(SketchEntityId.New(),a.Id,b.Id);var second=new SketchLine(SketchEntityId.New(),c.Id,d.Id);
        var circle=new SketchCircle(SketchEntityId.New(),a.Id,2.5);
        var s0=new SketchPoint(SketchEntityId.New(),new(20,0));var s1=new SketchPoint(SketchEntityId.New(),new(25,5));var s2=new SketchPoint(SketchEntityId.New(),new(30,0));
        var arc=new SketchArc(SketchEntityId.New(),s0.Id,s1.Id,s2.Id);
        SketchConstraint Reference(SketchConstraint constraint)=>constraint with{IsEnabled=false,IsReference=true};
        var constraints=ImmutableArray.Create(
            Reference(new DistanceConstraint(SketchConstraintId.New(),a.Id,b.Id,1)),
            Reference(new OffsetXConstraint(SketchConstraintId.New(),d.Id,c.Id,1)),
            Reference(new OffsetYConstraint(SketchConstraintId.New(),a.Id,c.Id,1)),
            Reference(new LengthConstraint(SketchConstraintId.New(),second.Id,1)),
            Reference(new RadiusConstraint(SketchConstraintId.New(),circle.Id,1)),
            Reference(new RadiusConstraint(SketchConstraintId.New(),arc.Id,1)),
            Reference(new AngleConstraint(SketchConstraintId.New(),first.Id,second.Id,1)),
            Reference(new PointLineDistanceConstraint(SketchConstraintId.New(),p.Id,second.Id,1)));
        var sketch=CadSketch.Create(part,"Measured",RigidTransform3d.Identity) with
            {Points=[a,b,c,d,p,s0,s1,s2],Lines=[first,second],Circles=[circle],Arcs=[arc],Constraints=constraints};
        sketch.Validate();
        var measured=SketchReferenceDimensions.Measure(sketch);measured.Validate();
        Assert.Equal(5,measured.Constraints.OfType<DistanceConstraint>().Single().Distance,12);
        Assert.Equal(-8,measured.Constraints.OfType<OffsetXConstraint>().Single().Offset,12);
        Assert.Equal(5,measured.Constraints.OfType<OffsetYConstraint>().Single().Offset,12);
        Assert.Equal(8,measured.Constraints.OfType<LengthConstraint>().Single().Length,12);
        Assert.Equal(new[]{2.5,5d},measured.Constraints.OfType<RadiusConstraint>().Select(r=>Math.Round(r.Radius,12)));
        Assert.Equal(Math.Acos(3/5d),measured.Constraints.OfType<AngleConstraint>().Single().AngleRadians,12);
        Assert.Equal(4,measured.Constraints.OfType<PointLineDistanceConstraint>().Single().Distance,12);
        Assert.Same(measured,SketchReferenceDimensions.Measure(measured));

        // The solver leaves them out (nothing is fixed by them) and hands back what it found measured. Compared one by one: two
        // ImmutableArrays are equal to xunit only when they share their array.
        var report=new ManagedSketchConstraintSolver().SolveAsync(sketch).GetAwaiter().GetResult();
        Assert.True(report.Succeeded,report.Diagnostic);Assert.True(sketch.Points.SequenceEqual(report.Solution!.Points));
        Assert.Equal(measured.Constraints.Length,report.Solution.Constraints.Length);
        foreach(var (e,s) in measured.Constraints.Zip(report.Solution.Constraints))
        {
            Assert.Equal(e.Id,s.Id);Assert.True(s.IsReference);Assert.False(s.IsEnabled);
            Assert.Equal(e,s);
        }

        // A reference is a disabled dimension: an enabled one, or a relation, is refused.
        var length=measured.Constraints.OfType<LengthConstraint>().Single();
        Assert.Throws<CadValidationException>(()=>(measured with{Constraints=measured.Constraints.Replace(length,length with{IsEnabled=true})}).Validate());
        Assert.Throws<CadValidationException>(()=>(measured with{Constraints=measured.Constraints.Add(new HorizontalConstraint(SketchConstraintId.New(),first.Id,false){IsReference=true})}).Validate());
        Assert.Throws<CadValidationException>(()=>SketchReferenceDimensions.SetReference(measured,new HorizontalConstraint(SketchConstraintId.New(),first.Id),true));
        // Made driving again, it keeps the measured value; points on each other leave the last value.
        var driving=SketchReferenceDimensions.SetReference(measured,length,false);
        Assert.True(driving.IsEnabled);Assert.False(driving.IsReference);Assert.Equal(8,((LengthConstraint)driving).Length,12);
        var together=measured with{Points=measured.Points.Replace(b,b with{Position=a.Position})};
        Assert.Null(SketchReferenceDimensions.Measured(together,measured.Constraints.OfType<DistanceConstraint>().Single()));
    }
}
