using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.History;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Whole-body features of other CAD applications: move/copy, scale and split. Each is a history feature on the body's
/// part; move, scale and split consume the body (it comes back if the feature is deleted or suppressed), copy keeps it.
/// </summary>
public static class BodyEditCommands
{
    // Menu labels end with an ellipsis; the history and undo names do not.
    private static string Text(string key,string fallback)=>(Strings.ResourceManager.GetString(key,Strings.Culture)??fallback).TrimEnd('…');

    /// <summary>Moves (or copies) a body by a rigid transform in its part's coordinates.</summary>
    public static ICadDocumentCommand Move(BodyId body,RigidTransform3d delta,bool copy)=>
        new BodyFeatureCommand(copy?Text("CopyBody","Copy body"):Text("MoveBody","Move body"),body,!copy,
            b=>[new TransformRecipe(b.Geometry,delta)],copy?b=>string.Format(Text("CopyNameFormat","{0} (copy)"),b.Name):null);
    /// <summary>Scales a body uniformly about a point of its part.</summary>
    public static ICadDocumentCommand Scale(BodyId body,double factor,Vector3d center)=>
        new BodyFeatureCommand(Text("ScaleBody","Scale body"),body,true,b=>[new ScaleRecipe(b.Geometry,factor,center)],null);
    /// <summary>Drafts the side faces of an extruded body from its sketch plane.</summary>
    public static ICadDocumentCommand SideDraft(BodyId body,RigidTransform3d neutralPlane,double angleRadians,ImmutableArray<DraftStep>? steps=null,bool continuous=false)=>
        new BodyFeatureCommand(Text("DraftExtrusion","Draft"),body,true,b=>[new SideDraftRecipe(b.Geometry,neutralPlane,angleRadians){Steps=steps??[],Continuous=continuous}],null);
    /// <summary>Opens the ends of an extruded body and keeps walls of the thickness.</summary>
    public static ICadDocumentCommand ThinWall(BodyId body,RigidTransform3d plane,double thickness)=>
        new BodyFeatureCommand(Text("ThinWallFeature","Thin wall"),body,true,b=>[new ThinWallRecipe(b.Geometry,plane,thickness)],null);
    /// <summary>Thickens a surface body into a solid.</summary>
    public static ICadDocumentCommand Thicken(BodyId body,double thickness)=>
        new BodyFeatureCommand(Text("ThickenBody","Thicken"),body,true,b=>[new ThickenRecipe(b.Geometry,thickness)],null);
    /// <summary>Copies of a body along the drawn curves of <paramref name="sketch"/> (curve-driven pattern).</summary>
    public static ICadDocumentCommand CurvePattern(BodyId body,SketchId sketch,int count,bool alignToCurve,bool fuse)=>
        new BodyFeatureCommand(Text("CurvePattern","Curve pattern"),body,true,_=>[],null,
            withDocument:(b,doc)=>[new CurvePatternRecipe(b.Geometry,Path(doc,b,sketch,false,nearBody:true),count,alignToCurve,fuse)]);
    /// <summary>A rib from the drawn lines of <paramref name="sketch"/>, filled out to the body and united with it.</summary>
    public static ICadDocumentCommand Rib(BodyId body,SketchId sketch,double thickness,bool flip)=>
        new BodyFeatureCommand(Text("Rib","Rib"),body,true,_=>[],null,
            withDocument:(b,doc)=>[new RibRecipe(b.Geometry,Path(doc,b,sketch,true),thickness,flip)]);
    // A curve pattern runs from the end of the curve nearest the body, so the copies march away from it.
    private static SweepPath Path(DocumentSnapshot doc,CadBody body,SketchId sketch,bool linesOnly,bool nearBody=false)=>
        SketchPath(doc,body.PartId,sketch,linesOnly,nearBody?(body.Geometry.Bounds.Min+body.Geometry.Bounds.Max)*0.5:(Vector3d?)null);
    /// <summary>The drawn curves (or lines) of <paramref name="sketch"/> in <paramref name="part"/>, end to end, as a feature path.</summary>
    public static SweepPath SketchPath(DocumentSnapshot doc,DefinitionId part,SketchId sketch,bool linesOnly,Vector3d? startNear=null)
    {
        if(!doc.Sketches.TryGetValue(sketch,out var drawn)||drawn.PartId!=part)
            throw new CadValidationException(Text("PathSketchInPart","Choose a sketch of the same part."));
        Point2d? near=startNear is {} point?ToSketch(drawn.Plane.Inverse().Apply(point)):null;
        return SketchPaths.Chain(drawn,linesOnly,near).Resolve(doc,part);
        static Point2d ToSketch(Vector3d p)=>new(p.X,p.Y);
    }
    /// <summary>
    /// Changes the parameters of an existing body feature in place. A split's two sides share their plane: changing one
    /// changes both, in one undoable step.
    /// </summary>
    public static ICadDocumentCommand EditFeature(DocumentSnapshot doc,FeatureId id,GeometryRecipe updated)
    {
        var feature=doc.Features.TryGetValue(id,out var found)?found:throw CadMessage.Failure("Commands.FeatureLongerExists","Feature no longer exists.");
        if(feature.Recipe is SplitRecipe old&&updated is SplitRecipe split&&doc.Features.Values.FirstOrDefault(other=>other.Id!=id&&
            other.Recipe is SplitRecipe {} side&&side.Plane==old.Plane&&side.KeepPositive!=old.KeepPositive&&other.Inputs.SequenceEqual(feature.Inputs)) is {} sibling)
            return new ChainedCommand(new RecomputeCommand(id,split),(_,after)=>
                new RecomputeCommand(sibling.Id,((SplitRecipe)after.Features[sibling.Id].Recipe) with{Plane=split.Plane}));
        return new RecomputeCommand(id,updated);
    }
    /// <summary>Splits a body by a plane into two bodies, one for each side.</summary>
    public static ICadDocumentCommand Split(BodyId body,RigidTransform3d plane)=>
        new BodyFeatureCommand(Text("SplitBody","Split body"),body,true,
            b=>[new SplitRecipe(b.Geometry,plane,true),new SplitRecipe(b.Geometry,plane,false)],null,
            Text("SplitPlaneMisses","The plane does not cut this body: one side would be empty."));
}

