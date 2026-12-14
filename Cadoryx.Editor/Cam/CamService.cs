using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Editor.Cam;

public enum CamOperationState { NotGenerated, Current, Stale }
public sealed record CamResult(CamOperation Operation,CamTool Tool,CamPath Path,CamHeights Heights,ImmutableArray<CamSegment> Boundary,ImmutableArray<string> Messages,CamGougeReport Check,CamGenerated Generated);
public sealed record CamRefreshResult(CamBook Book,int Updated,ImmutableArray<string> Unresolved);
public sealed record CamProgram(string GCode,ImmutableArray<CamResult> Results,ImmutableArray<string> Messages);

/// <summary>Generation, staleness and export of machining operations. Tool paths are derived: they are never stored, only the input they were made from.</summary>
public static class CamService
{
    // 2: pockets are cut over islands above their tops (2026-11-26); records of version 1 are stale.
    private const string Algorithm="cadoryx-cam-2";
    // 3: pecks are counted from the retract height, as G83 counts them from R (2026-12-14); pecked drilling records of version 2 are stale, other
    // operations (one stroke drilling too) keep version 2 and stay current.
    private const string DrillAlgorithm="cadoryx-cam-3";
    public const double StepOverSlack=1e-9;
    /// <summary>An island stands at a level when its top is higher than the level by more than this (mm).</summary>
    public const double IslandTolerance=1e-9;

    /// <summary>Why the operation cannot be generated from the current document, in the language of the interface; empty when every reference is current.</summary>
    public static ImmutableArray<string> Problems(DocumentSnapshot doc,CamSetup setup,CamOperation op)
    {
        if(!doc.Bodies.TryGetValue(setup.Body,out var body))return [Successors(doc,setup.Body).Length>0?Strings.CamProblemBodyReplaced:Strings.CamProblemBodyMissing];
        var result=ImmutableArray.CreateBuilder<string>();
        if(body.Geometry.Kind!=BodyKind.Solid)result.Add(Strings.CamProblemNotSolid);
        if(body.Producer is not {} producer||!doc.Features.TryGetValue(producer,out var feature)||feature.IsStale)result.Add(Strings.CamProblemFeatureStale);
        int n=0;
        foreach(var face in op.Faces){n++;if(!face.IsCurrent(body))result.Add(string.Format(CultureInfo.CurrentCulture,Strings.CamProblemFaceStaleFormat,n));}
        if(op.Top.Face is {} top&&!top.IsCurrent(body))result.Add(Strings.CamProblemTopFaceStale);
        if(op.Bottom.Face is {} bottom&&!bottom.IsCurrent(body))result.Add(Strings.CamProblemBottomFaceStale);
        if(op.Chain is {} chain)
        {
            if(!doc.Sketches.TryGetValue(chain.Sketch,out var sketch))result.Add(Strings.CamProblemSketchMissing);
            else if(sketch.PartId!=body.PartId)result.Add(Strings.CamProblemSketchOtherPart);
            else if(sketch.Revision!=chain.Revision)result.Add(Strings.CamProblemSketchChanged);
        }
        return result.ToImmutable();
    }

    /// <summary>The bodies of today that were made, through any number of features, from the body of this identity.</summary>
    public static ImmutableArray<CadBody> Successors(DocumentSnapshot doc,BodyId body)
    {
        var sources=doc.Features.Values.Where(f=>f.OutputBodyId==body).Select(f=>f.Id).ToHashSet();
        if(sources.Count==0)return [];
        var result=ImmutableArray.CreateBuilder<CadBody>();
        foreach(var candidate in doc.Bodies.Values.Where(b=>b.Producer is not null).OrderBy(b=>b.Id.Value))
        {
            var seen=new HashSet<FeatureId>();var open=new Stack<FeatureId>();open.Push(candidate.Producer!.Value);
            while(open.TryPop(out var id))
            {
                if(!seen.Add(id)||!doc.Features.TryGetValue(id,out var feature)||feature.PartId!=candidate.PartId)continue;
                if(sources.Contains(id)){result.Add(candidate);break;}
                foreach(var input in feature.Inputs)open.Push(input);
            }
        }
        return result.ToImmutable();
    }

