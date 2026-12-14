using System.Collections.Immutable;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Sketching;

namespace Cadoryx.Commands.History;

/// <summary>
/// Unambiguous topological persistence bridge for parametric rebuilds (Checkpoint F).
/// Invoked when <see cref="DocumentCommandContext.AutoRematchTopology"/> is enabled or via <see cref="RepairStaleTopologyCommand"/>.
/// Whenever any reference is deleted, split, or ambiguous, returns null so callers honestly freeze <c>IsStale = true</c>.
/// </summary>
internal static class TopologyRematchHelper
{
    public static async Task<ContourLocalRecipe?> RematchContourAsync(
        DocumentCommandContext context, DocumentSnapshot doc, ContourLocalRecipe recipe, CancellationToken token, FeatureId? overrideSourceFeature = null)
    {
        if (context.Kernel is not ITopologyRematcher rematcher || context.Kernel is not IContourLocalResolver contourResolver)
            return null;
        if (recipe.Programs.IsDefaultOrEmpty) return null;
        var sourceFeatureId = overrideSourceFeature ?? recipe.Programs[0].Seed.FeatureId;
        if (!doc.Features.TryGetValue(sourceFeatureId, out var upstream) || upstream.IsStale || upstream.IsSuppressed)
            return null;
        var oldSource = recipe.Source;
        var newSource = upstream.Result;
        if (oldSource == newSource && sourceFeatureId == recipe.Programs[0].Seed.FeatureId) return recipe;

        var updatedPrograms = ImmutableArray.CreateBuilder<ContourLocalProgram>(recipe.Programs.Length);
        var usedEdges = new HashSet<int>();
        foreach (var program in recipe.Programs)
        {
            var newSeed = await rematcher.RematchAsync(doc.Id, sourceFeatureId, oldSource, newSource, program.Seed, context.Assets, token).ConfigureAwait(false);
            if (newSeed is null) return null;
            ExactTopologySelection? newSupport = null;
            if (program.SupportFace is { } oldSupport)
            {
                newSupport = await rematcher.RematchAsync(doc.Id, sourceFeatureId, oldSource, newSource, oldSupport, context.Assets, token).ConfigureAwait(false);
                if (newSupport is null) return null;
            }
            ContourChainEvidence newChain;
            try
            {
                newChain = await contourResolver.DiscoverContourAsync(doc, newSeed, recipe.Operation, newSupport, context.Assets, token).ConfigureAwait(false);
            }
            catch (CadValidationException) { return null; }
            if (newChain.Members.Any(m => !usedEdges.Add(m.EdgeIndex))) return null;
            updatedPrograms.Add(program with { Seed = newSeed, Chain = newChain, SupportFace = newSupport });
        }
        var updated = recipe with { Source = newSource, Programs = updatedPrograms.ToImmutable() };
        try { updated.Validate(); return updated; }
        catch (CadValidationException) { return null; }
    }