/// <summary>Adds one or more features made from a body, consuming it like a boolean when <paramref name="consume"/>.</summary>
internal sealed class BodyFeatureCommand(string name,BodyId bodyId,bool consume,Func<CadBody,GeometryRecipe[]> recipes,Func<CadBody,string>? naming,
    string? emptyMessage=null,Func<CadBody,DocumentSnapshot,GeometryRecipe[]>? withDocument=null) : ICadDocumentCommand
{
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        var doc=context.Snapshot;
        if(!doc.Bodies.TryGetValue(bodyId,out var body))throw CadMessage.Failure("Commands.BodyLongerExists","Body no longer exists.");
        if(doc.Layers[body.LayerId].IsLocked)throw new CadValidationException(Strings.LayerLocked);
        if(doc.ExternalParts.ContainsKey(body.PartId))throw CadMessage.Failure("Commands.DetachExternalPartEditing","Detach the external part before editing its geometry.");
        if(body.Producer is {} producer&&doc.Features[producer].IsStale)throw CadMessage.Failure("Commands.StaleFeatureExplicitlyReselected","A stale feature must be explicitly reselected before modeling.");
        var made=withDocument?.Invoke(body,doc)??recipes(body);foreach(var recipe in made)recipe.Validate();
        var results=new List<IDisposable>();
        try
        {
            var part=(PartDefinition)doc.Definitions[body.PartId];
            if(consume&&body.Producer is {} source)
                doc=doc with{Features=doc.Features.SetItem(source,doc.Features[source] with{OutputMetadata=BodyOutputMetadata.FromBody(body)})};
            var bodies=consume?doc.Bodies.Remove(bodyId):doc.Bodies;var partBodies=consume?part.Bodies.Remove(bodyId):part.Bodies;
            var features=doc.Features;var partFeatures=part.Features;
            for(int i=0;i<made.Length;i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result=await context.Kernel.EvaluateForDocumentAsync(made[i],context.Assets,cancellationToken).ConfigureAwait(false);results.Add(result);
                if(emptyMessage is not null&&result.Geometry.Kind==BodyKind.Empty)throw new CadValidationException(emptyMessage);
                var id=BodyId.New();var fid=FeatureId.New();
                var label=naming?.Invoke(body)??(made.Length>1?$"{body.Name} {i+1}":body.Name);
                var b=new CadBody(id,part.Id,label,result.Geometry,fid,body.LayerId,body.Appearance,body.IsVisible,body.MaterialId);
                var feature=new FeatureDefinition(fid,part.Id,made.Length>1?$"{name} {i+1}":name,made[i],
                    consume&&body.Producer is {} input?[input]:ImmutableArray<FeatureId>.Empty,id,result.Geometry,OutputMetadata:BodyOutputMetadata.FromBody(b));
                feature=feature with{TopologyHistory=TopologyHistory.For(result.TopologyHistory,feature.Inputs)};
                bodies=bodies.Add(id,b);partBodies=partBodies.Add(id);features=features.Add(fid,feature);partFeatures=partFeatures.Add(fid);
            }
            doc=doc with{Bodies=bodies,Features=features,Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=partBodies,Features=partFeatures})};
            return new PreparedDocumentEdit(doc.WithNewState(),results);
        }
        catch{foreach(var r in results)r.Dispose();throw;}
    }
}