    public static string InputHash(DocumentSnapshot doc,CamBook book,CamSetup setup,CamOperation op)
    {
        var geometry=doc.Bodies.TryGetValue(setup.Body,out var body)?body.Geometry:null;
        var tool=book.Tool(op.ToolId);
        // Where a face came from says nothing about the path, only the face does.
        static CamFaceReference Bare(CamFaceReference f)=>f with{Origin=null};
        static CamHeight Level(CamHeight h)=>h.Face is {} f?h with{Face=Bare(f)}:h;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new CamInputs(op.Kind==CamOperationKind.Drill&&op.StepDown>0?DrillAlgorithm:Algorithm,setup.Body,setup.Frame,setup.Stock,setup.SafeHeight,setup.RetractHeight,geometry?.AssetId,geometry?.Revision,
            tool is null?null:tool with{Name="-",Number=1},op with{Name="-",IsEnabled=true,Generated=null,Faces=[..op.Faces.Select(Bare)],Top=Level(op.Top),Bottom=Level(op.Bottom)}),
            EditorJson.Default.TypeInfo<CamInputs>());
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
    /// <summary>What a path is made from, hashed as this text: the names and their order are part of every stored hash.</summary>
    internal sealed record CamInputs(string Algorithm,BodyId Body,RigidTransform3d Frame,CamStock Stock,double SafeHeight,double RetractHeight,
        AssetId? AssetId,GeometryRevisionId? Revision,CamTool? Tool,CamOperation Operation);
    public static CamOperationState State(DocumentSnapshot doc,CamBook book,CamSetup setup,CamOperation op)=>op.Generated is not {} made?CamOperationState.NotGenerated:
        Problems(doc,setup,op).IsEmpty&&made.InputSha256==InputHash(doc,book,setup,op)?CamOperationState.Current:CamOperationState.Stale;

    public static SketchProfile ChainProfile(CadSketch sketch,CamSketchChain chain)=>chain.Kind switch
    {
        CamChainKind.Circle=>SketchProfileBuilder.Circle(sketch,chain.Curves[0]),CamChainKind.Polygon=>SketchProfileBuilder.Polygon(sketch,chain.Curves),_=>SketchProfileBuilder.Mixed(sketch,chain.Curves)
    };
    /// <summary>The closed chains of a sketch that can be milled around.</summary>
    public static ImmutableArray<CamSketchChain> Chains(CadSketch sketch)=>[
        ..SketchLoops.Find(sketch).Select(l=>new CamSketchChain(sketch.Id,sketch.Revision,CamChainKind.Polygon,l)),
        ..SketchMixedLoops.Find(sketch).Select(l=>new CamSketchChain(sketch.Id,sketch.Revision,CamChainKind.Mixed,l)),
        ..sketch.Circles.Where(c=>!c.IsConstruction).Select(c=>new CamSketchChain(sketch.Id,sketch.Revision,CamChainKind.Circle,[c.Id]))];

