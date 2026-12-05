using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Editors;

/// <summary>
/// The modeling editors worked through their view models on real geometry: values and names in the interface language, inputs that a mode
/// ignores switched off, reopened values filled back, datum lists limited to the part being edited and messages that say what to do.
/// </summary>
public sealed class EditorUsabilityTests
{
    private static readonly BoxRecipe Block=new(40,30,20,RigidTransform3d.Identity);
    private static T InChinese<T>(Func<T> make)
    {
        var culture=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
        try{return make();}finally{CultureInfo.CurrentUICulture=culture;}
    }
    private sealed class Scene:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}
        public Scene(DocumentSnapshot? initial=null){Session=new(initial??DocumentSnapshot.Create("Editors"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        public Task Run(ICadDocumentCommand command)=>Session.ExecuteAsync(command);
        public async ValueTask DisposeAsync(){Document.Detach();await Session.DisposeAsync();}
    }
    private static (DocumentSnapshot Snapshot,DefinitionId A,DefinitionId B) TwoParts()
    {
        var d=DocumentSnapshot.Create("Two parts");var a=DefinitionId.New();var b=DefinitionId.New();var root=(AssemblyDefinition)d.Definitions[d.RootAssemblyId];
        return (d with{Definitions=d.Definitions.Add(a,new PartDefinition(a,"A",[],[])).Add(b,new PartDefinition(b,"B",[],[]))
            .SetItem(root.Id,root with{Children=[new(ComponentSlotId.New(),a,"A",RigidTransform3d.Identity),new(ComponentSlotId.New(),b,"B",RigidTransform3d.Translate(100,0,0))]})},a,b);
    }

    /// <summary>
    /// 2026-12-06: a new hole or pattern is offered for the body selected in the main view. Before, its source was always the
    /// first of the list, whatever was selected, and had to be found again in a list of "part · body" names.
    /// </summary>
    [Fact]
    public async Task ANewHoleOrPatternIsOfferedForTheBodySelectedInTheView()
    {
        await using var s=new Scene();
        await s.Run(new AddBodyCommand(Block,"First"));await s.Run(new AddBodyCommand(Block,"Second"));await s.Run(new AddBodyCommand(Block,"Third"));
        var doc=s.Session.Snapshot;BodyId offered;
        // Nothing selected: the first of the list, as before.
        await using(var hole=new HoleEditorViewModel(s.Document,s.Kernel)){Assert.Equal(3,hole.Sources.Count);Assert.Same(hole.Sources[0],hole.SelectedSource);offered=hole.Sources[0].Body;}
        var body=doc.Bodies.Values.Last(b=>b.Id!=offered);
        var path=doc.EnumerateOccurrences().Single(o=>o.DefinitionId==body.PartId).Path;
        s.Document.Selection.Replace([new SelectionTarget(path,body.Id,body.Geometry.Revision)]);
        await using(var hole=new HoleEditorViewModel(s.Document,s.Kernel)){Assert.Equal(body.Id,hole.SelectedSource!.Body);Assert.True(hole.IsNew);}
        await using(var pattern=new RepetitionEditorViewModel(s.Document,s.Kernel)){Assert.Equal(body.Id,pattern.SelectedSource!.Body);Assert.True(pattern.IsNew);}
    }

    [Fact]
    public async Task TheParameterTableShowsDegreesDriveTargetsInChineseAndAsksToApplyFirst()
    {
        await using var s=new Scene();await s.Run(new AddBodyCommand(new CylinderRecipe(5,10,RigidTransform3d.Identity),"Pin"));
        var feature=s.Session.Snapshot.Features.Values.Single();
        await using var editor=InChinese(()=>new ParameterEditorViewModel(s.Document,s.Kernel));
        var radius=editor.Targets.Single(t=>t.Target==ParameterTarget.Feature(feature.Id,"Radius"));
        Assert.Contains("半径",radius.Label);Assert.DoesNotContain("Radius",radius.Label);
        editor.NewParameterCommand.Execute(null);editor.ParameterName="turn";editor.Dimension=ParameterDimension.Angle;editor.Expression="90 deg";
        await editor.PreviewCommand.ExecuteAsync(null);
        Assert.False(editor.CanConfirm);Assert.Equal(string.Format(Strings.ParameterApplyFirstFormat,Strings.ParameterApply),editor.Status);
        editor.ApplyParameterCommand.Execute(null);await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
        Assert.Equal("90°",editor.Parameters.Single(p=>p.Name=="turn").Value);
    }

    [Fact]
    public async Task DatumSourcesAreNamedInChineseTheMidplaneValueIsOffAndPreviewAsksToApplyFirst()
    {
        var (initial,part)=TestDocuments.SinglePart();await using var s=new Scene(initial);await s.Run(new AddBodyCommand(Block,"Block",part));
        await using var editor=InChinese(()=>new DatumEditorViewModel(s.Document,s.Kernel));
        Assert.Equal("",editor.Status);
        Assert.Contains(editor.Sources,c=>c.Label.EndsWith(" · X 最小面",StringComparison.Ordinal));Assert.DoesNotContain(editor.Sources,c=>c.Label.Contains("XMin",StringComparison.Ordinal));
        editor.NewPlaneCommand.Execute(null);Assert.True(editor.CanSetValue);
        editor.Kind=DatumPlaneKind.Midplane;Assert.False(editor.CanSetValue);editor.Kind=DatumPlaneKind.Offset;Assert.True(editor.CanSetValue);
        await editor.PreviewCommand.ExecuteAsync(null);
        Assert.False(editor.CanConfirm);Assert.Equal(string.Format(Strings.DatumApplyFirstFormat,Strings.DatumApply),editor.Status);
        editor.ApplyPlaneCommand.Execute(null);await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
    }

    [Fact]
    public async Task TheGridDirectionIsUsedOnlyForANewLinearArrayAndComesBackWhenTheGridIsReopened()
    {
        await using var s=new Scene();await s.Run(new AddBodyCommand(Block,"Block"));
        await using(var editor=new RepetitionEditorViewModel(s.Document,s.Kernel))
        {
            Assert.Equal("",editor.Status);Assert.True(editor.CanSetSecondDirection);Assert.Equal(2,editor.CountMinimum);
            editor.Kind=RepetitionKind.Circular;Assert.False(editor.CanSetSecondDirection);
            editor.Kind=RepetitionKind.Mirror;Assert.False(editor.CanSetSecondDirection);Assert.Equal(1,editor.CountMinimum);
            editor.Kind=RepetitionKind.Linear;editor.ReplayHole=true;Assert.False(editor.CanSetSecondDirection);editor.ReplayHole=false;Assert.True(editor.CanSetSecondDirection);
            editor.Count=2;editor.Step=50;editor.SecondCount=3;editor.SecondStep=0;
            await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);Assert.Equal(string.Format(Strings.ParameterError,Strings.GridSecondStepZero),editor.Status);
            editor.SecondStep=40;await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var row=s.Session.Snapshot.Features.Values.Single(f=>f.Recipe is RepetitionRecipe&&s.Session.Snapshot.Features.Values.Any(g=>g.Inputs.Contains(f.Id)&&g.Recipe is RepetitionRecipe));
        await using(var editor=new RepetitionEditorViewModel(s.Document,s.Kernel,row.Id))
        {
            Assert.False(editor.CanSetSecondDirection);Assert.Equal(3,editor.SecondCount);Assert.Equal(40,editor.SecondStep,9);
        }
    }

    [Fact]
    public async Task AnAssemblyArrayGetsItsStepBackAfterATripThroughMirror()
    {
        await using var s=new Scene();await s.Run(new AddBodyCommand(new BoxRecipe(4,3,2,RigidTransform3d.Identity),"Source"));
        var source=s.Session.Snapshot.EnumerateOccurrences().Single().Path;
        await using var editor=new AssemblyRepetitionEditorViewModel(s.Document,s.Kernel,source);
        Assert.Equal("",editor.Status);
        editor.Step=8;editor.Kind=RepetitionKind.Mirror;Assert.Equal(0,editor.Step);
        editor.Kind=RepetitionKind.Linear;Assert.Equal(8,editor.Step);Assert.Equal(3,editor.Count);
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
        editor.Kind=RepetitionKind.Mirror;editor.Kind=RepetitionKind.Circular;Assert.Equal(8,editor.Step);
    }

    [Fact]
    public async Task HoleAndExtrusionDatumsAreThoseOfThePartWithoutStaleOnes()
    {
        var (initial,a,b)=TwoParts();await using var s=new Scene(initial);
        await s.Run(new AddBodyCommand(Block,"Plate",a));await s.Run(new AddBodyCommand(Block,"Spare",a));await s.Run(new AddBodyCommand(Block,"Other",b));
        var spare=s.Session.Snapshot.Features.Values.Single(f=>f.Name=="Spare");
        var good=new CadDatumPlane(Guid.NewGuid(),a,"Good",DatumPlaneKind.Offset,DatumPlaneSource.Base(DocumentWorkPlaneKind.XY),Value:5);
        var stale=new CadDatumPlane(Guid.NewGuid(),a,"Gone",DatumPlaneKind.Offset,DatumPlaneSource.Box(spare.Id,BoxBoundary.ZMax),Value:1);
        var other=new CadDatumPlane(Guid.NewGuid(),b,"Elsewhere",DatumPlaneKind.Offset,DatumPlaneSource.Base(DocumentWorkPlaneKind.XY),Value:5);
        await s.Run(new SetDatumsCommand(DatumBook.Empty with{Planes=new[]{good,stale,other}.ToImmutableDictionary(p=>p.Id)}));
        await s.Run(new SetFeatureSuppressionCommand(spare.Id,true));Assert.True(s.Session.Snapshot.Datums.Planes[stale.Id].IsStale);
        await using(var hole=new HoleEditorViewModel(s.Document,s.Kernel))
        {
            Assert.Equal("",hole.Status);
            hole.SelectedSource=hole.Sources.Single(c=>c.Label.EndsWith("Plate",StringComparison.Ordinal));
            Assert.Equal(new Guid?[]{null,good.Id},hole.Datums.Select(d=>d.Datum));
            hole.SelectedSource=hole.Sources.Single(c=>c.Label.EndsWith("Other",StringComparison.Ordinal));
            Assert.Equal(new Guid?[]{null,other.Id},hole.Datums.Select(d=>d.Datum));
        }
        await using(var extrusion=new ExtrusionEditorViewModel(s.Document,s.Kernel))
        {
            Assert.Equal("",extrusion.Status);
            extrusion.SelectedPart=extrusion.Parts.Single(p=>p.Value==a);Assert.Equal(new Guid?[]{null,good.Id},extrusion.Datums.Select(d=>d.Value));
            extrusion.SelectedPart=extrusion.Parts.Single(p=>p.Value==b);Assert.Equal(new Guid?[]{null,other.Id},extrusion.Datums.Select(d=>d.Value));
        }
    }

    [Fact]
    public async Task TheSurfaceToolLabelFollowsTheOperationAndATypedNameIsKept()
    {
        await using var s=new Scene();await s.Run(new AddBodyCommand(Block,"Block"));await s.Run(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Translate(10,10,10)),"Tool"));
        await using var editor=InChinese(()=>new SurfaceEditorViewModel(s.Document,s.Kernel,SurfaceEditOperation.Trim));
        Assert.Equal("",editor.Status);Assert.All(editor.Bodies,b=>Assert.DoesNotContain("Solid",b.Label));Assert.Contains(editor.Bodies,b=>b.Label.EndsWith("(实体)",StringComparison.Ordinal));
        Assert.Equal(Strings.SurfaceTrimTool,editor.ToolLabel);
        editor.Operation=SurfaceEditOperation.ReplaceFace;Assert.Equal(Strings.SurfaceReplacementSheet,editor.ToolLabel);
        Assert.Equal(editor.Operations.Single(o=>o.Value==SurfaceEditOperation.ReplaceFace).Label,editor.ObjectName);
        editor.ObjectName="Lid cut";editor.Operation=SurfaceEditOperation.Trim;Assert.Equal("Lid cut",editor.ObjectName);Assert.Equal("",editor.Status);
    }

    [Fact]
    public async Task TheMotionStudyRangeAndUnitFollowTheDrivenJoint()
    {
        await using var s=new Scene();await s.Run(new AddBodyCommand(Block,"Block"));await s.Run(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));
        await using var editor=new MechanismEditorViewModel(s.Document,s.Kernel);
        editor.AddJointCommand.Execute(null);var joint=Assert.Single(editor.Joints);
        Assert.Equal("°",editor.StudyUnit);Assert.Equal((0.0,360.0),(editor.StudyFrom,editor.StudyTo));
        joint.Kind=MechanismJointKind.Slider;
        Assert.Equal("mm",editor.StudyUnit);Assert.Equal((0.0,100.0),(editor.StudyFrom,editor.StudyTo));Assert.Equal("mm",editor.StudyDriver!.Unit);
        editor.StudyTo=50;joint.Kind=MechanismJointKind.Revolute;Assert.Equal("°",editor.StudyUnit);Assert.Equal(50,editor.StudyTo);
    }
}
