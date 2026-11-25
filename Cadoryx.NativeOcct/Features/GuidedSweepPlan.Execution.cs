using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct.Features;

public sealed partial class GuidedSweepPlan
{
    public AuthoringDiagnostics Preflight()
    {
        using var result = Execute(0, 2);
        return result.Diagnostics;
    }

    public AuthoringResult Simulate(int count = 5) => Execute(1, count);
    public AuthoringResult Build() => Execute(2, 2);

    private AuthoringResult Execute(int operation, int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (count is < 2 or > 256) throw new ArgumentOutOfRangeException(nameof(count));
        Require(Options.Contact != GuidedSweepContact.ContactOnBorder || sections.Length == 1,
            "Border contact computes one automatic scale law and requires exactly one section.");
        using var graph = AuthoringInputCopy.Create(inputs.Inputs, InputCopy.TargetDomainId);
        using var spine = TopoDSFunctions.Wire(graph.Inputs[0]);
        ValidateSections(graph, spine);
        using var result = new NativeAuthoringResultBuilder(graph);
        result.ContinuityLimit = Options.Frame == GuidedSweepFrame.AuxiliarySpine && Options.Contact != GuidedSweepContact.None ? 0 : null;
        try
        {
            using var builder = new BRepOffsetAPI_MakePipeShell(spine);
            builder.SetIsBuildHistory(true);
            ConfigureFrame(builder, spine, graph);
            builder.SetTolerance(Options.Tolerance3d, Options.ToleranceBoundary, Options.ToleranceAngular);
            builder.SetMaxDegree(Options.MaximumDegree);
            builder.SetMaxSegments(Options.MaximumSegments);
            builder.SetForceApproxC1(Options.ForceApproximationC1);
            builder.SetTransitionMode((BRepBuilderAPI_TransitionMode)Options.Transition);
            using var law = ScaleLaw?.BuildNative();
            if (law is not null)
            {
                Require(law.LowerBound > 0, "A swept scale law requires a strictly positive control-hull bound.");
                law.RequireContinuous(Options.Tolerance3d);
            }
            foreach (var section in sections)
            {
                var profile = graph.Inputs[section.ProfileInputIndex];
                if (section.SpineVertexInputIndex is { } locationIndex)
                {
                    using var location = TopoDSFunctions.Vertex(graph.Inputs[locationIndex]);
                    if (law is null) builder.Add(profile, location, section.WithContact, section.WithCorrection);
                    else builder.SetLaw(profile, law.Function, location, section.WithContact, section.WithCorrection);
                }
                else if (law is null) builder.Add(profile, section.WithContact, section.WithCorrection);
                else builder.SetLaw(profile, law.Function, section.WithContact, section.WithCorrection);
            }
            result.Ready = builder.IsReady();
            result.AlgorithmStatus = (int)builder.GetStatus();
            if (!result.Ready) result.Message = "OCCT pipe-shell builder is not ready.";
            else if (operation == 0)
                result.Message = "Section/frame/attachment checks passed; IsReady is not a build-success guarantee.";
            else if (operation == 1)
            {
                using var simulated = new NCollection_List_TopoDS_Shape();
                builder.Simulate(count, simulated);
                for (int index = 1; index <= simulated.Size(); ++index)
                {
                    using var section = simulated.Value(index);
                    result.Add(section, AuthoringHistoryKind.SimulatedSection);
                }
                result.Done = simulated.Size() == count;
                result.AlgorithmStatus = (int)builder.GetStatus();
                result.Message = "OCCT equally spaced simulated sections; no arbitrary-station guarantee.";
            }
            else BuildResult(builder, result);
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
        {
            result.Done = false;
            result.ClearShape();
            result.Message = error.Message;
        }
        return result.Publish(Id);
    }

    private void BuildResult(BRepOffsetAPI_MakePipeShell builder, NativeAuthoringResultBuilder result)
    {
        builder.Build();
        result.AlgorithmStatus = (int)builder.GetStatus();
        result.Done = builder.IsDone();
        if (!result.Done)
        {
            result.Message = "OCCT guided sweep did not complete.";
            return;
        }
        using var shell = builder.Shape();
        result.SetShape(shell);
        double error = builder.ErrorOnSurface();
        result.ApproximationError = double.IsFinite(error) && error >= 0 ? error : null;
        using var first = builder.FirstShape();
        using var last = builder.LastShape();
        result.Add(first, AuthoringHistoryKind.FirstSection);
        result.Add(last, AuthoringHistoryKind.LastSection);
        result.CaptureHistory(builder);
        if (Options.SolidPolicy != SweepSolidPolicy.Shell && !builder.MakeSolid())
        {
            result.Message = "Solidification failed; a shell is retained only under the explicit allow-shell policy.";
            if (Options.SolidPolicy == SweepSolidPolicy.RequireSolid)
            {
                result.ClearShape();
                result.Done = false;
            }
            return;
        }
        using var built = builder.Shape();
        result.SetShape(built);
        result.Message = "Guided sweep completed; validity and approximation error are reported separately.";
    }

    private void ValidateSections(AuthoringInputCopy graph, TopoDS_Wire spine)
    {
        using var ordered = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using (var explorer = new BRepTools_WireExplorer(spine))
        {
            for (; explorer.More(); explorer.Next())
            {
                using var vertex = explorer.CurrentVertex();
                ordered.Add(vertex);
            }
        }
        using var start = new TopoDS_Vertex();
        using var end = new TopoDS_Vertex();
        TopExp.Vertices(spine, start, end);
        if (!end.IsNull()) ordered.Add(end);
        int previousLocation = 0;
        bool? closure = null;
        for (int index = 0; index < sections.Length; ++index)
        {
            var section = sections[index];
            var profile = graph.Inputs[section.ProfileInputIndex];
            var kind = profile.ShapeType();
            if (Options.Contact == GuidedSweepContact.ContactOnBorder)
            {
                Require(kind == TopAbs_ShapeEnum.TopAbs_WIRE, "Border contact requires a planar wire section.");
                using var wire = TopoDSFunctions.Wire(profile);
                using var plane = new BRepBuilderAPI_MakeFace(wire, true);
                Require(plane.IsDone(), "Border contact requires a nondegenerate planar section.");
                using var face = plane.Face();
                using var surface = BRep_Tool.Surface(face);
                Require(!face.IsNull() && !surface.IsNull(), "Border contact requires a nondegenerate planar section.");
            }
            Require(kind == TopAbs_ShapeEnum.TopAbs_WIRE ||
                ((index == 0 || index == sections.Length - 1) && kind == TopAbs_ShapeEnum.TopAbs_VERTEX),
                "Sections must be wires, with optional punctual endpoints.");
            if (kind == TopAbs_ShapeEnum.TopAbs_WIRE)
            {
                bool closed = BRep_Tool.IsClosed(profile);
                closure ??= closed;
                Require(closure == closed, "Sweep section closure must agree.");
            }
            if (section.SpineVertexInputIndex is not { } locationIndex) continue;
            var location = graph.Inputs[locationIndex];
            Require(location.ShapeType() == TopAbs_ShapeEnum.TopAbs_VERTEX, "An attachment must be a vertex.");
            int position = ordered.FindIndex(location);
            Require(position > 0 && position > previousLocation,
                "Attachments must be actual spine vertices in strictly increasing traversal order.");
            previousLocation = position;
        }
    }

    private void ConfigureFrame(BRepOffsetAPI_MakePipeShell builder, TopoDS_Wire spine, AuthoringInputCopy graph)
    {
        switch (Options.Frame)
        {
            case GuidedSweepFrame.CorrectedFrenet: builder.SetMode(false); break;
            case GuidedSweepFrame.Frenet: builder.SetMode(true); break;
            case GuidedSweepFrame.FixedFrame:
            {
                using var origin = new gp_Pnt(Options.FrameOrigin.X, Options.FrameOrigin.Y, Options.FrameOrigin.Z);
                using var direction = new gp_Dir(Options.FrameDirection.X, Options.FrameDirection.Y, Options.FrameDirection.Z);
                using var xDirection = new gp_Dir(Options.FrameXDirection.X, Options.FrameXDirection.Y, Options.FrameXDirection.Z);
                using var axis = new gp_Ax2(origin, direction, xDirection);
                builder.SetMode(axis);
                break;
            }
            case GuidedSweepFrame.FixedBinormal:
            {
                using var binormal = new gp_Dir(Options.FrameDirection.X, Options.FrameDirection.Y, Options.FrameDirection.Z);
                using var vector = new gp_Vec(binormal);
                using var edges = new TopExp_Explorer(spine, TopAbs_ShapeEnum.TopAbs_EDGE);
                for (; edges.More(); edges.Next())
                {
                    using var current = edges.Current();
                    using var edge = TopoDSFunctions.Edge(current);
                    using var curve = Handle_BRepAdaptor_Curve.Create(edge);
                    for (int index = 0; index <= 16; ++index)
                    {
                        using var point = new gp_Pnt();
                        using var tangent = new gp_Vec();
                        curve.D1(curve.FirstParameter() + (curve.LastParameter() - curve.FirstParameter()) * index / 16, point, tangent);
                        Require(tangent.SquareMagnitude() > 1e-24, "Fixed binormal is degenerate with a sampled spine tangent.");
                        using var normalized = tangent.Normalized();
                        using var cross = vector.Crossed(normalized);
                        Require(cross.SquareMagnitude() > 1e-20, "Fixed binormal is degenerate with a sampled spine tangent.");
                    }
                }
                builder.SetMode(binormal);
                break;
            }
            case GuidedSweepFrame.Discrete: builder.SetDiscreteMode(); break;
            case GuidedSweepFrame.SupportSurface:
            {
                var support = graph.Inputs[secondaryIndex];
                using var edges = new TopExp_Explorer(spine, TopAbs_ShapeEnum.TopAbs_EDGE);
                for (; edges.More(); edges.Next())
                {
                    using var current = edges.Current();
                    using var edge = TopoDSFunctions.Edge(current);
                    bool supported = AddParameterCurve(edge, support);
                    using var faces = new TopExp_Explorer(support, TopAbs_ShapeEnum.TopAbs_FACE);
                    for (; !supported && faces.More(); faces.Next())
                    {
                        using var currentFace = faces.Current();
                        using var face = TopoDSFunctions.Face(currentFace);
                        double first = 0, last = 0;
                        using var pcurve = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);
                        if (pcurve.IsNull()) continue;
                        supported = true;
                        break;
                    }
                    Require(supported, "Every spine edge must have a pcurve on an explicitly supplied support face.");
                }
                Require(builder.SetMode(support), "Support framing was rejected by OCCT.");
                break;
            }
            case GuidedSweepFrame.AuxiliarySpine:
            {
                using var auxiliary = TopoDSFunctions.Wire(graph.Inputs[secondaryIndex]);
                builder.SetMode(auxiliary, Options.CurvilinearEquivalence, (BRepFill_TypeOfContact)Options.Contact);
                break;
            }
        }
    }

    /// <summary>
    /// The parameter curve of an edge that lies on the one support face without being part of it. The copied input graph keeps parameter curves only for
    /// edges of its faces, so it is computed here; it has to follow the edge at equal parameters.
    /// </summary>
    private static bool AddParameterCurve(TopoDS_Edge edge, TopoDS_Shape support)
    {
        if (support.ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE) return false;
        using var face = TopoDSFunctions.Face(support);
        double first = 0, last = 0;
        using (var present = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last))
            if (!present.IsNull()) return true;
        using var curve = BRep_Tool.Curve(edge, ref first, ref last);
        using var surface = BRep_Tool.Surface(face);
        double tolerance = 1e-9;
        using var flat = GeomProjLib.Curve2d(curve, first, last, surface, ref tolerance);
        if (flat.IsNull()) return false;
        for (int index = 0; index <= 64; ++index)
        {
            double parameter = first + (last - first) * index / 64;
            using var uv = flat.Value(parameter);
            using var on = surface.Value(uv.X(), uv.Y());
            using var at = curve.Value(parameter);
            if (on.Distance(at) > 1e-7) return false;
        }
        using var builder = new BRep_Builder();
        builder.UpdateEdge(edge, flat, face, 1e-7);
        return true;
    }
}