    /// <summary>Generates and verifies one operation. A path that cannot be verified is refused with the reason.</summary>
    public static async Task<CamResult> GenerateAsync(DocumentSnapshot doc,CamBook book,Guid setupId,Guid operationId,ICamKernel kernel,IExactTopologyResolver references,IAssetStore assets,CancellationToken token=default)
    {
        book.Validate(doc.Id);
        var setup=book.Setup(setupId)??throw CadMessage.Failure("Commands.MachiningSetupDoesNotExist","The machining setup does not exist.");
        var op=setup.Operations.FirstOrDefault(o=>o.Id==operationId)??throw CadMessage.Failure("Commands.MachiningOperationDoesNotExist","The machining operation does not exist.");
        var tool=book.Tool(op.ToolId)!;
        var problems=Problems(doc,setup,op);
        if(!problems.IsEmpty)throw new CadValidationException(string.Join(" ",problems));
        foreach(var r in op.References)await references.ConfirmAsync(doc,r.Face,assets,token).ConfigureAwait(false);
        var body=doc.Bodies[setup.Body];
        var features=await kernel.InspectCamBodyAsync(doc,setup.Body,setup.Frame,assets,token).ConfigureAwait(false);
        double stockTop=features.Bounds.Max.Z+setup.Stock.Top,stockBottom=features.Bounds.Min.Z-setup.Stock.Bottom;
        var messages=ImmutableArray.CreateBuilder<string>();
        double FaceZ(CamFaceReference face)=>features.Faces.FirstOrDefault(f=>f.Face.FullTopologyIndex==face.Face.FullTopologyIndex)?.Z??throw CadMessage.Failure("Commands.HeightTakenHorizontalPlanar","A height must be taken from a horizontal planar face.");
        double Height(CamHeight h,Func<double> geometry)=>h.Kind switch
        {
            CamHeightKind.StockTop=>stockTop+h.Offset,CamHeightKind.StockBottom=>stockBottom+h.Offset,CamHeightKind.Geometry=>geometry()+h.Offset,CamHeightKind.Face=>FaceZ(h.Face!)+h.Offset,_=>h.Offset
        };
        CamHeights Resolve(Func<double> geometry)=>new(stockTop+setup.SafeHeight,stockTop+setup.RetractHeight,stockTop,stockBottom,Height(op.Top,geometry),Height(op.Bottom,geometry)+(op.Kind==CamOperationKind.Drill?0:op.StockFloor));
        CamPath path;CamHeights heights;CamGougeRequest request;ImmutableArray<CamSegment> shown=[];
        if(op.Kind==CamOperationKind.Drill)
        {
            var holes=op.Faces.Select(f=>features.Holes.FirstOrDefault(h=>h.Face.FullTopologyIndex==f.Face.FullTopologyIndex)??throw CadMessage.Failure("Commands.SelectedFaceCompleteVertical","A selected face is not a complete vertical cylindrical hole of the body.")).OrderBy(h=>h.Center.X).ThenBy(h=>h.Center.Y).ToArray();
            foreach(var h in holes)
                if(tool.Diameter>h.Diameter+1e-6)throw CadMessage.Failure("Commands.DrillLargerThanHole",string.Create(CultureInfo.InvariantCulture,$"The drill of {tool.Diameter:0.###} mm is larger than the hole of {h.Diameter:0.###} mm."),tool.Diameter,h.Diameter);
            if(holes.Any(h=>tool.Diameter<h.Diameter-1e-6))messages.Add("Some holes are larger than the drill; they are only predrilled.");
            var strokes=ImmutableArray.CreateBuilder<CamDrillStroke>();double top=double.NegativeInfinity,bottom=double.PositiveInfinity;
            foreach(var h in holes)
            {
                double t=Height(op.Top,()=>h.TopZ),b=Height(op.Bottom,()=>h.BottomZ),shoulder=op.TipAtBottom?b+tool.TipLength:b,tip=shoulder-tool.TipLength;
                if(t<h.TopZ-1e-9)throw CadMessage.Failure("Commands.TopOperationBelowUpper","The top of the operation is below the upper end of a hole.");
                if(t-tip>tool.FluteLength+1e-9)throw CadMessage.Failure("Commands.HoleDeeperThanDrillFlutes",string.Create(CultureInfo.InvariantCulture,$"A hole needs {t-tip:0.###} mm of drilling depth; the drill has {tool.FluteLength:0.###} mm."),t-tip,tool.FluteLength);
                if(h.Through&&shoulder>h.BottomZ+1e-9)messages.Add(string.Create(CultureInfo.InvariantCulture,$"The through hole at X{h.Center.X:0.###} Y{h.Center.Y:0.###} is not drilled through at full diameter."));
                strokes.Add(new(h.Center,shoulder,tip));top=Math.Max(top,t);bottom=Math.Min(bottom,tip);
            }
            heights=Resolve(()=>0) with{Top=top,Bottom=bottom};CheckTop(heights);
            path=new CamPathBuilder(op,heights).Drill(strokes,top).Finish().Build();
            request=new(body.Geometry,setup.Frame,tool.Radius,[],strokes.ToImmutable());
        }
        else
        {
            CamBoundary boundary;
            if(op.Chain is {} chain)
            {
                var sketch=doc.Sketches[chain.Sketch];
                boundary=await kernel.CamProfileBoundaryAsync(ChainProfile(sketch,chain),sketch.Plane,setup.Frame,op.ChordTolerance,token).ConfigureAwait(false);
            }
            else boundary=await kernel.CamFaceBoundaryAsync(doc,setup.Body,op.Faces[0].Face,setup.Frame,op.ChordTolerance,assets,token).ConfigureAwait(false);
            heights=Resolve(()=>boundary.Z);CheckTop(heights);
            if(op.StepDown>tool.FluteLength+1e-9||heights.Top-heights.Bottom>tool.FluteLength+1e-9)
                throw CadMessage.Failure("Commands.OperationDeeperThanFlutes",string.Create(CultureInfo.InvariantCulture,$"The operation is {heights.Top-heights.Bottom:0.###} mm deep (step {op.StepDown:0.###} mm); the tool has {tool.FluteLength:0.###} mm of flutes."),heights.Top-heights.Bottom,op.StepDown,tool.FluteLength);
            // Curves replaced by polylines: the whole chord tolerance is left as extra stock, so the polyline never cuts past the curve.
            double distance=tool.Radius+op.StockSide+(boundary.IsApproximate?op.ChordTolerance:0);
            if(boundary.IsApproximate)
                messages.Add(string.Create(CultureInfo.InvariantCulture,$"Approximation: curves that are neither lines nor arcs are polylines within {op.ChordTolerance:0.####} mm (measured {boundary.MeasuredChordError:0.######} mm at sample points); {op.ChordTolerance:0.####} mm of extra stock is left."));
            var region=Region(op,boundary);
            // An island stands at the levels below its top only: at its top and above, the pocket is cut over it.
            var islands=op.Kind==CamOperationKind.Pocket?boundary.Loops.Where(l=>!l.IsOuter&&l.HasWall==true).ToArray():[];
            ImmutableArray<CamSegment>[] Standing(double level)=>[boundary.Loops.Single(l=>l.IsOuter).Segments,..islands.Where(i=>i.Top is not {} t||t>level+IslandTolerance).Select(i=>i.Segments)];
            if(op.Kind==CamOperationKind.Pocket)region=[..Standing(heights.Bottom)];
            shown=[..region.SelectMany(l=>l)];
            var first=CamOffset.Inward(region,distance,token);
            if(first.IsEmpty)throw CadMessage.Failure("Commands.ToolFitRegionOffset","The tool does not fit into the region (its offset vanishes); use a smaller tool.");
            if(op.Kind==CamOperationKind.Contour)path=new CamPathBuilder(op,heights).Contour(first).Finish().Build();
            else
            {
                if(op.StepOver>tool.Radius+StepOverSlack)throw CadMessage.Failure("Commands.StepOverPocketExceed","The step over of a pocket must not exceed the tool radius; larger steps can leave material between the paths.");
                List<ImmutableArray<ImmutableArray<CamSegment>>> Offsets(ImmutableArray<CamSegment>[] area)
                {
                    var offsets=new List<ImmutableArray<ImmutableArray<CamSegment>>>();
                    while(true)
                    {
                        token.ThrowIfCancellationRequested();
                        var next=CamOffset.Inward(area,distance+offsets.Count*op.StepOver,token);
                        if(next.IsEmpty)break;
                        offsets.Add(next);
                        if(offsets.Count>2000)throw CadMessage.Failure("Commands.StepOverGives2000","The step over gives more than 2000 offset paths.");
                    }
                    if(offsets.Count==0)throw CadMessage.Failure("Commands.ToolFitRegionOffset","The tool does not fit into the region (its offset vanishes); use a smaller tool.");
                    return offsets;
                }
                // Every island top inside the operation is a level of its own, so that the stock over the island is cut flush with it.
                var levels=CamPathBuilder.Levels(heights.Top,heights.Bottom,op.StepDown,islands.Where(i=>i.Top is not null).Select(i=>i.Top!.Value));
                var byIslands=new Dictionary<string,IReadOnlyList<ImmutableArray<ImmutableArray<CamSegment>>>>(StringComparer.Ordinal);
                var passes=new List<(double Level,IReadOnlyList<ImmutableArray<ImmutableArray<CamSegment>>> Offsets)>();
                foreach(double level in levels)
                {
                    var standing=Enumerable.Range(0,islands.Length).Where(i=>islands[i].Top is not {} t||t>level+IslandTolerance).ToArray();
                    string key=string.Join(",",standing);
                    if(!byIslands.TryGetValue(key,out var offsets))byIslands[key]=offsets=Offsets(Standing(level));
                    passes.Add((level,offsets));
                }
                path=new CamPathBuilder(op,heights).Pocket(passes,token).Finish().Build();
                // Over the lower steps or slopes of an island that is not a straight prism its outline still stands: say how much stock that can leave.
                foreach(var island in islands)
                {
                    if(island.Top is not {} top||top<=heights.Bottom+IslandTolerance||island.OpenBelowTop<=1e-3)continue;
                    var boxes=island.Segments.Select(CamGeometry.Bounds).ToArray();var at=(MinX:boxes.Min(b=>b.MinX),MinY:boxes.Min(b=>b.MinY));
                    messages.Add(string.Create(CultureInfo.InvariantCulture,$"The island near X{at.MinX:0.###} Y{at.MinY:0.###} is not a straight prism up to its top at Z{top:0.####}: up to {island.OpenBelowTop:0.###} mm³ of stock over its lower steps or slopes inside its outline is left; machine it with another operation."));
                }
            }
            if(Unreached(region,first,distance,token) is {} left)
            {
                if(left>1e-3)messages.Add(string.Create(CultureInfo.InvariantCulture,$"The tool radius leaves {left:0.###} mm² of the region uncut (corners and narrow places)."));
            }
            else messages.Add("The area the tool radius leaves in corners could not be computed.");
            request=new(body.Geometry,setup.Frame,tool.Radius,CamPathChecks.Cuts(path,token),[]);
        }
        if(heights.Top<stockTop-1e-6)messages.Add("The top is below the top of the stock: material above it must already have been removed.");
        if(heights.Bottom<stockBottom-1e-6)messages.Add("The operation cuts below the stock.");
        CamPathChecks.Rapids(path,stockTop);
        var check=await kernel.CheckCamGougeAsync(request,assets,token).ConfigureAwait(false);
        if(!check.IsClear)throw CadMessage.Failure("Commands.ToolWouldGouge","The tool would cut into the finished part, or the check could not be completed: "+check.Reason,check.Reason??"");
        return new(op,tool,path,heights,shown,messages.ToImmutable(),check,new(InputHash(doc,book,setup,op),path.CutLength,path.Seconds(tool,setup.RapidRate),path.Moves.Length));
    }

