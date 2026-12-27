using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using MessagePack;
using Xunit;
using static Cadoryx.Tests.CadoryxArchive;
using Strings=Cadoryx.Lang.Strings.Strings;
using TopologySnapshot=global::Cadoryx.NativeOcct.Topology.TopologySnapshot;

namespace Cadoryx.Tests.Assemblies;

/// <summary>
/// 2026-12-09, the assembly part of the comparison with other CAD (docs/CAD_WORKFLOW_COMPARISON.md A1–A3): a component is inserted
/// with one button and clicks in the view; a mate is flipped and kept at a distance right after it is made, and later from the
/// model tree, where the mates are listed under their assembly with their state.
/// </summary>
public sealed class AssemblyWorkflowTests
{
    private sealed class Scene:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}
        public OccurrencePath First=null!,Second=null!;public BodyId Body;public DefinitionId Part;public string Fingerprint="";
        /// <summary>The faces of the 4 × 3 × 2 box by their outward direction in the part.</summary>
        public Dictionary<(int X,int Y,int Z),int> Faces {get;}=[];
        public Scene(){Session=new(DocumentSnapshot.Create("Workflow"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        public async Task Initialize()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,3,2,RigidTransform3d.Identity),"Shared box"));
            var body=Session.Snapshot.Bodies.Values.Single();Body=body.Id;Part=body.PartId;First=Session.Snapshot.EnumerateOccurrences().Single().Path;
            var slot=ComponentSlotId.New();await Session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(Session.Snapshot.Id,[]),body.PartId,slot,"Second",RigidTransform3d.Translate(9,1,0.5)));
            Second=new OccurrencePath(Session.Snapshot.Id,[slot]);
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);Fingerprint=map.Fingerprint;
            foreach(var face in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
            {
                var datum=await Kernel.ResolveAssemblyDatumAsync(Session.Snapshot,First,body.Id,face.Selection.Index,map.Fingerprint,Assets);
                var from=datum.LocalPoint-new Vector3d(2,1.5,1);
                var side=Math.Abs(from.X)>Math.Abs(from.Y)&&Math.Abs(from.X)>Math.Abs(from.Z)?(Math.Sign(from.X),0,0):Math.Abs(from.Y)>Math.Abs(from.Z)?(0,Math.Sign(from.Y),0):(0,0,Math.Sign(from.Z));
                Faces[side]=face.Selection.Index;
            }
            Assert.Equal(6,Faces.Count);
        }
        /// <summary>The one-step mate: the right side of the first box, then the left side of the second.</summary>
        public async Task<AssemblyConstraint> Mate()
        {
            var editor=Document.AssemblyConstraints;editor.StartMateCommand.Execute(null);
            await editor.ReceiveDatumPickAsync(First,Body,Faces[(1,0,0)],Fingerprint);
            await editor.ReceiveDatumPickAsync(Second,Body,Faces[(-1,0,0)],Fingerprint);
            return Assert.Single(Session.Snapshot.AssemblyConstraints.Values);
        }
        public RigidTransform3d World(OccurrencePath path)=>Document.Scene.Items.First(i=>i.Path.Equals(path)).WorldTransform;
        public async ValueTask DisposeAsync(){Document.Detach();await Session.DisposeAsync();}
    }
    private sealed class Icons:IToolboxIconProvider
    {public object ModelTree=>"";public object Properties=>"";public object Modeling=>"";public object Messages=>"";}
    private static async Task Until(Func<bool> done,Func<string>? state=null)
    {
        for(int i=0;i<500&&!done();i++)await Task.Delay(10);
        Assert.True(done(),"Not there in time: "+state?.Invoke());
    }
    private static bool Near(Vector3d a,Vector3d b,double tolerance=1e-6)=>(a-b).Length<tolerance;
    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;

    /// <summary>
    /// A2: right after the mate its options are at the top of the Properties panel: the faces are kept 2.5 mm apart, flipped to face the
    /// same way and back, each change and its solve one step of the history.
    /// </summary>
    [Fact]
    public async Task AfterTheMateItsDistanceAndFlipAreAtHandAndEachIsOneStep()
    {
        await using var s=new Scene();await s.Initialize();var editor=s.Document.AssemblyConstraints;var options=editor.Options;
        Assert.False(options.IsVisible);
        var mate=await s.Mate();
        // The new mate is selected, and what can be changed on it is shown at once; an angle does not apply to it and is not shown.
        Assert.Equal(mate.Id,options.Mate);Assert.True(options.IsVisible);Assert.True(options.CanFlip);Assert.True(options.ShowsDistance);Assert.False(options.ShowsAngle);
        Assert.Equal(0,options.DistanceMm);Assert.Equal(Strings.AssemblyMateFacesOpposed,options.DirectionText);
        Assert.Equal(Strings.AssemblyMateOffsetHint,options.DistanceHint);
        Assert.Contains(AssemblyConstraintsViewModel.StatusName(AssemblyConstraintStatus.Satisfied),options.Title);
        Assert.Equal(4,s.World(s.Second).Translation.X,6);

        // A distance typed and applied: the moving face stands 2.5 mm off the other, out along its normal. One step, solved.
        options.DistanceMm=2.5;Assert.True(options.HasDistanceChange);
        await options.ApplyDistanceCommand.ExecuteAsync(null);
        Assert.Equal(2.5,s.Session.Snapshot.AssemblyConstraints[mate.Id].OffsetMm);Assert.Equal(6.5,s.World(s.Second).Translation.X,6);
        Assert.Equal(Strings.AssemblyOffsetStep,s.Session.UndoNames[0]);Assert.Equal(2.5,options.DistanceMm);Assert.False(options.HasDistanceChange);
        Assert.Equal(AssemblyConstraintStatus.Satisfied,editor.Constraints.Single().State);
        // Esc: a value typed and not applied shows the mate as it is again, and nothing changes.
        var kept=s.Session.Snapshot;options.DistanceMm=9;options.Revert();Assert.Equal(2.5,options.DistanceMm);Assert.Same(kept,s.Session.Snapshot);
        // Applying a value that was not changed makes no step.
        await options.ApplyDistanceCommand.ExecuteAsync(null);Assert.Same(kept,s.Session.Snapshot);

        // Flip: the moving box is turned over; its left face now faces the way the right face of the other box does, still 2.5 mm out.
        await options.FlipCommand.ExecuteAsync(null);
        Assert.Equal(AssemblyMateAlignment.Aligned,s.Session.Snapshot.AssemblyConstraints[mate.Id].Alignment);
        var turned=s.World(s.Second);
        Assert.True(Near(turned.Rotation.Rotate(new Vector3d(-1,0,0)),new Vector3d(1,0,0)),$"The left face faces {turned.Rotation.Rotate(new Vector3d(-1,0,0))}.");
        Assert.Equal(6.5,turned.Apply(new Vector3d(0,1.5,1)).X,6);
        Assert.Equal(Strings.AssemblyMateFacesAligned,options.DirectionText);Assert.Equal(Strings.AssemblyFlipStep,s.Session.UndoNames[0]);
        Assert.Equal(AssemblyConstraintStatus.Satisfied,editor.Constraints.Single().State);Assert.True(options.IsVisible);
        // One undo takes the flip and its solve back; redo brings them again.
        await s.Session.UndoAsync();
        Assert.Equal(AssemblyMateAlignment.Either,s.Session.Snapshot.AssemblyConstraints[mate.Id].Alignment);
        Assert.True(Near(s.World(s.Second).Rotation.Rotate(new Vector3d(-1,0,0)),new Vector3d(-1,0,0)));Assert.Equal(6.5,s.World(s.Second).Translation.X,6);
        Assert.Equal(Strings.AssemblyMateFacesOpposed,options.DirectionText);
        await s.Session.RedoAsync();Assert.Equal(AssemblyMateAlignment.Aligned,s.Session.Snapshot.AssemblyConstraints[mate.Id].Alignment);
        // Flipped again: the faces face each other again.
        await options.FlipCommand.ExecuteAsync(null);
        Assert.Equal(AssemblyMateAlignment.Either,s.Session.Snapshot.AssemblyConstraints[mate.Id].Alignment);
        Assert.True(Near(s.World(s.Second).Rotation.Rotate(new Vector3d(-1,0,0)),new Vector3d(-1,0,0)));
        Assert.Equal(6.5,s.World(s.Second).Apply(new Vector3d(0,1.5,1)).X,6);
        // A negative distance puts the moving face behind the other.
        options.DistanceMm=-1;await options.ApplyDistanceCommand.ExecuteAsync(null);Assert.Equal(3,s.World(s.Second).Translation.X,6);
        Assert.Equal(AssemblyConstraintStatus.Satisfied,editor.Constraints.Single().State);

        // Selecting a body moves the options aside; choosing the mate again (its row in the model tree) shows them again.
        s.Document.Selection.SelectOccurrence(s.First);Assert.False(options.IsVisible);
        await s.Session.ExecuteAsync(DocumentEdits.SetVisibility(s.Body,true));Assert.False(options.IsVisible);
        editor.SelectMate(mate.Id);Assert.True(options.IsVisible);
        // A tool at work takes the panel: the options are not shown while it works.
        s.Document.StartTool("Box");Assert.False(options.IsVisible);s.Document.CancelModeling();Assert.True(options.IsVisible);
    }

    /// <summary>A2 for axes: a coaxial pair is flipped so its axes point against each other, then back the same way.</summary>
    [Fact]
    public async Task ACoaxialMateIsFlippedAndFlippedBack()
    {
        await using var s=new Scene();await s.Initialize();var editor=s.Document.AssemblyConstraints;
        var id=AssemblyConstraintId.New();var z=new Vector3d(0,0,1);
        Assert.True(await editor.EditMateAsync(AssemblyConstraintCommands.AddAxisPair(id,"Pin",AssemblyConstraintKind.Coaxial,s.First,s.Second,
            new Vector3d(2,1.5,0),new Vector3d(2,1.5,0),z,z,0),"Coaxial"));
        Assert.True(Near(s.World(s.Second).Rotation.Rotate(z),z));
        editor.SelectMate(id);var options=editor.Options;
        Assert.True(options.CanFlip);Assert.False(options.ShowsDistance);Assert.False(options.ShowsAngle);Assert.True(options.IsVisible);
        Assert.Equal(Strings.AssemblyMateAxesEither,options.DirectionText);
        await options.FlipCommand.ExecuteAsync(null);
        Assert.Equal(AssemblyMateAlignment.Opposed,s.Session.Snapshot.AssemblyConstraints[id].Alignment);Assert.Equal(Strings.AssemblyMateAxesOpposed,options.DirectionText);
        var turned=s.World(s.Second);Assert.True(Near(turned.Rotation.Rotate(z),z*-1),$"The axis points {turned.Rotation.Rotate(z)}.");
        // Still on one axis: the moving point lies on the line through the reference point along z.
        var point=turned.Apply(new Vector3d(2,1.5,0));Assert.True(Math.Abs(point.X-2)<1e-6&&Math.Abs(point.Y-1.5)<1e-6,$"{point}");
        Assert.Equal(AssemblyConstraintStatus.Satisfied,editor.Constraints.Single().State);
        await options.FlipCommand.ExecuteAsync(null);
        Assert.Equal(AssemblyMateAlignment.Aligned,s.Session.Snapshot.AssemblyConstraints[id].Alignment);Assert.True(Near(s.World(s.Second).Rotation.Rotate(z),z));
        // A relation that cannot be flipped is refused with the reason; an offset is only a plane mate's.
        var distance=AssemblyConstraintId.New();
        await s.Session.ExecuteAsync(AssemblyConstraintCommands.AddPair(distance,"Gap",AssemblyConstraintKind.Distance,s.First,s.Second,default,default,3));
        var refused=await Assert.ThrowsAsync<CadValidationException>(()=>s.Session.ExecuteAsync(AssemblyConstraintCommands.Flip(distance)));
        Assert.Equal("Commands.AssemblyMateCannotFlip",Key(refused));
        refused=await Assert.ThrowsAsync<CadValidationException>(()=>s.Session.ExecuteAsync(AssemblyConstraintCommands.SetOffset(id,2)));
        Assert.Equal("Commands.AssemblyOffsetPlaneMate",Key(refused));
        // A distance relation shows its distance (not a flip) when selected.
        editor.SelectMate(distance);Assert.False(options.CanFlip);Assert.True(options.ShowsDistance);Assert.Equal(3,options.DistanceMm);
        Assert.Equal(Strings.AssemblyMateDistanceHint,options.DistanceHint);
    }

    /// <summary>A2: the distance and the flip are saved, declared for older readers, and a file written before them reads as before.</summary>
    [Fact]
    public async Task TheDistanceAndTheFlipAreSavedAndOlderFilesReadAsBefore()
    {
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        await using var s=new Scene();await s.Initialize();var mate=await s.Mate();
        // A mate without a distance or a flip is written as before: no new capability, the older version.
        var plain=files.PathFor("plain.cadoryx");await s.Session.SaveAsync(storage,plain);
        var manifest=Manifest(plain);
        Assert.DoesNotContain(ExtendedModelingCapability.MateOptions,manifest.RequiredCapabilities);Assert.NotEqual(ExtendedModelingCapability.MateOptionsVersion,manifest.ApplicationVersion);
        // A file of an older version had no distance and no flip in its relations: the record was two values shorter.
        RewriteSection(plain,"document",bytes=>Shorter(bytes));
        using(var old=await storage.LoadAsync(plain,s.Assets))
        {
            var read=old.Snapshot.AssemblyConstraints[mate.Id];Assert.Equal(0,read.OffsetMm);Assert.Equal(AssemblyMateAlignment.Either,read.Alignment);
            Assert.Equal(AssemblyConstraintStatus.Satisfied,read.Evaluate(old.Snapshot).Status);
        }

        s.Document.AssemblyConstraints.Options.DistanceMm=1.25;await s.Document.AssemblyConstraints.Options.ApplyDistanceCommand.ExecuteAsync(null);
        await s.Document.AssemblyConstraints.Options.FlipCommand.ExecuteAsync(null);
        var path=files.PathFor("options.cadoryx");await s.Session.SaveAsync(storage,path);
        manifest=Manifest(path);
        Assert.Contains(ExtendedModelingCapability.MateOptions,manifest.RequiredCapabilities);Assert.Equal(ExtendedModelingCapability.MateOptionsVersion,manifest.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(path,s.Assets))
        {
            var read=loaded.Snapshot.AssemblyConstraints[mate.Id];Assert.Equal(1.25,read.OffsetMm);Assert.Equal(AssemblyMateAlignment.Aligned,read.Alignment);
            Assert.Equal(AssemblyConstraintStatus.Satisfied,read.Evaluate(loaded.Snapshot).Status);
        }
        // What the file holds and what it declares must agree: either one alone is refused.
        RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.MateOptions)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,s.Assets));
        var declared=files.PathFor("declared.cadoryx");File.Copy(plain,declared);
        RewriteManifest(declared,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add(ExtendedModelingCapability.MateOptions)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(declared,s.Assets));
    }
    /// <summary>The document section with each assembly relation written as an older version wrote it: without its last two values.</summary>
    private static byte[] Shorter(byte[] bytes)
    {
        var document=(object?[])MessagePackSerializer.Deserialize<object>(bytes,MessagePackSerializerOptions.Standard)!;
        var relations=(object?[])document[18]!;
        Assert.NotEmpty(relations);
        for(int i=0;i<relations.Length;i++){var relation=(object?[])relations[i]!;Assert.Equal(22,relation.Length);relations[i]=relation[..20];}
        return MessagePackSerializer.Serialize<object>(document,MessagePackSerializerOptions.Standard);
    }

    /// <summary>
    /// A3: the mates are rows of the model tree under the assembly they belong to, folded until opened; a row selects its mate, shows its
    /// state when it is not met, and is flipped, suppressed, restored, renamed and deleted from its menu.
    /// </summary>
    [Fact]
    public async Task TheMatesAreRowsOfTheModelTreeUnderTheirAssembly()
    {
        await using var s=new Scene();await s.Initialize();var editor=s.Document.AssemblyConstraints;
        var tree=new ModelTreeToolboxViewModel(new Icons());
        try
        {
            tree.Bind(s.Document);
            // Without a mate there is no "Mates" row.
            Assert.DoesNotContain(tree.Items,r=>r.IsMateGroup);
            var mate=await s.Mate();
            var group=Assert.Single(tree.Items,r=>r.IsMateGroup);
            Assert.Equal(Strings.AssemblyMatesGroup,group.Name);Assert.Equal("Magnet",group.Icon);Assert.True(group.MateOwner!.Slots.IsEmpty);
            Assert.False(group.IsExpanded);group.IsExpanded=true;
            var row=Assert.Single(group.Children);
            Assert.Equal(mate.Id,row.Mate);Assert.Equal(mate.Name,row.Name);Assert.False(row.IsMateFailing);Assert.Equal("Magnet",row.Icon);
            Assert.Contains(AssemblyConstraintsViewModel.RelationName(AssemblyConstraintKind.PlanarMate),row.Kind);
            Assert.False(ModelTreeToolboxViewModel.IsInstanceRow(row));Assert.False(ModelTreeToolboxViewModel.IsInstanceRow(group));
            // Selecting the group selects nothing; selecting the row selects the mate and shows its options.
            editor.SelectMate(null);tree.Select(group);Assert.Null(editor.SelectedConstraint);
            tree.Select(row);Assert.Equal(mate.Id,editor.SelectedConstraint?.Id);Assert.True(editor.Options.IsVisible);
            // The group stays open when the document changes.
            Assert.True(tree.CanFlipMate(row));await tree.FlipMateAsync(row);
            Assert.Equal(AssemblyMateAlignment.Aligned,s.Session.Snapshot.AssemblyConstraints[mate.Id].Alignment);
            group=Assert.Single(tree.Items,r=>r.IsMateGroup);Assert.True(group.IsExpanded);row=Assert.Single(group.Children);

            // Renamed from the tree (F2), as a body is.
            Assert.True(tree.CanRename(row));Assert.True(tree.BeginRename(row));Assert.Equal(mate.Name,row.EditName);
            row.EditName="Base contact";await tree.CommitRenameAsync(row);
            Assert.Equal("Base contact",s.Session.Snapshot.AssemblyConstraints[mate.Id].Name);Assert.Equal(Strings.AssemblyRenameMateStep,s.Session.UndoNames[0]);
            row=Assert.Single(Assert.Single(tree.Items,r=>r.IsMateGroup).Children);Assert.Equal("Base contact",row.Name);

            // Suppressed: the mate no longer holds, and its row is shown suppressed; the part can be moved away.
            await tree.SetMateSuppressionAsync(row,true);
            Assert.False(s.Session.Snapshot.AssemblyConstraints[mate.Id].IsEnabled);
            row=Assert.Single(Assert.Single(tree.Items,r=>r.IsMateGroup).Children);Assert.True(row.IsSuppressed);Assert.False(row.IsMateFailing);
            await s.Session.ExecuteAsync(DocumentEdits.MoveOccurrence(s.Second,RigidTransform3d.Translate(20,0,0)));
            // Restored: solved again in the same step, the part is back against the other.
            await tree.SetMateSuppressionAsync(row,false);
            Assert.True(s.Session.Snapshot.AssemblyConstraints[mate.Id].IsEnabled);Assert.Equal(Strings.AssemblyRestoreMate,s.Session.UndoNames[0]);
            Assert.Equal(AssemblyConstraintStatus.Satisfied,editor.Constraints.Single().State);
            row=Assert.Single(Assert.Single(tree.Items,r=>r.IsMateGroup).Children);Assert.False(row.IsSuppressed);

            // A mate that is not met shows it: the state after its name and a warning icon.
            await s.Session.ExecuteAsync(DocumentEdits.MoveOccurrence(s.Second,RigidTransform3d.Translate(30,0,0)));
            row=Assert.Single(Assert.Single(tree.Items,r=>r.IsMateGroup).Children);
            Assert.True(row.IsMateFailing);Assert.Equal("AlertCircleOutline",row.Icon);
            Assert.Equal("Base contact · "+AssemblyConstraintsViewModel.StatusName(AssemblyConstraintStatus.Unsatisfied),row.Name);
            // Renaming it starts from its name, not from the name with its state.
            Assert.True(tree.BeginRename(row));Assert.Equal("Base contact",row.EditName);tree.CancelRename(row);

            // Deleted from the tree (Del); one undo brings it back.
            Assert.True(tree.CanDelete(row));Assert.True(await tree.DeleteAsync(row));
            Assert.Empty(s.Session.Snapshot.AssemblyConstraints);Assert.DoesNotContain(tree.Items,r=>r.IsMateGroup);
            await s.Session.UndoAsync();Assert.Single(tree.Items,r=>r.IsMateGroup);
        }
        finally{tree.Bind(null);}
    }

    /// <summary>A3: a mate between two parts inside a subassembly is listed under that subassembly, not at the top.</summary>
    [Fact]
    public void AMateBelongsToTheInnermostAssemblyHoldingBothParts()
    {
        var document=DocumentId.New();var a=ComponentSlotId.New();var b=ComponentSlotId.New();var c=ComponentSlotId.New();var part=DefinitionId.New();
        AssemblyConstraint Between(OccurrencePath first,OccurrencePath second)=>new(AssemblyConstraintId.New(),"M",AssemblyConstraintKind.Coincident,first,part,second,part);
        Assert.Equal([a],ModelTreeToolboxViewModel.MateOwner(Between(new(document,[a,b]),new(document,[a,c]))).Slots.ToArray());
        Assert.Empty(ModelTreeToolboxViewModel.MateOwner(Between(new(document,[a]),new(document,[b]))).Slots.ToArray());
        Assert.Empty(ModelTreeToolboxViewModel.MateOwner(Between(new(document,[a,b]),new(document,[c]))).Slots.ToArray());
        // A subassembly mated to a part inside it: the mate belongs to the assembly that holds the subassembly.
        Assert.Empty(ModelTreeToolboxViewModel.MateOwner(Between(new(document,[a]),new(document,[a,b]))).Slots.ToArray());
        var fixedOne=new AssemblyConstraint(AssemblyConstraintId.New(),"F",AssemblyConstraintKind.Fixed,new(document,[a,b]),part,FixedWorld:RigidTransform3d.Identity);
        Assert.Equal([a],ModelTreeToolboxViewModel.MateOwner(fixedOne).Slots.ToArray());
    }

    /// <summary>
    /// A1: Insert component is one button; what to insert is chosen in the panel, and each click in the view places one more, on the
    /// clicked face or, beside the model, on the work plane. Each placement is one step; Esc ends; a mate or a tool ends it too.
    /// </summary>
    [Fact]
    public async Task InsertComponentPlacesTheChosenPartWhereTheViewIsClicked()
    {
        await using var s=new Scene();await s.Initialize();var insertion=s.Document.ComponentInsertion;
        var properties=new PropertiesToolboxViewModel(new Icons());properties.Bind(s.Document);
        try
        {
            var asked=new List<TopologyKind?>();s.Document.ModelPickRequested+=(_,kind)=>asked.Add(kind);
            s.Document.Selection.SelectOccurrence(s.First);Assert.True(properties.ShowsSelection);
            insertion.StartCommand.Execute(null);
            Assert.True(insertion.IsActive);Assert.True(s.Document.IsInsertingComponent);Assert.True(properties.IsInsertingComponent);
            // The panel shows what to insert instead of the selection, and the view waits for a click on a face.
            Assert.False(properties.ShowsSelection);Assert.Same(insertion,properties.ComponentInsertion);
            Assert.True(s.Document.IsModelPickPending);Assert.Equal(TopologyKind.Face,asked.Last());Assert.Equal(insertion.PickHint,s.Document.ToolStatus);
            Assert.Equal(insertion.PickHint,s.Document.ToolPrompt);
            // A part instance was selected: the component goes into the top assembly.
            Assert.Equal(string.Format(Strings.InsertComponentIntoFormat,Strings.InsertComponentTopAssembly),insertion.TargetText);
            var choice=Assert.Single(insertion.Choices);Assert.Equal(s.Part,choice.Id);Assert.Same(choice,insertion.SelectedChoice);Assert.Null(choice.SourcePath);
            var partName=s.Session.Snapshot.Definitions[s.Part].Name;Assert.Equal(partName+" · "+Strings.Part,choice.Text);
            Assert.True(insertion.StartCommand.CanExecute(null));

            // A click on the top of the first box: one more box, its origin where the face was clicked, with the assembly's axes.
            var on=new Vector3d(1,1,2);
            s.Document.ReceiveModelPick(new(s.First,s.Body,s.Faces[(0,0,1)],s.Fingerprint,on,on));
            await Until(()=>s.Session.Snapshot.EnumerateOccurrences().Count()==3&&s.Document.IsModelPickPending,()=>insertion.Status);
            var placed=s.Session.Snapshot.EnumerateOccurrences().Single(o=>!o.Path.Equals(s.First)&&!o.Path.Equals(s.Second));
            Assert.True(Near(placed.WorldTransform.Translation,on));Assert.True(Near(placed.WorldTransform.Rotation.Rotate(new Vector3d(1,0,0)),new Vector3d(1,0,0)));
            Assert.Equal(s.Part,OccurrencePlacement.Resolve(s.Session.Snapshot,placed.Path).Slot.DefinitionId);
            Assert.Equal(Strings.InsertComponentStep,s.Session.UndoNames[0]);Assert.Equal(1,insertion.Placed);
            // What the click did stays in the status bar while the next one is awaited (2026-12-16: the words of the next pick covered it at once).
            Assert.Equal(string.Format(Strings.InsertComponentPlacedFormat,partName),insertion.Status);
            Assert.Equal(insertion.Status,s.Document.ToolStatus);Assert.Equal(insertion.Status,s.Document.ToolPrompt);
            // A click beside the model: the view gives the point of the work plane under it.
            insertion.PlaceAt(new Vector3d(-20,5,0));
            await Until(()=>s.Session.Snapshot.EnumerateOccurrences().Count()==4&&s.Document.IsModelPickPending,()=>insertion.Status);
            Assert.Contains(s.Session.Snapshot.EnumerateOccurrences(),o=>Near(o.WorldTransform.Translation,new Vector3d(-20,5,0)));
            Assert.Equal(2,insertion.Placed);Assert.Equal(insertion.Status,s.Document.ToolPrompt);
            // Each placement is its own step.
            await s.Session.UndoAsync();Assert.Equal(3,s.Session.Snapshot.EnumerateOccurrences().Count());
            await s.Session.RedoAsync();Assert.Equal(4,s.Session.Snapshot.EnumerateOccurrences().Count());

            // Esc ends it: nothing waits, and the panel shows the selection again.
            s.Document.CancelModelPick();await insertion.Running;
            Assert.False(insertion.IsActive);Assert.False(s.Document.IsInsertingComponent);Assert.False(s.Document.IsModelPickPending);Assert.True(properties.ShowsSelection);
            // What it asked for goes with it (2026-12-16).
            Assert.Null(s.Document.ToolPrompt);Assert.Equal(Strings.ToolStatusHint,s.Document.ToolStatus);

            // The mate ends it; a tool ends it; a click on a face after that places nothing.
            insertion.StartCommand.Execute(null);Assert.True(insertion.IsActive);
            // The last choice is kept for the next time.
            Assert.Equal(s.Part,insertion.SelectedChoice?.Id);
            s.Document.AssemblyConstraints.StartMateCommand.Execute(null);await insertion.Running;
            Assert.False(insertion.IsActive);Assert.True(s.Document.AssemblyConstraints.IsMating);s.Document.AssemblyConstraints.CancelPick();
            insertion.StartCommand.Execute(null);Assert.True(insertion.IsActive);
            s.Document.StartTool("Box");await insertion.Running;Assert.False(insertion.IsActive);Assert.False(s.Document.IsModelPickPending);
            s.Document.CancelModeling();
            Assert.Equal(4,s.Session.Snapshot.EnumerateOccurrences().Count());

            // An editor that holds the document refuses it.
            int refused=0;s.Document.EditRefused+=(_,_)=>refused++;s.Document.IsLockedByEditor=true;
            insertion.StartCommand.Execute(null);Assert.False(insertion.IsActive);Assert.Equal(1,refused);s.Document.IsLockedByEditor=false;
        }
        finally{properties.Bind(null);}
    }

    /// <summary>
    /// 2026-12-16: why a click placed nothing stays in the status bar while the next one is awaited, until something is chosen or placed; what
    /// is said goes with the command.
    /// </summary>
    [Fact]
    public async Task WhyAClickInsertedNothingStaysWhileTheNextOneIsAwaited()
    {
        await using var s=new Scene();await s.Initialize();var insertion=s.Document.ComponentInsertion;
        int Count()=>s.Session.Snapshot.EnumerateOccurrences().Count();
        Task Told(string text)=>Until(()=>insertion.Status==text&&s.Document.IsModelPickPending,()=>insertion.Status+" / "+s.Document.ToolStatus);
        insertion.StartCommand.Execute(null);var part=insertion.SelectedChoice!;

        // Nothing is chosen; once something is, the click's own words are back.
        insertion.SelectedChoice=null;insertion.PlaceAt(new(-20,5,0));await Told(Strings.InsertComponentChooseFirst);
        Assert.Equal(Strings.InsertComponentChooseFirst,s.Document.ToolStatus);Assert.Equal(Strings.InsertComponentChooseFirst,s.Document.ToolPrompt);
        insertion.SelectedChoice=part;
        Assert.Equal("",insertion.Status);Assert.Equal(insertion.PickHint,s.Document.ToolStatus);Assert.Equal(insertion.PickHint,s.Document.ToolPrompt);

        // Refused: the top assembly cannot go into itself.
        insertion.SelectedChoice=new(s.Session.Snapshot.RootAssemblyId,"Top","Top");
        insertion.PlaceAt(new(-20,5,0));
        string refused=CadMessageText.Of(CadMessage.Failure("Ui.ComponentCannotGoInto","{0} cannot go into {1}: an assembly cannot hold itself.","Top",Strings.InsertComponentTopAssembly));
        await Told(refused);
        Assert.Equal(refused,s.Document.ToolStatus);Assert.Equal(refused,s.Document.ToolPrompt);Assert.Equal(2,Count());Assert.Equal(0,insertion.Placed);

        // Placed: that is said instead, and nothing is left of it after Esc.
        insertion.SelectedChoice=part;insertion.PlaceAt(new(-20,5,0));
        await Told(string.Format(Strings.InsertComponentPlacedFormat,part.Name));
        Assert.Equal(insertion.Status,s.Document.ToolStatus);Assert.Equal(3,Count());
        s.Document.CancelModelPick();await insertion.Running;
        Assert.Null(s.Document.ToolPrompt);Assert.Equal(Strings.ToolStatusHint,s.Document.ToolStatus);
    }

    /// <summary>A1: an assembly instance selected when the command starts is where the components go; an assembly is never put into itself.</summary>
    [Fact]
    public async Task InsertComponentGoesIntoTheSelectedAssembly()
    {
        await using var s=new Scene();await s.Initialize();var snapshot=s.Session.Snapshot;
        // A subassembly that holds one more box, placed at (0, 10, 0).
        var sub=DefinitionId.New();var subSlot=ComponentSlotId.New();
        await s.Session.ExecuteAsync(new EditDocumentCommand("Subassembly",d=>
        {
            var root=(AssemblyDefinition)d.Definitions[d.RootAssemblyId];
            var assembly=new AssemblyDefinition(sub,"Fixture",[new ComponentSlot(ComponentSlotId.New(),s.Part,"Inner box",RigidTransform3d.Identity)]);
            return d with{Definitions=d.Definitions.Add(sub,assembly).SetItem(root.Id,root with{Children=root.Children.Add(new ComponentSlot(subSlot,sub,"Fixture 1",RigidTransform3d.Translate(0,10,0)))})};
        }));
        var subPath=new OccurrencePath(s.Session.Snapshot.Id,[subSlot]);
        s.Document.Selection.SelectOccurrence(subPath);
        var insertion=s.Document.ComponentInsertion;insertion.StartCommand.Execute(null);
        Assert.Equal(string.Format(Strings.InsertComponentIntoFormat,"Fixture 1"),insertion.TargetText);
        // The subassembly cannot go into itself: it is not offered.
        Assert.DoesNotContain(insertion.Choices,c=>c.Id==sub);Assert.Contains(insertion.Choices,c=>c.Id==s.Part);
        Assert.False(AssemblyComponentCommands.CanGoInto(s.Session.Snapshot,sub,subPath));
        Assert.False(AssemblyComponentCommands.CanGoInto(s.Session.Snapshot,s.Session.Snapshot.RootAssemblyId,new(s.Session.Snapshot.Id,[])));
        insertion.PlaceAt(new Vector3d(5,12,0));
        await Until(()=>((AssemblyDefinition)s.Session.Snapshot.Definitions[sub]).Children.Length==2&&s.Document.IsModelPickPending,()=>insertion.Status);
        // In the subassembly's own coordinates: (5, 2, 0); in the world where it was clicked.
        var slot=((AssemblyDefinition)s.Session.Snapshot.Definitions[sub]).Children[1];
        Assert.True(Near(slot.LocalTransform.Translation,new Vector3d(5,2,0)),$"{slot.LocalTransform.Translation}");
        s.Document.CancelModelPick();await insertion.Running;
        // Into the top assembly, the subassembly itself is offered.
        s.Document.Selection.SelectOccurrence(null);insertion.StartCommand.Execute(null);
        Assert.Contains(insertion.Choices,c=>c.Id==sub&&c.Text=="Fixture · "+Strings.Assembly);
        Assert.Equal(s.Part,insertion.Choices[0].Id);
        s.Document.CancelModelPick();await insertion.Running;
    }

    /// <summary>
    /// 2026-12-09, follow-up of A1: what is chosen follows the pointer before the click places it, standing where the click would place
    /// it (the view gives the point of the face under the pointer, or of the work plane beside the model); an assembly shows each of its
    /// bodies where it is in it; the click places the component where the preview stood; Esc takes the preview away and leaves the
    /// document as it was.
    /// </summary>
    [Fact]
    public async Task TheChosenComponentFollowsThePointerAndEscLeavesNothing()
    {
        await using var s=new Scene();await s.Initialize();var insertion=s.Document.ComponentInsertion;
        Assert.Empty(insertion.PreviewItems);insertion.Hover(new(1,2,3));Assert.Null(insertion.PreviewPlacement);
        var kept=s.Session.Snapshot;
        insertion.StartCommand.Execute(null);
        var item=Assert.Single(insertion.PreviewItems);
        Assert.Equal(s.Body,item.BodyId);Assert.Equal(RigidTransform3d.Identity,item.WorldTransform);Assert.Equal(s.Session.Snapshot.Bodies[s.Body].Geometry,item.Geometry);
        Assert.Null(insertion.PreviewPlacement);
        // Over the first box's top, off the model and off the plane, beside the model.
        insertion.Hover(new(1,1,2));Assert.Equal(RigidTransform3d.Translate(1,1,2),insertion.PreviewPlacement);
        insertion.Hover(null);Assert.Null(insertion.PreviewPlacement);
        insertion.Hover(new(-20,5,0));Assert.Equal(RigidTransform3d.Translate(-20,5,0),insertion.PreviewPlacement);
        // Esc: the preview goes and nothing is left.
        s.Document.CancelModelPick();await insertion.Running;
        Assert.Empty(insertion.PreviewItems);Assert.Null(insertion.PreviewPlacement);Assert.Same(kept,s.Session.Snapshot);

        // The click places it where the preview stood; the preview stays for the next one.
        insertion.StartCommand.Execute(null);insertion.Hover(new(-20,5,0));
        insertion.PlaceAt(new(-20,5,0));
        await Until(()=>s.Session.Snapshot.EnumerateOccurrences().Count()==3&&s.Document.IsModelPickPending,()=>insertion.Status);
        var placed=s.Session.Snapshot.EnumerateOccurrences().Single(o=>!o.Path.Equals(s.First)&&!o.Path.Equals(s.Second)).WorldTransform;
        Assert.True(Near(placed.Translation,insertion.PreviewPlacement!.Value.Translation));
        Assert.True(Near(placed.Rotation.Rotate(new Vector3d(1,0,0)),insertion.PreviewPlacement.Value.Rotation.Rotate(new Vector3d(1,0,0))));
        Assert.Single(insertion.PreviewItems);
        s.Document.CancelModelPick();await insertion.Running;

        // An assembly of two boxes, the second 5 mm along Y in it: both are shown, each where it is in the assembly.
        var sub=DefinitionId.New();
        await s.Session.ExecuteAsync(new EditDocumentCommand("Subassembly",d=>d with{Definitions=d.Definitions.Add(sub,new AssemblyDefinition(sub,"Pair",
            [new ComponentSlot(ComponentSlotId.New(),s.Part,"One",RigidTransform3d.Identity),new ComponentSlot(ComponentSlotId.New(),s.Part,"Two",RigidTransform3d.Translate(0,5,0))]))}));
        insertion.StartCommand.Execute(null);insertion.SelectedChoice=insertion.Choices.Single(c=>c.Id==sub);
        Assert.Equal([RigidTransform3d.Identity,RigidTransform3d.Translate(0,5,0)],insertion.PreviewItems.Select(i=>i.WorldTransform));
        s.Document.CancelModelPick();await insertion.Running;Assert.Empty(insertion.PreviewItems);
    }
}