    public static async Task<GeometryRecipe?> RematchFaceFeatureAsync(
        DocumentCommandContext context, DocumentSnapshot doc, GeometryRecipe recipe, CancellationToken token, FeatureId? overrideSourceFeature = null)
    {
        if (context.Kernel is not ITopologyRematcher rematcher) return null;
        var oldFaces = FaceFeatureRecipes.Faces(recipe).ToArray();
        if (oldFaces.Length == 0) return null;
        var sourceFeatureId = overrideSourceFeature ?? oldFaces[0].FeatureId;
        if (!doc.Features.TryGetValue(sourceFeatureId, out var upstream) || upstream.IsStale || upstream.IsSuppressed)
            return null;
        var oldSource = FaceFeatureRecipes.Source(recipe);
        var newSource = upstream.Result;
        if (oldSource == newSource && sourceFeatureId == oldFaces[0].FeatureId) return recipe;

        async Task<ExactTopologySelection?> RematchOne(ExactTopologySelection sel) =>
            await rematcher.RematchAsync(doc.Id, sourceFeatureId, oldSource, newSource, sel, context.Assets, token).ConfigureAwait(false);

        async Task<ImmutableArray<ExactTopologySelection>?> RematchMany(ImmutableArray<ExactTopologySelection> list)
        {
            var b = ImmutableArray.CreateBuilder<ExactTopologySelection>(list.Length);
            foreach (var f in list)
            {
                var r = await RematchOne(f).ConfigureAwait(false);
                if (r is null) return null;
                b.Add(r);
            }
            return b.ToImmutable();
        }

        GeometryRecipe? updated = null;
        switch (recipe)
        {
            case ShellRecipe shell:
            {
                var closing = await RematchMany(shell.ClosingFaces).ConfigureAwait(false);
                if (closing is null) return null;
                var thicknesses = ImmutableArray.CreateBuilder<ShellFaceThickness>(shell.FaceThicknesses.Length);
                foreach (var t in shell.FaceThicknesses)
                {
                    var rf = await RematchOne(t.Face).ConfigureAwait(false);
                    if (rf is null) return null;
                    thicknesses.Add(t with { Face = rf });
                }
                updated = shell with { Source = newSource, ClosingFaces = closing.Value, FaceThicknesses = thicknesses.ToImmutable() };
                break;
            }
            case DraftRecipe draft:
            {
                var progs = ImmutableArray.CreateBuilder<DraftFaceProgram>(draft.Programs.Length);
                foreach (var p in draft.Programs)
                {
                    var rf = await RematchOne(p.Face).ConfigureAwait(false);
                    if (rf is null) return null;
                    progs.Add(p with { Face = rf });
                }
                updated = draft with { Source = newSource, Programs = progs.ToImmutable() };
                break;
            }
            case PlanarPushPullRecipe pushPull:
            {
                var rf = await RematchOne(pushPull.Face).ConfigureAwait(false);
                if (rf is null) return null;
                updated = pushPull with { Source = newSource, Face = rf };
                break;
            }
            case DefeatureRecipe defeature:
            {
                var faces = await RematchMany(defeature.Faces).ConfigureAwait(false);
                if (faces is null) return null;
                updated = defeature with { Source = newSource, Faces = faces.Value };
                break;
            }
            case FaceOffsetRecipe offset:
            {
                var faces = await RematchMany(offset.Faces).ConfigureAwait(false);
                if (faces is null) return null;
                updated = offset with { Source = newSource, Faces = faces.Value };
                break;
            }
            case FaceFilletRecipe faceFillet:
            {
                var first = await RematchMany(faceFillet.FirstFaces).ConfigureAwait(false);
                var second = await RematchMany(faceFillet.SecondFaces).ConfigureAwait(false);
                if (first is null || second is null) return null;
                updated = faceFillet with { Source = newSource, FirstFaces = first.Value, SecondFaces = second.Value };
                break;
            }
            case FullRoundFilletRecipe fullRound:
            {
                var first = await RematchMany(fullRound.FirstSide).ConfigureAwait(false);
                var centre = await RematchMany(fullRound.Centre).ConfigureAwait(false);
                var second = await RematchMany(fullRound.SecondSide).ConfigureAwait(false);
                if (first is null || centre is null || second is null) return null;
                updated = fullRound with { Source = newSource, FirstSide = first.Value, Centre = centre.Value, SecondSide = second.Value };
                break;
            }
        }
        if (updated is null) return null;
        try { updated.Validate(); return updated; }
        catch (CadValidationException) { return null; }
    }

    public static async Task<ExtrusionOptions?> RematchExtrusionOptionsAsync(
        DocumentCommandContext context, DocumentSnapshot doc, ExtrusionOptions options, CancellationToken token, FeatureId? supportTarget = null)
    {
        // supportTarget: the feature the starting support now lies on, the extrusion's input (another one when a feature was inserted before it).
        if (context.Kernel is not ITopologyRematcher rematcher) return null;
        var updated = options;
        if (options.LimitFace is { } lf && options.LimitGeometry is { } oldLimitGeom)
        {
            if (!doc.Features.TryGetValue(lf.FeatureId, out var target) || target.IsStale || target.IsSuppressed) return null;
            if (target.Result != oldLimitGeom)
            {
                var rf = await rematcher.RematchAsync(doc.Id, lf.FeatureId, oldLimitGeom, target.Result, lf, context.Assets, token).ConfigureAwait(false);
                if (rf is null) return null;
                updated = updated with { LimitFace = rf, LimitGeometry = target.Result };
            }
        }
        if (options.SupportFace is { } sf && options.Source is { } oldSource)
        {
            var supportId = supportTarget ?? sf.FeatureId;
            if (!doc.Features.TryGetValue(supportId, out var target) || target.IsStale || target.IsSuppressed) return null;
            if (target.Result != oldSource || supportId != sf.FeatureId)
            {
                var rf = await rematcher.RematchAsync(doc.Id, supportId, oldSource, target.Result, sf, context.Assets, token).ConfigureAwait(false);
                if (rf is null) return null;
                updated = updated with { SupportFace = rf, Source = target.Result };
            }
        }
        if (options.FromSurface is { } fromSurface)
        {
            if (!doc.Features.TryGetValue(fromSurface.Selection.FeatureId, out var target) || target.IsStale || target.IsSuppressed) return null;
            if (target.Result != fromSurface.Geometry)
            {
                var rf = await rematcher.RematchAsync(doc.Id, fromSurface.Selection.FeatureId, fromSurface.Geometry, target.Result, fromSurface.Selection, context.Assets, token).ConfigureAwait(false);
                if (rf is null) return null;
                updated = updated with { FromSurface = fromSurface with { Selection = rf, Geometry = target.Result } };
            }
        }
        return updated.HasCurrentFace(doc) ? updated : null;
    }