    private static void CheckTop(CamHeights h)
    {
        if(h.Top>h.Retract+1e-9)throw CadMessage.Failure("Commands.TopOperationAboveRetract","The top of the operation is above the retract height.");
        if(!(h.Top-h.Bottom>1e-9))throw CadMessage.Failure("Commands.BottomOperationBelowTop","The bottom of the operation is not below its top.");
    }

    /// <summary>The loops with the region the tool moves in on their left.</summary>
    private static ImmutableArray<ImmutableArray<CamSegment>> Region(CamOperation op,CamBoundary boundary)
    {
        var outer=boundary.Loops.Single(l=>l.IsOuter);
        if(op.Kind==CamOperationKind.Pocket)
        {
            if(outer.HasWall!=true)throw outer.HasWall is null?CadMessage.Failure("Commands.OpenPocketNotMachined","The outer boundary of the floor is only partly walled (an open pocket); this version machines closed pockets only."):CadMessage.Failure("Commands.FaceNotPocketFloor","The outer boundary of the face has no wall above it; it is not a pocket floor.");
            if(boundary.Loops.Any(l=>!l.IsOuter&&l.HasWall is null))throw CadMessage.Failure("Commands.InnerBoundaryFloorNeither","An inner boundary of the floor is neither an island nor an opening.");
            // Openings in the floor (holes) are milled over; islands stay.
            return [..boundary.Loops.Where(l=>l.IsOuter||l.HasWall==true).Select(l=>l.Segments)];
        }
        if(op.InnerBoundaries)
        {
            var inner=boundary.Loops.Where(l=>!l.IsOuter).ToArray();
            if(inner.Length==0)throw CadMessage.Failure("Commands.FaceInnerBoundary","The face has no inner boundary.");
            // An inner loop has the face on its left; the tool goes inside the opening (or around it, when it is an island).
            return [..inner.Select(l=>op.Side==CamSide.Inside?CamOffset.Reversed(l.Segments):l.Segments)];
        }
        return [op.Side==CamSide.Inside?outer.Segments:CamOffset.Reversed(outer.Segments)];
    }