/// <summary>
/// A sketch feature (extrude, revolve ...) that adds to or cuts from an existing body, as the boss/cut variants of other
/// CAD applications: the feature is created, then united with or subtracted from the target, as one undoable step.
/// </summary>
public sealed class SketchFeatureBooleanCommand(ICadDocumentCommand create,BooleanOperation operation,BodyId target) : ICadDocumentCommand
{
    public string Name=>create.Name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        if(operation==BooleanOperation.Common)throw CadMessage.Failure("Commands.ChooseAddOrCut","Choose add or cut.");
        if(!context.Snapshot.Bodies.ContainsKey(target))throw CadMessage.Failure("Commands.SelectBodyAddCut","Select the body to add to or cut from.");
        var created=await create.PrepareAsync(context,cancellationToken).ConfigureAwait(false);
        try
        {
            var tool=created.Snapshot.Bodies.Keys.Except(context.Snapshot.Bodies.Keys).Single();
            if(created.Snapshot.Bodies[tool].PartId!=created.Snapshot.Bodies[target].PartId)
                throw CadMessage.Failure("Commands.SketchFeatureTargetBody","The sketch feature and the target body must be in the same part.");
            var combined=await new BooleanCommand(operation,[target,tool]).PrepareAsync(context with{Snapshot=created.Snapshot},cancellationToken).ConfigureAwait(false);
            return PreparedDocumentEdit.Combine(combined.Snapshot,[created,combined]);
        }
        catch{created.Dispose();throw;}
    }
}

/// <summary>
/// A command followed by one made from its result (for example an extrusion and then its draft), as one undoable step.
/// <paramref name="then"/> gets the snapshot before and after the first command and returns the second.
/// </summary>
public sealed class ChainedCommand(ICadDocumentCommand first,Func<DocumentSnapshot,DocumentSnapshot,ICadDocumentCommand> then) : ICadDocumentCommand
{
    public string Name=>first.Name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        var done=await first.PrepareAsync(context,cancellationToken).ConfigureAwait(false);
        try
        {
            var next=await then(context.Snapshot,done.Snapshot).PrepareAsync(context with{Snapshot=done.Snapshot},cancellationToken).ConfigureAwait(false);
            return PreparedDocumentEdit.Combine(next.Snapshot,[done,next]);
        }
        catch{done.Dispose();throw;}
    }
    /// <summary>The one body <paramref name="after"/> has that <paramref name="before"/> did not.</summary>
    public static BodyId NewBody(DocumentSnapshot before,DocumentSnapshot after)=>after.Bodies.Keys.Except(before.Bodies.Keys).Single();
}