    public static async Task<(GeometryRecipe Recipe, FeatureTopologyBinding Binding)?> RematchHistoryLocalAsync(
        DocumentCommandContext context, DocumentSnapshot doc, FeatureDefinition feature, GeometryRecipe recipe, CancellationToken token)
    {
        if (context.Kernel is not ITopologyRematcher rematcher || feature.TopologyBinding is not { } binding) return null;
        // A semantic binding (Origin) is tracked by its own history query, which a geometric guess must not replace: it freezes as before.
        if (binding.Origin is not null || binding.ExactEdge is not { } oldEdge) return null;
        var targetFeatureId = feature.Inputs.Length == 1 ? feature.Inputs[0] : binding.TargetFeatureId;
        if (!doc.Features.TryGetValue(targetFeatureId, out var upstream) || upstream.IsStale || upstream.IsSuppressed) return null;
        GeometryAssetRef oldSource = recipe switch
        {
            HistoryFilletRecipe hf => hf.Source,
            HistoryChamferRecipe hc => hc.Source,
            _ => default!
        };
        if (oldSource is null || (oldSource == upstream.Result && targetFeatureId == binding.TargetFeatureId)) return null;
        var newEdge = await rematcher.RematchAsync(doc.Id, targetFeatureId, oldSource, upstream.Result, oldEdge, context.Assets, token).ConfigureAwait(false);
        if (newEdge is null) return null;
        ExactTopologySelection? newSupport = null;
        if (binding.SupportFace is { } oldSupport)
        {
            newSupport = await rematcher.RematchAsync(doc.Id, targetFeatureId, oldSource, upstream.Result, oldSupport, context.Assets, token).ConfigureAwait(false);
            if (newSupport is null) return null;
        }
        // A chamfer is defined on its support face: without one it cannot be rebuilt.
        if (recipe is HistoryChamferRecipe && newSupport is null) return null;
        var nextBinding = binding with
        {
            TargetFeatureId = targetFeatureId,
            TargetRevision = upstream.Result.Revision,
            TargetAsset = upstream.Result.AssetId,
            FullTopologyIndex = newEdge.FullTopologyIndex,
            AdapterVersion = newEdge.AdapterVersion,
            ExactEdge = newEdge,
            SupportFace = newSupport
        };
        try { nextBinding.Validate(doc.Id); }
        catch (CadValidationException) { return null; }
        GeometryRecipe nextRecipe = recipe switch
        {
            HistoryFilletRecipe hf => hf with { Source = upstream.Result, FullTopologyIndex = newEdge.FullTopologyIndex },
            HistoryChamferRecipe hc => hc with { Source = upstream.Result, FullTopologyIndex = newEdge.FullTopologyIndex, SupportFaceIndex = newSupport!.FullTopologyIndex },
            _ => recipe
        };
        return (nextRecipe, nextBinding);
    }