    /// <summary>The part of the region that the round tool cannot reach, from the exact opening (offset in, then out); null when it could not be computed.</summary>
    public static double? Unreached(IReadOnlyList<ImmutableArray<CamSegment>> region,IReadOnlyList<ImmutableArray<CamSegment>> paths,double distance,CancellationToken token)
    {
        try
        {
            var back=CamOffset.Inward([..paths.Select(CamOffset.Reversed)],distance,token);
            double left=CamOffset.Area(region)+CamOffset.Area(back);
            return left>-1e-3?Math.Max(0,left):null;
        }
        catch(CadValidationException){return null;}
    }

    /// <summary>Follows a body taken over by later features, and replaces stale face references by what the recorded history proves, and chains by the same curves at the current revision. Nothing is guessed:
    /// references without a unique proof stay as they are and are listed.</summary>
    public static async Task<CamRefreshResult> RefreshAsync(DocumentSnapshot doc,CamBook book,Guid setupId,ICamKernel kernel,IAssetStore assets,CancellationToken token=default)
    {
        var setup=book.Setup(setupId)??throw CadMessage.Failure("Commands.MachiningSetupDoesNotExist","The machining setup does not exist.");
        if(!doc.Bodies.TryGetValue(setup.Body,out var body))
        {
            // A later feature takes over the body: the setup follows when exactly one body of today was made from it.
            var followers=Successors(doc,setup.Body);
            if(followers.Length!=1)return new(book,0,[followers.IsEmpty?"The machined body no longer exists.":"More than one body was made from the machined body; choose one."]);
            body=followers[0];
        }
        if(body.Producer is not {} producer)return new(book,0,["The machined body has no producing feature."]);
        int updated=body.Id==setup.Body?0:1;var unresolved=ImmutableArray.CreateBuilder<string>();var operations=ImmutableArray.CreateBuilder<CamOperation>();
        foreach(var op in setup.Operations)
        {
            async Task<CamFaceReference> Follow(CamFaceReference reference)
            {
                if(reference.IsCurrent(body))return reference;
                if(reference.Origin is {} origin&&await kernel.ResolveCamOriginAsync(doc,body.Id,origin,assets,token).ConfigureAwait(false) is {} semantic){updated++;return reference with{Face=semantic};}
                var found=kernel is IExactTopologyHistoryResolver exact?await exact.TraceExactAsync(doc,reference.Face,producer,assets,token).ConfigureAwait(false):null;
                if(found is not {Status:HistoryResolutionStatus.Resolved,Target:{Kind:HistoryShapeKind.Face} target}||target.Revision!=body.Geometry.Revision||target.Asset!=body.Geometry.AssetId)
                {unresolved.Add($"{op.Name}: {found?.Diagnostic??"HISTORY.UNSUPPORTED"}");return reference;}
                updated++;return reference with{Face=await kernel.SelectCamFaceAsync(doc,body.Id,target.FullTopologyIndex,assets,token).ConfigureAwait(false)};
            }
            async Task<CamHeight> Level(CamHeight h)=>h.Face is {} face?h with{Face=await Follow(face).ConfigureAwait(false)}:h;
            var faces=ImmutableArray.CreateBuilder<CamFaceReference>();
            foreach(var f in op.Faces)faces.Add(await Follow(f).ConfigureAwait(false));
            var chain=op.Chain;
            if(chain is not null&&doc.Sketches.TryGetValue(chain.Sketch,out var sketch)&&sketch.Revision!=chain.Revision)
            {
                try{_=ChainProfile(sketch,chain);chain=chain with{Revision=sketch.Revision};updated++;}
                catch(CadValidationException e){unresolved.Add($"{op.Name}: {e.Message}");}
            }
            else if(chain is not null&&!doc.Sketches.ContainsKey(chain.Sketch))unresolved.Add($"{op.Name}: the sketch no longer exists.");
            operations.Add(op with{Faces=faces.Distinct().ToImmutableArray(),Chain=chain,Top=await Level(op.Top).ConfigureAwait(false),Bottom=await Level(op.Bottom).ConfigureAwait(false)});
        }
        var next=book with{Setups=[..book.Setups.Select(s=>s.Id==setupId?s with{Body=body.Id,Operations=operations.ToImmutable()}:s)]};
        next.Validate(doc.Id);
        return new(next,updated,unresolved.ToImmutable());
    }

