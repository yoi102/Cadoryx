using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>Curve-driven patterns and ribs, drawn as sketch curves.</summary>
public sealed class PathFeatureTests
{
    private static async Task<SketchId> Sketch(CadDocumentSession session,DefinitionId part,RigidTransform3d plane,Action<SketchDraft> draw)
    {
        var draft=new SketchDraft(CadSketch.Create(part,"Path",plane));draw(draft);
        await session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        return draft.Value.Id;
    }
    private static CadBody Visible(CadDocumentSession session)=>Assert.Single(session.Snapshot.Bodies.Values,b=>b.IsVisible&&b.Geometry.Kind!=BodyKind.Empty);

    [Fact]
    public async Task CopiesSpreadEvenlyAlongALineAndTurnWithAnArc()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(initial,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,2,2,RigidTransform3d.Identity),"Pin",part));
        var line=await Sketch(session,part,RigidTransform3d.Identity,d=>d.AddLine(new(0,0),new(30,0)));
        await session.ExecuteAsync(BodyEditCommands.CurvePattern(Visible(session).Id,line,4,alignToCurve:false,fuse:false));
        var row=Visible(session);
        // Copies at x = 0, 10, 20, 30.
        Assert.Equal(32,row.Geometry.VolumeMm3,4);Assert.Equal(32,row.Geometry.Bounds.Max.X,4);Assert.Equal(BodyKind.Compound,row.Geometry.Kind);
        var recipe=Assert.IsType<CurvePatternRecipe>(session.Snapshot.Features[row.Producer!.Value].Recipe);
        Assert.Equal(line,recipe.Path.Source!.Sketch);

        // Editing the pin moves every copy; the file keeps the pattern and its sketch.
        var pin=session.Snapshot.Features.Values.Single(f=>f.Recipe is BoxRecipe).Id;
        await session.ExecuteAsync(new Cadoryx.Commands.History.RecomputeCommand(pin,new BoxRecipe(1,1,1,RigidTransform3d.Identity)));
        Assert.Equal(4,Visible(session).Geometry.VolumeMm3,4);
        using var files=new TestFiles();var path=files.PathFor("curve-pattern.cadoryx");
        await session.SaveAsync(new CadDocumentStorage(),path);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,assets))
        {
            var stored=Assert.Single(loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<CurvePatternRecipe>());
            Assert.Equal(4,stored.Count);Assert.Equal(line,stored.Path.Source!.Sketch);Assert.False(stored.AlignToCurve);
        }
        await session.UndoAsync();await session.UndoAsync();

        // Along a quarter circle about the origin, aligned: the last copy has turned 90° and sits on the Y axis.
        var block=Visible(session);
        await session.ExecuteAsync(new Cadoryx.Commands.History.RecomputeCommand(pin,new BoxRecipe(4,2,2,RigidTransform3d.Translate(18,-1,0))));
        var arc=await Sketch(session,part,RigidTransform3d.Identity,d=>d.AddArc(new(20,0),new(20/Math.Sqrt(2),20/Math.Sqrt(2)),new(0,20)));
        await session.ExecuteAsync(BodyEditCommands.CurvePattern(Visible(session).Id,arc,3,alignToCurve:true,fuse:false));
        var turned=Visible(session);
        Assert.Equal(48,turned.Geometry.VolumeMm3,3);
        // Turned, the last 4 mm long block runs along Y from 18 to 22.
        Assert.Equal(22,turned.Geometry.Bounds.Max.Y,3);Assert.Equal(-1,turned.Geometry.Bounds.Min.X,3);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(BodyEditCommands.CurvePattern(turned.Id,arc,1,true,false)));
    }

    [Fact]
    public async Task ARibFillsTheCornerOfABracketOnTheChosenSide()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(initial,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,10,4,RigidTransform3d.Identity),"Floor",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,10,40,RigidTransform3d.Identity),"Wall",part));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Fuse,session.Snapshot.Bodies.Keys.ToArray()));
        var bracket=Visible(session);Assert.Equal(1600+1440,bracket.Geometry.VolumeMm3,3);
        // The XZ plane through the middle of the bracket (sketch Y is world Z).
        var plane=new RigidTransform3d(new(0,5,0),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),Math.PI/2));
        var lines=await Sketch(session,part,plane,d=>d.AddLine(new(4,30),new(30,4)));

        // The left of the line points away from the corner: nothing closes the rib off there.
        var before=session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(BodyEditCommands.Rib(bracket.Id,lines,2,flip:false)));
        Assert.Same(before,session.Snapshot);

        // Towards the corner: a 26 x 26 triangle, 2 mm thick.
        await session.ExecuteAsync(BodyEditCommands.Rib(bracket.Id,lines,2,flip:true));
        var ribbed=Visible(session);
        Assert.Equal(3040+26*26/2.0*2,ribbed.Geometry.VolumeMm3,3);Assert.Equal(BodyKind.Solid,ribbed.Geometry.Kind);
        Assert.IsType<RibRecipe>(session.Snapshot.Features[ribbed.Producer!.Value].Recipe);

        using var files=new TestFiles();var path=files.PathFor("rib.cadoryx");
        await session.SaveAsync(new CadDocumentStorage(),path);Assert.Contains("cadoryx.body-features.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
        var stored=Assert.Single(loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<RibRecipe>());
        Assert.Equal(2,stored.Thickness);Assert.True(stored.Flip);Assert.Equal(lines,stored.Path.Source!.Sketch);

        // Body features predate their declaration by one build: a file written before 0.7.13 may carry them undeclared, a
        // current one may not.
        Assert.Equal("0.7.22",CadoryxArchive.Manifest(path).ApplicationVersion);
        var legacy=files.PathFor("legacy-rib.cadoryx");File.Copy(path,legacy);
        CadoryxArchive.RewriteManifest(legacy,m=>m with{ApplicationVersion="0.7.12",RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.body-features.1")});
        using(var old=await new CadDocumentStorage().LoadAsync(legacy,assets))Assert.Single(old.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<RibRecipe>());
        var undeclared=files.PathFor("undeclared-rib.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.body-features.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>new CadDocumentStorage().LoadAsync(undeclared,assets));
    }
}