    /// <summary>Re-matches outdated ExactDatumGeometry references on Datum Planes, Axes and Points against updated upstream features.</summary>
    public static async Task<(DocumentSnapshot Doc, bool Changed)> RematchExactDatumsAsync(
        DocumentCommandContext context, DocumentSnapshot doc, CancellationToken token)
    {
        if (doc.Datums.IsEmpty || context.Kernel is not ITopologyRematcher rematcher || context.Kernel is not IDatumGeometryResolver resolver)
            return (doc, false);
        bool anyChanged = false;

        async Task<ExactDatumGeometry?> RematchGeom(ExactDatumGeometry? exact)
        {
            if (exact is null || exact.Reference) return exact;
            if (exact.Selection.DocumentId != doc.Id || !doc.Features.TryGetValue(exact.Selection.FeatureId, out var upstream)) return exact;
            if (upstream.IsStale || upstream.IsSuppressed || upstream.Result == exact.Source) return exact;
            var rematched = await rematcher.RematchAsync(doc.Id, upstream.Id, exact.Source, upstream.Result, exact.Selection, context.Assets, token).ConfigureAwait(false);
            if (rematched is null) return null;
            try
            {
                var resolved = await resolver.ResolveDatumGeometryAsync(doc, rematched, context.Assets, token).ConfigureAwait(false);
                if (resolved.Kind != exact.Kind) return null;
                anyChanged = true;
                return resolved;
            }
            catch (CadValidationException) { return null; }
        }

        var planes = doc.Datums.Planes;
        foreach (var plane in doc.Datums.Planes.Values)
        {
            var nextPrimary = plane.Primary;
            var nextSecondary = plane.Secondary;
            bool planeChanged = false;
            if (nextPrimary.Exact is { } primaryExact)
            {
                var updated = await RematchGeom(primaryExact).ConfigureAwait(false);
                if (updated is not null && updated != primaryExact)
                {
                    nextPrimary = nextPrimary with { Exact = updated };
                    planeChanged = true;
                }
            }
            if (nextSecondary?.Exact is { } secondaryExact)
            {
                var updated = await RematchGeom(secondaryExact).ConfigureAwait(false);
                if (updated is not null && updated != secondaryExact)
                {
                    nextSecondary = nextSecondary with { Exact = updated };
                    planeChanged = true;
                }
            }
            if (planeChanged)
                planes = planes.SetItem(plane.Id, plane with { Primary = nextPrimary, Secondary = nextSecondary, IsStale = false });
        }
        var axes = doc.Datums.Axes;
        foreach (var axis in doc.Datums.Axes.Values)
        {
            if (axis.Exact is null) continue;
            var updated = await RematchGeom(axis.Exact).ConfigureAwait(false);
            if (updated is not null && updated != axis.Exact)
                axes = axes.SetItem(axis.Id, axis with { Exact = updated, IsStale = false });
        }
        var points = doc.Datums.Points;
        foreach (var pt in doc.Datums.Points.Values)
        {
            if (pt.Exact is null) continue;
            var updated = await RematchGeom(pt.Exact).ConfigureAwait(false);
            if (updated is not null && updated != pt.Exact)
                points = points.SetItem(pt.Id, pt with { Exact = updated, IsStale = false });
        }
        if (!anyChanged) return (doc, false);
        return (doc with { Datums = doc.Datums with { Planes = planes, Axes = axes, Points = points } }, true);
    }

    /// <summary>Re-matches and re-projects outdated linked native projections in a sketch and re-solves its constraints.</summary>
    public static async Task<(DocumentSnapshot Doc, bool Updated)> RematchSketchProjectionsAsync(
        DocumentCommandContext context, DocumentSnapshot doc, SketchId sketchId, ISketchConstraintSolver? solver, CancellationToken token)
    {
        if (!doc.Sketches.TryGetValue(sketchId, out var sketch) || sketch.NativeProjections.IsEmpty)
            return (doc, false);
        if (context.Kernel is not ITopologyRematcher rematcher || context.Kernel is not ISketchEdgeProjector projector)
            return (doc, false);
        bool anyStale = sketch.NativeProjections.Any(p => !SketchNativeProjectionGeometry.IsCurrent(doc, sketch, p));
        if (!anyStale) return (doc, false);

        var nextSketch = sketch;
        var nextProjections = ImmutableArray.CreateBuilder<SketchNativeProjection>(sketch.NativeProjections.Length);
        foreach (var p in sketch.NativeProjections)
        {
            if (SketchNativeProjectionGeometry.IsCurrent(doc, nextSketch, p))
            {
                nextProjections.Add(p);
                continue;
            }
            if (!doc.Features.TryGetValue(p.Selection.FeatureId, out var upstream) || upstream.IsStale || upstream.IsSuppressed || upstream.PartId != sketch.PartId)
                return (doc, false);
            ExactTopologySelection? targetSel = p.Selection;
            if (upstream.Result != p.Source)
            {
                targetSel = await rematcher.RematchAsync(doc.Id, upstream.Id, p.Source, upstream.Result, p.Selection, context.Assets, token).ConfigureAwait(false);
                if (targetSel is null) return (doc, false);
            }
            ExactSketchEdgeProjection projected;
            try
            {
                projected = await projector.ProjectEdgeAsync(doc, sketch.PartId, targetSel, nextSketch.Plane, context.Assets, token).ConfigureAwait(false);
            }
            catch (CadValidationException) { return (doc, false); }

            // Update the projected entity and its FixPointConstraint anchors to match the newly projected curve.
            var curve = projected.Curve;
            if (nextSketch.Lines.FirstOrDefault(l => l.Id == p.TargetEntity) is { } line)
            {
                if (curve.Ellipse is not null || curve.Freeform is not null) return (doc, false);
                nextSketch = UpdateEndpoints(nextSketch, [line.Start, line.End], [curve.Start, curve.End], p.Anchors);
            }
            else if (nextSketch.Ellipses.FirstOrDefault(e => e.Id == p.TargetEntity) is { } ellipse)
            {
                if (curve.Ellipse is not { } eg) return (doc, false);
                nextSketch = nextSketch with { Ellipses = [.. nextSketch.Ellipses.Select(e => e.Id == ellipse.Id ? e with { Geometry = eg } : e)] };
                nextSketch = SketchFixedCurveEndpoints.Synchronize(nextSketch, p.TargetEntity);
            }
            else if (nextSketch.Freeforms.FirstOrDefault(f => f.Id == p.TargetEntity) is { } freeform)
            {
                if (curve.Freeform is not { } fg) return (doc, false);
                nextSketch = nextSketch with { Freeforms = [.. nextSketch.Freeforms.Select(f => f.Id == freeform.Id ? f with { Geometry = fg } : f)] };
                nextSketch = SketchFixedCurveEndpoints.Synchronize(nextSketch, p.TargetEntity);
            }
            else return (doc, false);

            nextProjections.Add(p with { Selection = projected.Selection, Source = projected.Source, TargetPlane = nextSketch.Plane });
        }
        nextSketch = nextSketch with { NativeProjections = nextProjections.ToImmutable() };
        solver ??= new ManagedSketchConstraintSolver(context.Kernel as IExactSketchExpressionRegions, context.Kernel as ISketchExpressionRegionVerifier);
        var report = await solver.SolveAsync(nextSketch, cancellationToken: token).ConfigureAwait(false);
        if (report.Status is not (SketchSolveStatus.FullyConstrained or SketchSolveStatus.UnderConstrained) || report.Solution is null)
            return (doc, false);
        var solved = SketchReferenceDimensions.Measure(report.Solution) with { Revision = Guid.NewGuid() };
        try { solved.Validate(); }
        catch (CadValidationException) { return (doc, false); }
        return (doc with { Sketches = doc.Sketches.SetItem(solved.Id, solved) }, true);
    }