    /// <summary>The faces of the body that provably are faces of a box feature, by full topology index; a face claimed twice has no origin.</summary>
    public static async Task<IReadOnlyDictionary<int,TopologyReference>> OriginsAsync(DocumentSnapshot doc,BodyId body,ICamKernel kernel,IAssetStore assets,CancellationToken token=default)
    {
        var result=new Dictionary<int,TopologyReference?>();
        if(!doc.Bodies.TryGetValue(body,out var target))return new Dictionary<int,TopologyReference>();
        foreach(var box in doc.Features.Values.Where(f=>f.Recipe is BoxRecipe&&f.PartId==target.PartId&&!f.IsStale&&!f.IsSuppressed).OrderBy(f=>f.Id.Value).Take(8))
            foreach(var boundary in Enum.GetValues<BoxBoundary>())
            {
                token.ThrowIfCancellationRequested();
                // The same face of the same box always gets the same identity.
                var identity=new Guid(SHA256.HashData([..box.Id.Value.ToByteArray(),(byte)boundary]).AsSpan(0,16));
                var reference=TopologyReference.Box(doc,box.Id,boundary) with{Id=new(identity)};
                if(await kernel.ResolveCamOriginAsync(doc,body,reference,assets,token).ConfigureAwait(false) is {} face&&!result.TryAdd(face.FullTopologyIndex,reference))result[face.FullTopologyIndex]=null;
            }
        return result.Where(r=>r.Value is not null).ToDictionary(r=>r.Key,r=>r.Value!);
    }
    /// <summary>A face reference with its semantic origin, when there is exactly one.</summary>
    public static async Task<CamFaceReference> ReferenceAsync(DocumentSnapshot doc,BodyId body,ExactTopologySelection face,ICamKernel kernel,IAssetStore assets,CancellationToken token=default)
        =>new(face,(await OriginsAsync(doc,body,kernel,assets,token).ConfigureAwait(false)).GetValueOrDefault(face.FullTopologyIndex));

