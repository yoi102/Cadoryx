using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Threads on a cylindrical face (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2). The face is found again on every evaluation as a
/// complete cylinder of the thread's diameter on the recipe's axis that covers the thread's length (the manufacturing cylinder inspection
/// proves it whole, with two round ends); a symbolic thread leaves the body as it is, a modeled one cuts the 60° basic groove along an exact
/// helix, proved by the volume it removed. No topology history is composed (HISTORY.UNSUPPORTED).
/// </summary>
public sealed partial class OcctGeometryKernel : IThreadFaceReader
{
    public Task<ThreadFace> ReadThreadFaceAsync(GeometryAssetRef geometry,int fullTopologyIndex,string fingerprint,Vector3d localClick,
        IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();geometry.Validate();localClick.Validate();
        using var shape=OcctGeometryBridge.ReadShape(geometry,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count||
            map.Topology[fullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
            throw CadMessage.Failure("Kernel.ThreadPickedFaceChanged","The picked face changed; pick it again.");
        var face=ThreadCylinder(shape,fullTopologyIndex,token)??
            throw CadMessage.Failure("Kernel.ThreadFaceNotCompleteCylinder","Pick a complete cylindrical face (a shaft or a hole) with a round edge at each end.");
        var start=ThreadPoint(face.Origin);var direction=ThreadPoint(face.Direction).Normalized();
        // The thread starts from the end nearer the click.
        if((localClick-start).Dot(direction)>face.Length/2){start+=direction*face.Length;direction*=-1;}
        return new ThreadFace(start,direction,face.Diameter,face.Length,!face.Internal);
    },token);

    private GeometryResult EvaluateThreadFeature(ThreadFeatureRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        bool modeled=recipe.Thread.Representation==ThreadHoleRepresentation.Modeled;
        if(modeled&&threadExecutor is {} executor)return executor.EvaluateAsync(recipe,assets,token).GetAwaiter().GetResult();
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        if(source.GetTopologySummary().UniqueCounts.SolidCount!=1)throw CadMessage.Failure("Kernel.ThreadNeedsOneSolid","A thread is put on exactly one solid.");
        RequireThreadFace(source,recipe,token);
        if(!modeled)
        {
            using var copy=OcctGeometryBridge.StoreShape(source,assets);
            return new(copy.Geometry,GeometryAssetLease.Acquire(copy.Geometry,assets),[new("THREAD.SYMBOLIC",
                "A symbolic thread leaves the body unchanged; it is drawn over the face and listed. No topology map is composed; select final topology explicitly.")]);
        }
        var size=recipe.Size;double length=recipe.Thread.DepthMm;int hand=recipe.Thread.Hand==ThreadHand.Right?1:-1;
        if(length<size.PitchMm||length/size.PitchMm>NativeMetricThreadTool.MaximumTurns)
            throw CadMessage.Failure("Kernel.ThreadEnvelopePitchRange","Modeled thread axial envelope must span one to 64 pitches. Use symbolic intent for a longer or shorter hole.");
        Shape nativeTool;
        try
        {
            ThreadNativeStarted?.Invoke();
            nativeTool=recipe.External?NativeExternalThreadTool.Build(size.MajorMm,size.PitchMm,hand,length,out _,token):
                NativeMetricThreadTool.Build(size.MajorMm,recipe.DiameterMm,size.PitchMm,hand,length,out _,token);
        }
        catch(InvalidOperationException error){throw (error.Data[CadMessage.DataKey] as CadMessage)?.Failure()??new CadValidationException(error.Message);}
        // No more can be taken than the whole groove beside a complete face of the thread's diameter (for a shaft, of its major diameter).
        double bound=recipe.External?NativeExternalThreadTool.RemovedVolume(size.MajorMm,size.PitchMm,length):
            NativeMetricThreadTool.RemovedVolume(size.MajorMm,recipe.DiameterMm,size.PitchMm,length);
        double removed=0,expected=0;bool invalid=false;
        using(nativeTool)
        // Measured in the thread's own frame, as the modeled thread holes are (far world coordinates cancel badly).
        using(var measurementFrame=OcctGeometryBridge.ToNative(recipe.Frame.Inverse()))
        using(var localSource=source.Transformed(measurementFrame))
        {
            double before=Math.Abs(localSource.InspectAdaptiveVolumeProperties(1e-11).Properties.Mass);
            foreach(double degrees in ThreadStartAngles)
            {
                token.ThrowIfCancellationRequested();
                var start=recipe.Frame*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,degrees*Math.PI/180));
                using var transform=OcctGeometryBridge.ToNative(start);using var located=nativeTool.Transformed(transform);
                using var overlap=NativeFeatureModeling.Boolean(FeatureBooleanOperation.Common,[source],[located],new(){NonDestructive=true,RunParallel=false});
                if(!overlap.Diagnostics.Succeeded||overlap.Shape is null)continue;
                using(var localOverlap=overlap.Shape.Transformed(measurementFrame))expected=Math.Abs(localOverlap.InspectAdaptiveVolumeProperties(1e-11).Properties.Mass);
                if(expected<=1e-9||expected>bound+Math.Max(1e-3,bound*1e-5)){removed=0;continue;}
                using var cut=NativeFeatureModeling.Boolean(FeatureBooleanOperation.Cut,[source],[located],new(){NonDestructive=true,RunParallel=false});
                if(!cut.Diagnostics.Succeeded||cut.Shape is not {} result)continue;
                double after;
                using(var localResult=result.Transformed(measurementFrame))after=Math.Abs(localResult.InspectAdaptiveVolumeProperties(1e-11).Properties.Mass);
                removed=before-after;
                if(removed<=1e-9||Math.Abs(removed-expected)>Math.Max(1e-3,expected*1e-5)){invalid=false;continue;}
                if(result.GetTopologySummary().UniqueCounts.SolidCount!=1||!result.GetValidationReport(geometryChecks:true,exact:true).IsValid||
                    !result.GetSelfInterferenceReport().IsClear){invalid=true;continue;}
                using var stored=OcctGeometryBridge.StoreShape(result,assets);
                return new(stored.Geometry with{VolumeMm3=after},GeometryAssetLease.Acquire(stored.Geometry,assets),[new("HISTORY.UNSUPPORTED",
                    "A modeled thread is cut as one exact solid. No original-to-final topology map is composed; select final topology explicitly.")]);
            }
        }
        if(invalid)throw CadMessage.Failure("Kernel.ThreadTargetVerificationFailed","The modeled thread target failed solid or self-interference verification.");
        throw CadMessage.Failure("Kernel.ThreadRemovalVolumeDiffers",$"Modeled thread removal {removed:R} mm³ differs from the independent exact cutter intersection {expected:R} mm³.",removed,expected);
    }

    /// <summary>
    /// The angles, in degrees about the thread's axis, the cutter is tried at in turn; the angle a thread starts at is not part of its design.
    /// OCCT's Boolean has misjudged the cutter at some angles (2026-12-09: an M10x1.25 thread through the whole of a plain 8.75 mm hole
    /// 10 mm deep found no overlap at 0 and 0.1 rad and took in the whole cutter at 1 rad, and was right at 2 and -1 rad), so the first
    /// angle whose cut removes what the independent intersection holds, within the whole groove, and leaves one valid solid is kept. The
    /// same angles in the same order give the same solid on every replay.
    /// </summary>
    private static readonly double[] ThreadStartAngles=[0,120,240,60,180,300];

    private void ConfirmModeledThreadFeature(ThreadFeatureRecipe recipe,GeometryAssetRef result,IAssetStore assets,CancellationToken token)
    {
        using var actual=EvaluateThreadFeature(recipe,assets,token);
        using var generated=OcctGeometryBridge.ReadShape(actual.Geometry,assets);
        using var stored=OcctGeometryBridge.ReadShape(result,assets);
        if(!BrepDirectionRoundtrip.Matches(CanonicalBrep(generated),CanonicalBrep(stored)))
            throw CadMessage.Failure("Kernel.ModeledThreadBRepDiffersFromReplay","Stored modeled thread BRep differs from complete native author replay. No sampled or nearest-topology match is accepted.");
    }

    /// <summary>Refuses unless a complete cylinder of the thread's diameter, on its axis and on its side, covers the thread's length.</summary>
    private static void RequireThreadFace(Shape shape,ThreadFeatureRecipe recipe,CancellationToken token)
    {
        var origin=recipe.Frame.Translation;var axis=recipe.Frame.Rotation.Rotate(Vector3d.UnitZ);double length=recipe.Thread.DepthMm;
        using var map=TopologySnapshot.Create(shape);int budget=0;
        foreach(var item in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
        {
            token.ThrowIfCancellationRequested();
            using(var face=map.CopySubshape(item.Selection))
            {
                var type=face.GetFaceSurfaceSnapshot().SurfaceType;
                if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
                {
                    using var native=global::OCCT.TopoDSFunctions.Face(face);using var adaptor=global::OCCT.Handle_BRepAdaptor_Surface.Create(native,true);
                    using var cylinder=adaptor.Cylinder();
                    if(Math.Abs(2*cylinder.Radius()-recipe.DiameterMm)>ThreadFeatureRecipe.DiameterTolerance)continue;
                }
                else if(type!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion)continue;
            }
            if(++budget>500)break;
            if(ThreadCylinder(shape,item.Selection.Index,token) is not {} c||c.Internal==recipe.External||
                Math.Abs(c.Diameter-recipe.DiameterMm)>ThreadFeatureRecipe.DiameterTolerance)continue;
            var direction=ThreadPoint(c.Direction).Normalized();var start=ThreadPoint(c.Origin);
            if(Math.Abs(Math.Abs(direction.Dot(axis))-1)>1e-9||(start-origin).Cross(axis).Length>1e-6)continue;
            double t0=(start-origin).Dot(axis),t1=t0+c.Length*direction.Dot(axis);
            if(Math.Min(t0,t1)<=1e-6&&Math.Max(t0,t1)>=length-1e-6)return;
        }
        throw CadMessage.Failure("Kernel.ThreadFaceGone",
            $"No complete cylindrical face of ⌀{recipe.DiameterMm:0.###} mm on the thread's axis covers its {length:0.###} mm; pick the face again or shorten the thread.",
            recipe.DiameterMm.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture),length.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture));
    }
    private static NativeHoleInspector.CylinderEvidence? ThreadCylinder(Shape shape,int index,CancellationToken token)
    {
        try{return NativeHoleInspector.InspectCylinder(shape,index,token);}
        catch(InvalidOperationException){return null;}
    }
    private static Vector3d ThreadPoint(NativeHoleInspector.Point p)=>new(p.X,p.Y,p.Z);
}
