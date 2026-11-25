using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Assemblies;

/// <summary>Cylindrical, screw, planar and ball joints, carried joints, belts and closed loops.</summary>
public sealed class MechanismLoopTests
{
    private static readonly Vector3d Z=Vector3d.UnitZ,X=new(1,0,0),Y=new(0,1,0);
    private static (DocumentSnapshot Doc,OccurrencePath[] Paths) Parts(int count)
    {
        var doc=DocumentSnapshot.Create("Mechanism");var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];var part=new PartDefinition(DefinitionId.New(),"Link",[],[]);
        var slots=Enumerable.Range(0,count).Select(i=>new ComponentSlot(ComponentSlotId.New(),part.Id,"Link "+i,RigidTransform3d.Identity)).ToImmutableArray();
        doc=doc with{Definitions=doc.Definitions.Add(part.Id,part).SetItem(root.Id,root with{Children=slots})};
        return (doc,[..slots.Select(s=>new OccurrencePath(doc.Id,[s.Id]))]);
    }
    private static MechanismJoint Turn(OccurrencePath path,Vector3d origin,Vector3d axis,bool passive=false,OccurrencePath? carrier=null)=>
        new(Guid.NewGuid(),"Turn "+origin.X,MechanismJointKind.Revolute,path,origin,axis,-100,100){Passive=passive,Base=carrier};
    private static double Distance(Vector3d a,Vector3d b)=>(a-b).Length;

    [Fact]
    public void ASliderCrankFollowsItsFormulaThroughAWholeTurn()
    {
        var (doc,p)=Parts(3);const double r=10,l=30;
        var crank=Turn(p[0],Vector3d.Zero,Z);var rod=Turn(p[1],new(r,0,0),Z,true,p[0]);
        var piston=new MechanismJoint(Guid.NewGuid(),"Piston",MechanismJointKind.Slider,p[2],Vector3d.Zero,X,-100,100){Passive=true};
        var loop=new MechanismLoop(Guid.NewGuid(),"Pin",MechanismLoopKind.Revolute,p[1],p[2],new(r+l,0,0),Z);
        var book=new MechanismBook([crank,rod,piston],[]){Loops=[loop]};
        foreach(var frame in book.Sweep(doc,crank.Id,0,2*Math.PI,72))
        {
            double angle=frame.DriverValue;Assert.Equal(r*Math.Cos(angle)+Math.Sqrt(l*l-r*r*Math.Sin(angle)*Math.Sin(angle))-(r+l),frame.Values[piston.Id],7);
            // The rod stays on the crank pin.
            Assert.True(Distance(frame.Motions[p[1]].Apply(new(r,0,0)),frame.Motions[p[0]].Apply(new(r,0,0)))<1e-9);
        }
        // One call from home follows the same branch as small steps do.
        Assert.Equal(book.Sweep(doc,crank.Id,0,5,50)[^1].Values[piston.Id],book.Solve(new Dictionary<Guid,double>{[crank.Id]=5})[piston.Id],8);
        Assert.Equal([crank.Id],book.Drivers.Select(d=>d.Id));
    }

    private static (DocumentSnapshot Doc,OccurrencePath[] P,MechanismBook Book,MechanismJoint Crank,MechanismJoint Rocker,Vector3d C) FourBar()
    {
        var (doc,p)=Parts(3);double x=2200d/60,y=Math.Sqrt(900-(x-40)*(x-40));var c=new Vector3d(x,y,0);
        var crank=Turn(p[0],Vector3d.Zero,Z);var coupler=Turn(p[1],new(10,0,0),Z,true,p[0]);var rocker=Turn(p[2],new(40,0,0),Z,true);
        return (doc,p,new MechanismBook([crank,coupler,rocker],[]){Loops=[new(Guid.NewGuid(),"Pin",MechanismLoopKind.Revolute,p[1],p[2],c,Z)]},crank,rocker,c);
    }

    [Fact]
    public void AFourBarKeepsItsBranchAndClosesAfterATurn()
    {
        var (doc,p,book,crank,rocker,c)=FourBar();
        var frames=book.Sweep(doc,crank.Id,0,2*Math.PI,90);
        foreach(var f in frames)
        {
            var pin=f.Motions[p[0]].Apply(new(10,0,0));var end=f.Motions[p[1]].Apply(c);
            Assert.Equal(10,pin.Length,9);Assert.Equal(40,Distance(pin,end),7);Assert.Equal(30,Distance(end,new(40,0,0)),7);
            Assert.True(end.Y>0);Assert.True(Distance(end,f.Motions[p[2]].Apply(c))<1e-7);
        }
        Assert.Equal(0,frames[^1].Values[rocker.Id],8);
    }

    [Fact]
    public void ADeadPointAndAnUndeterminedLoopAreRefused()
    {
        var (doc,p,book,crank,rocker,_)=FourBar();
        // Driven at the rocker, the crank reaches a dead point.
        var driven=book with{Joints=[book.Joints[0] with{Passive=true},book.Joints[1],book.Joints[2] with{Passive=false}]};
        Assert.Contains("dead point",Assert.Throws<CadValidationException>(()=>driven.Solve(new Dictionary<Guid,double>{[rocker.Id]=1.5})).Message);
        // Three passive turns and one planar pin: one of them stays free.
        var free=book with{Joints=[..book.Joints.Select(j=>j with{Passive=true})]};
        Assert.Contains("do not determine",Assert.Throws<CadValidationException>(()=>free.Solve(new Dictionary<Guid,double>())).Message);
        Assert.Throws<CadValidationException>(()=>(book with{Loops=[]}).ValidateStructure(doc.Id));
        Assert.Throws<CadValidationException>(()=>(book with{Joints=[..book.Joints.Select(j=>j with{Passive=false})]}).ValidateStructure(doc.Id));
        Assert.Throws<CadValidationException>(()=>(book with{Loops=[book.Loops[0] with{Second=p[1]}]}).ValidateStructure(doc.Id));
        // A relation drives the rocker, so a loop cannot.
        var relation=new MechanismRelation(Guid.NewGuid(),"Belt",MechanismRelationKind.Belt,crank.Id,rocker.Id,.5);
        Assert.Throws<CadValidationException>(()=>(book with{Relations=[relation]}).ValidateStructure(doc.Id));
        // Limits hold for passive coordinates too.
        var limited=book with{Joints=[book.Joints[0],book.Joints[1],book.Joints[2] with{Min=-.1,Max=.1}]};
        Assert.Contains("limits",Assert.Throws<CadValidationException>(()=>limited.Solve(new Dictionary<Guid,double>{[crank.Id]=3})).Message);
    }

    [Fact]
    public void ASpatialLinkWithBallJointsCloses()
    {
        // A crank about Z and a rocker about X, joined by a rod with a ball at each end.
        var (doc,p)=Parts(3);var pin=new Vector3d(10,0,0);var end=new Vector3d(30,15,20);var axis=(end-pin).Normalized();var direction=axis.Cross(Y).Normalized();
        var crank=Turn(p[0],Vector3d.Zero,Z);var rocker=new MechanismJoint(Guid.NewGuid(),"Rocker",MechanismJointKind.Revolute,p[2],new(30,0,5),X,-3,3){Passive=true};
        var rod=new MechanismJoint(Guid.NewGuid(),"Rod",MechanismJointKind.Ball,p[1],pin,axis,-Math.PI,Math.PI){Base=p[0],Direction=direction,
            More=[new(Guid.NewGuid(),-Math.PI,Math.PI,true),new(Guid.NewGuid(),-Math.PI,Math.PI,true)]};
        var book=new MechanismBook([crank,rod,rocker],[]){Loops=[new(Guid.NewGuid(),"Ball",MechanismLoopKind.Ball,p[1],p[2],end,Z)]};
        double length=(end-pin).Length;
        foreach(var f in book.Sweep(doc,crank.Id,.0,.5,20))
        {
            var a=f.Motions[p[0]].Apply(pin);var b=f.Motions[p[2]].Apply(end);
            Assert.Equal(length,Distance(a,b),7);Assert.Equal(30,b.X,9);Assert.True(Distance(b,f.Motions[p[1]].Apply(end))<1e-7);
        }
        // The spin of the rod about itself is a driver of its own.
        Assert.Equal(new[]{crank.Id,rod.Id}.Order(),book.Drivers.Select(d=>d.Id).Order());
    }

    [Fact]
    public void NewJointsMoveAsTheirKindsSay()
    {
        var path=Parts(1).Paths[0];var o=new Vector3d(5,0,0);
        var screw=new MechanismJoint(Guid.NewGuid(),"S",MechanismJointKind.Screw,path,o,Z,-100,100){Pitch=2};
        Assert.True(Distance(screw.Motion([Math.PI]).Apply(new(6,0,0)),new(4,0,1))<1e-12);
        var cylinder=new MechanismJoint(Guid.NewGuid(),"C",MechanismJointKind.Cylindrical,path,o,Z,-100,100){More=[new(Guid.NewGuid(),-5,5)]};
        Assert.True(Distance(cylinder.Motion([Math.PI/2,3]).Apply(new(6,0,0)),new(5,1,3))<1e-12);
        var plane=new MechanismJoint(Guid.NewGuid(),"P",MechanismJointKind.Planar,path,o,Z,-100,100){Direction=X,More=[new(Guid.NewGuid(),-5,5),new(Guid.NewGuid(),-3,3)]};
        Assert.True(Distance(plane.Motion([2,3,Math.PI/2]).Apply(new(6,0,0)),new(7,4,0))<1e-12);
        var ball=new MechanismJoint(Guid.NewGuid(),"B",MechanismJointKind.Ball,path,o,Z,-3,3){Direction=X,More=[new(Guid.NewGuid(),-3,3),new(Guid.NewGuid(),-3,3)]};
        Assert.True(Distance(ball.Motion([0,0,Math.PI/2]).Apply(new(6,0,0)),new(5,0,-1))<1e-12);
        foreach(var bad in new[]{screw with{Pitch=0},cylinder with{More=[]},plane with{Direction=null},plane with{Direction=Z},ball with{Pitch=1}})
            Assert.Throws<CadValidationException>(()=>bad.Validate(path.DocumentId));
    }

    [Fact]
    public async Task CarriedJointsAndLoopsPersistAndBecomeTheNewHome()
    {
        var (doc,p,book,crank,rocker,c)=FourBar();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(doc,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new SetMechanismsCommand(book));
        using var files=new TestFiles();var path=files.PathFor("loops.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Equal("0.7.18",manifest.ApplicationVersion);Assert.Contains(ExtendedModelingCapability.MechanismJoints,manifest.RequiredCapabilities);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,assets))
        {
            Assert.Equal(book.Joints.ToArray(),loaded.Snapshot.Mechanisms.Joints.ToArray());Assert.Equal(book.Loops.ToArray(),loaded.Snapshot.Mechanisms.Loops.ToArray());
        }
        var expected=book.Solve(new Dictionary<Guid,double>{[crank.Id]=1.2});
        await session.ExecuteAsync(new ApplyMechanismPoseCommand(new Dictionary<Guid,double>{[crank.Id]=.5}));
        // From the new home, the remaining angle leads to the same place.
        var rebased=session.Snapshot.Mechanisms;var world=session.Snapshot.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.WorldTransform);
        var values=rebased.Solve(new Dictionary<Guid,double>{[crank.Id]=.7});
        Assert.Equal(expected[rocker.Id],book.Solve(new Dictionary<Guid,double>{[crank.Id]=.5})[rocker.Id]+values[rocker.Id],7);
        var end=(rebased.Motions(values,p)[p[2]]*world[p[2]]).Apply(c);
        Assert.True(Distance(end,book.Motions(expected,p)[p[2]].Apply(c))<1e-7);
        await session.UndoAsync();Assert.Equal(book.Joints.ToArray(),session.Snapshot.Mechanisms.Joints.ToArray());
    }

    [Fact]
    public async Task APlainMechanismKeepsItsOldFormat()
    {
        var (doc,p)=Parts(2);var a=Turn(p[0],Vector3d.Zero,Z);var b=Turn(p[1],new(30,0,0),Z);var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(doc,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new SetMechanismsCommand(new([a,b],[new(Guid.NewGuid(),"Gear",MechanismRelationKind.Gear,a.Id,b.Id,-1)])));
        using var files=new TestFiles();var path=files.PathFor("plain.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        Assert.DoesNotContain(ExtendedModelingCapability.MechanismJoints,CadoryxArchive.Manifest(path).RequiredCapabilities);
        var text=System.Text.Encoding.UTF8.GetString(MechanismSectionStorage.Encode(session.Snapshot));
        foreach(var name in new[]{"base","passive","pitch","direction","more","loops"})Assert.DoesNotContain("\""+name+"\"",text,StringComparison.OrdinalIgnoreCase);
        // A belt turns both the same way and needs the new version.
        await session.ExecuteAsync(new SetMechanismsCommand(new([a,b],[new(Guid.NewGuid(),"Belt",MechanismRelationKind.Belt,a.Id,b.Id,.5)])));
        Assert.Equal(.5,session.Snapshot.Mechanisms.Solve(new Dictionary<Guid,double>{[a.Id]=1})[b.Id],12);
        await session.SaveAsync(new CadDocumentStorage(),path);Assert.Contains(ExtendedModelingCapability.MechanismJoints,CadoryxArchive.Manifest(path).RequiredCapabilities);
        // A joint cannot carry itself through another.
        Assert.Throws<CadValidationException>(()=>new MechanismBook([a with{Base=p[1]},b with{Base=p[0]}],[]).ValidateStructure(doc.Id));
    }

    [Fact]
    public async Task TheEditorAuthorsJointsCoordinatesAndLoops()
    {
        var (doc,p,_,_,_,c)=FourBar();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(doc,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        await using var editor=new MechanismEditorViewModel(document,kernel);
        MechanismJointViewModel Add(int i,double x){editor.SelectedOccurrence=editor.Occurrences.Single(o=>o.Path.Equals(p[i]));editor.AddJointCommand.Execute(null);var j=editor.SelectedJoint!;j.OriginX=x;j.OriginY=j.OriginZ=0;return j;}
        var crank=Add(0,0);var coupler=Add(1,10);coupler.Carrier=editor.Carriers.Single(o=>o.Path is {} path&&path.Equals(p[0]));coupler.Coordinates[0].Passive=true;
        coupler.Coordinates[0].Min=-720;coupler.Coordinates[0].Max=720;
        var rocker=Add(2,40);rocker.Coordinates[0].Passive=true;
        editor.SelectedOccurrence=editor.Occurrences.Single(o=>o.Path.Equals(p[1]));editor.AddLoopCommand.Execute(null);var loop=editor.SelectedLoop!;
        loop.Second=editor.Carriers.Single(o=>o.Path is {} path&&path.Equals(p[2]));loop.OriginX=c.X;loop.OriginY=c.Y;loop.OriginZ=0;
        Assert.Equal([crank.Coordinates[0]],editor.DriverChoices());editor.StudyDriver=crank.Coordinates[0];editor.CheckCollisions=false;editor.StudyTo=360;editor.StudySteps=12;
        await editor.RunStudyCommand.ExecuteAsync(null);Assert.True(editor.HasStudy,editor.Status);
        await editor.SaveCommand.ExecuteAsync(null);Assert.Single(session.Snapshot.Mechanisms.Loops);Assert.Equal(p[0],session.Snapshot.Mechanisms.Joints[1].Base);
        // A kind with more coordinates adds them, and going back removes them with the relations that used them.
        editor.AddRelationCommand.Execute(null);rocker.Kind=MechanismJointKind.Planar;Assert.Equal(3,rocker.Coordinates.Count);Assert.Equal(5,editor.Coordinates.Count);
        var relation=editor.Relations.Single();relation.Follower=rocker.Coordinates[2];rocker.Kind=MechanismJointKind.Cylindrical;Assert.Equal(2,rocker.Coordinates.Count);Assert.Empty(editor.Relations);
        // What was saved loads back.
        await using var again=new MechanismEditorViewModel(document,kernel);
        Assert.Equal(session.Snapshot.Mechanisms.Joints.Select(j=>(j.Id,j.Kind,j.Base,j.Passive)),again.Book().Joints.Select(j=>(j.Id,j.Kind,j.Base,j.Passive)));
        Assert.Equal(session.Snapshot.Mechanisms.Loops.ToArray(),again.Book().Loops.ToArray());
        document.Detach();
    }
}