    /// <summary>
    /// Generates every enabled operation of a setup again and writes one program for the setup's control (<see cref="CamSetup.PostProcessor"/>).
    /// Any refused operation refuses the whole program.
    /// </summary>
    public static async Task<CamProgram> ProgramAsync(DocumentSnapshot doc,CamBook book,Guid setupId,ICamKernel kernel,IExactTopologyResolver references,IAssetStore assets,CancellationToken token=default)
    {
        var setup=book.Setup(setupId)??throw CadMessage.Failure("Commands.MachiningSetupDoesNotExist","The machining setup does not exist.");
        var results=ImmutableArray.CreateBuilder<CamResult>();var messages=ImmutableArray.CreateBuilder<string>();
        foreach(var op in setup.Operations.Where(o=>o.IsEnabled))
        {
            try{results.Add(await GenerateAsync(doc,book,setupId,op.Id,kernel,references,assets,token).ConfigureAwait(false));}
            catch(CadValidationException e){throw CadMessage.Failure("Commands.NamedReason",$"{op.Name}: {e.Message}",op.Name,Cadoryx.Commands.CommandMessages.Reason(e));}
            messages.AddRange(results[^1].Messages.Select(m=>op.Name+": "+m));
        }
        if(results.Count==0)throw CadMessage.Failure("Commands.EnabledOperationExport","There is no enabled operation to export.");
        var code=CamGCode.Write(doc.Name,setup,results[0].Heights.StockTop,[..results.Select(r=>new CamProgramStep(r.Operation,r.Tool,r.Path))],setup.PostProcessor);
        return new(code,results.ToImmutable(),messages.ToImmutable());
    }
    /// <summary>The book with the generation records of these results.</summary>
    public static CamBook Record(CamBook book,Guid setupId,IEnumerable<CamResult> results)
    {
        var made=results.ToDictionary(r=>r.Operation.Id,r=>r.Generated);
        return book with{Setups=[..book.Setups.Select(s=>s.Id!=setupId?s:s with{Operations=[..s.Operations.Select(o=>made.TryGetValue(o.Id,out var g)?o with{Generated=g}:o)]})]};
    }
}