    private static CadSketch UpdateEndpoints(CadSketch sketch, SketchEntityId[] pointIds, Point2d[] positions, ImmutableArray<SketchConstraintId> anchors)
    {
        var pts = sketch.Points;
        var constraints = sketch.Constraints;
        for (int i = 0; i < pointIds.Length && i < positions.Length; i++)
        {
            var pid = pointIds[i]; var pos = positions[i];
            pts = [.. pts.Select(pt => pt.Id == pid ? pt with { Position = pos } : pt)];
            if (i < anchors.Length)
            {
                var aid = anchors[i];
                constraints = [.. constraints.Select(c => c.Id == aid && c is FixPointConstraint fix ? fix with { Position = pos } : c)];
            }
        }
        return sketch with { Points = pts, Constraints = constraints };
    }
}

/// <summary>Attempts unambiguous topological re-matching and recomputation for all stale features, datums, and native sketch projections.</summary>
public sealed class RepairStaleTopologyCommand(ISketchConstraintSolver? solver = null) : ICadDocumentCommand
{
    public string Name => Cadoryx.Lang.Strings.Strings.RepairStaleReferences;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context, CancellationToken cancellationToken)
    {
        var rematchCtx = context with { AutoRematchTopology = true };
        var doc = rematchCtx.Snapshot;
        var (dated, datumChanged) = await TopologyRematchHelper.RematchExactDatumsAsync(rematchCtx, doc, cancellationToken).ConfigureAwait(false);
        var changedSketches = new HashSet<SketchId>();
        if (datumChanged) doc = DatumRecompute.Refresh(dated, changedSketches);
        foreach (var sid in doc.Sketches.Keys.ToArray())
        {
            var (nextDoc, updated) = await TopologyRematchHelper.RematchSketchProjectionsAsync(rematchCtx, doc, sid, solver, cancellationToken).ConfigureAwait(false);
            if (updated) { doc = nextDoc; changedSketches.Add(sid); }
        }
        var roots = doc.Features.Values
            .Where(f => f.IsStale && !f.IsSuppressed)
            .Select(f => f.Id)
            .Concat(doc.Features.Values.Where(f => GuidedAuthoringSources.Sketches(f).Any(changedSketches.Contains)).Select(f => f.Id))
            .Distinct()
            .ToArray();
        if (roots.Length == 0)
            return new PreparedDocumentEdit(doc != context.Snapshot ? doc.WithNewState() : context.Snapshot);
        return await FeatureRecompute.PrepareAsync(rematchCtx with { Snapshot = doc }, roots, null, cancellationToken, reconcileOutputs: true, geometryBaseline: context.Snapshot).ConfigureAwait(false);
    }
}
