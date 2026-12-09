using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Db;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// The groove of a 60° external thread (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2): the basic profile of ISO 68-1 and
/// ASME B1.1 for a shaft of the thread's major diameter, swept along an exact helix lifted on a cylinder as the internal tool
/// (<see cref="NativeMetricThreadTool"/>) is. The groove reaches from the basic minor diameter, where its root flat is P/4 wide, to just
/// outside the shaft, where the crest left between two turns is P/8 wide; no tolerance class is implied.
/// </summary>
internal static class NativeExternalThreadTool
{
    public const string Profile="iso-basic-60-external-v1";
    public readonly record struct Proof(double MajorRadius,double RootRadius,double Pitch,double Length,double SweepError,double MaximumTopologyTolerance);

    /// <summary>The caller owns the returned local-Z cutter, clipped exactly to [0,length].</summary>
    public static Shape Build(double majorDiameter,double pitch,int hand,double length,out Proof proof,CancellationToken token=default)
    {
        proof=default;
        if(!double.IsFinite(majorDiameter)||!double.IsFinite(pitch)||!double.IsFinite(length)||majorDiameter<=0||pitch<=0||hand is not (1 or -1)||
            length<pitch||length/pitch>NativeMetricThreadTool.MaximumTurns)
            throw new CadMessage("Kernel.ThreadExternalDimensionsInvalid","Modeled external threads require finite positive dimensions, one to 64 pitches of length and an explicit hand.")
                .On(new InvalidOperationException("Modeled external threads require finite positive dimensions, one to 64 pitches of length and an explicit hand."));
        double major=majorDiameter/2,root=major-5*Math.Sqrt(3)*pitch/16,outer=major+.02*pitch;
        double halfRoot=pitch/8,halfOuter=halfRoot+(outer-root)/Math.Sqrt(3);
        if(root<=0||halfOuter>=.5*pitch)
            throw new CadMessage("Kernel.ThreadExternalProfileUnsupported","The shaft is too small for the bounded basic thread profile.")
                .On(new InvalidOperationException("The shaft is too small for the bounded basic thread profile."));
        token.ThrowIfCancellationRequested();
        double radius=(root+outer)/2,span=length+2*pitch;
        using var support=SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,SketchPlane.XY,
            new(0,Math.Tau,-pitch,length+pitch),radius:radius,tolerance:1e-7);
        // One spine edge per turn (a last part shorter than a quarter turn joins the turn before), so every swept face is one turn long:
        // the self-interference analysis of one face of many turns, whose neighbouring turns are only 0.1 P apart outside the shaft,
        // ran for many minutes at eight turns (2026-12-09), while faces of a turn each are analysed in seconds.
        var cuts=new List<double>{0};
        for(int k=1;k*pitch<span-.25*pitch;k++)cuts.Add(k*pitch);
        cuts.Add(span);
        var edges=new List<Shape>(cuts.Count-1);
        using var spine=LiftTurns();
        Shape LiftTurns()
        {
            try
            {
                for(int k=1;k<cuts.Count;k++)
                {
                    var uv=SketchCurve2d.Segment(new(hand*Math.Tau*cuts[k-1]/pitch,cuts[k-1]-pitch),new(hand*Math.Tau*cuts[k]/pitch,cuts[k]-pitch));
                    edges.Add(SurfaceModeling.LiftCurve(support,uv,build3d:true,tolerance:1e-7));
                }
                return SurfaceModeling.CreateWire(support,edges,1e-7);
            }
            finally{foreach(var edge in edges)edge.Dispose();}
        }
        using var sectionMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
        foreach(var point in new ModelPoint[]
        {
            new(root,0,-pitch-halfRoot),new(outer,0,-pitch-halfOuter),
            new(outer,0,-pitch+halfOuter),new(root,0,-pitch+halfRoot)
        })
        {
            using var nativePoint=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);
            sectionMaker.Add(nativePoint);
        }
        sectionMaker.Close();using var section=sectionMaker.Wire();
        using var plan=GuidedSweepPlan.Create(spine,[new(section)],new(){Frame=GuidedSweepFrame.Frenet,
            SolidPolicy=SweepSolidPolicy.RequireSolid,Tolerance3d=NativeMetricThreadTool.Tolerance,ToleranceBoundary=NativeMetricThreadTool.Tolerance,
            ToleranceAngular=NativeMetricThreadTool.Tolerance,MaximumSegments=512,MaximumDegree=14});
        token.ThrowIfCancellationRequested();
        using var sweep=plan.Build();
        if(sweep.Diagnostics.ApproximationError is not {} error||!double.IsFinite(error)||error>NativeMetricThreadTool.Tolerance)
            throw new CadMessage("Kernel.ThreadSweepNoApproximationEvidence","Native thread sweep has no acceptable approximation-error evidence.")
                .On(new InvalidOperationException("Native thread sweep has no acceptable approximation-error evidence."));
        var swept=sweep.RequireShape();
        if(!swept.IsValid||swept.GetTopologySummary().UniqueCounts.SolidCount!=1)
            throw new CadMessage("Kernel.ThreadSweepNotOneSolid","Native thread sweep must be one valid solid.").On(new InvalidOperationException("Native thread sweep must be one valid solid."));
        token.ThrowIfCancellationRequested();
        using var envelopeMaker=new global::OCCT.BRepPrimAPI_MakeCylinder(outer+.1*pitch,length);
        using var envelope=envelopeMaker.Shape();
        using var clipped=NativeFeatureModeling.Boolean(FeatureBooleanOperation.Common,[swept],[envelope],new(){NonDestructive=true,RunParallel=false});
        var tool=clipped.RequireShape();var topology=tool.GetTopologySummary();
        double maximum=Math.Max(topology.VertexTolerance.Maximum,Math.Max(topology.EdgeTolerance.Maximum,topology.FaceTolerance.Maximum));
        if(!topology.IsValid||topology.UniqueCounts.SolidCount!=1||!double.IsFinite(maximum)||maximum>1e-5)
            throw new CadMessage("Kernel.ThreadCutterInvalid","Clipped thread cutter failed solid validity or its 1e-5 mm topology tolerance limit.")
                .On(new InvalidOperationException("Clipped thread cutter failed solid validity or its 1e-5 mm topology tolerance limit."));
        token.ThrowIfCancellationRequested();
        if(!tool.GetSelfInterferenceReport().IsClear)
            throw new CadMessage("Kernel.ThreadCutterSelfInterference","Clipped thread cutter has self-interference or unresolved native analysis faults.")
                .On(new InvalidOperationException("Clipped thread cutter has self-interference or unresolved native analysis faults."));
        token.ThrowIfCancellationRequested();
        proof=new(major,root,pitch,length,error,maximum);
        using var snapshot=TopologySnapshot.Create(tool);
        return snapshot.CopyShape();
    }

    /// <summary>The material the groove takes from a shaft of exactly the major diameter over the full length, by the screw-coordinate integral.</summary>
    public static double RemovedVolume(double majorDiameter,double pitch,double length)
    {
        double major=majorDiameter/2,root=major-5*Math.Sqrt(3)*pitch/16;
        double integral=(pitch/8-root/Math.Sqrt(3))*(major*major-root*root)+2/(3*Math.Sqrt(3))*(major*major*major-root*root*root);
        return Math.Tau*length/pitch*integral;
    }
}
