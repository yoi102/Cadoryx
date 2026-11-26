using System.Collections.Immutable;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>Sew, trim, extend, fill and controlled repair of exact sheets and solids.</summary>
public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateSurfaceEdit(SurfaceEditRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        var inputs=new List<Shape>();
        try
        {
            foreach(var input in recipe.Inputs){token.ThrowIfCancellationRequested();inputs.Add(OcctGeometryBridge.ReadShape(input,assets));}
            var diagnostics=new List<CadDiagnostic>();
            if(SurfaceEditWithHistory(recipe,inputs,assets,token) is {} traced)return traced;
            using var result=recipe.Operation switch
            {
                SurfaceEditOperation.Sew=>Sew(inputs,recipe.Value,recipe.Option==1,diagnostics,token),
                SurfaceEditOperation.Trim=>Trim(inputs[0],inputs[1],(SurfaceTrimKeep)recipe.Option,diagnostics,token),
                SurfaceEditOperation.Extend=>recipe.Option==SurfaceEditRecipe.FreeBoundary?
                    ExtendFreeBoundary(inputs[0],recipe.Value,diagnostics,token):Extend(inputs[0],recipe.Value,recipe.Option),
                SurfaceEditOperation.Fill=>Fill(inputs[0],recipe.Option,(int)recipe.Value,diagnostics,token),
                SurfaceEditOperation.Repair=>Repair(inputs[0],recipe.Value,diagnostics,token),
                SurfaceEditOperation.Unfold=>Unfold(inputs[0],recipe.Value,recipe.Option,diagnostics,token),
                SurfaceEditOperation.Deform=>Deform(inputs[0],recipe.Value,recipe.Option,diagnostics),
                SurfaceEditOperation.Analyze=>AnalyzeContinuity(inputs[0],diagnostics,token),
                SurfaceEditOperation.ReplaceFace=>ReplaceFace(inputs[0],inputs[1],recipe.Option,diagnostics,token),
                _=>throw CadMessage.Failure("Kernel.SurfaceOperationUnsupported","Unsupported surface operation.")
            };
            token.ThrowIfCancellationRequested();
            var stored=OcctGeometryBridge.StoreShape(result,assets);
            try
            {
                if(stored.Geometry.Kind is BodyKind.Empty or BodyKind.Wire)throw CadMessage.Failure("Kernel.SurfaceOperationLeftNoFaces","The surface operation left no faces.");
                diagnostics.Add(new("HISTORY.UNSUPPORTED",recipe.Operation==SurfaceEditOperation.Unfold?
                    "A flat pattern has no topology history: its faces are built anew and the skin faces and bends become one blank face; reselect final topology explicitly.":
                    "Surface operation topology history could not be verified; reselect final topology explicitly."));
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[..diagnostics]);
            }
            finally{stored.Dispose();}
        }
        finally{foreach(var shape in inputs)shape?.Dispose();}
    }

    /// <summary>
    /// Every surface operation with the members of every input followed as the native algorithms it is made of report them (see
    /// docs/EXTENDED_HISTORY.md for each). Null when the history cannot be read or verified; the operation is then done again without it, so its
    /// own messages stay the same.
    /// </summary>
    private GeometryResult? SurfaceEditWithHistory(SurfaceEditRecipe recipe,IReadOnlyList<Shape> inputs,IAssetStore assets,CancellationToken token)
    {
        bool trim=recipe.Operation==SurfaceEditOperation.Trim&&Count(inputs[1],global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0;
        // The flat pattern is built anew: the walked skin and its bends fuse into one blank face, so no source face has an image of its own.
        if(recipe.Operation==SurfaceEditOperation.Unfold)return null;
        var diagnostics=new List<CadDiagnostic>();var maps=new List<TopologySnapshot>();
        try
        {
            foreach(var input in inputs)maps.Add(TopologySnapshot.Create(input));
            if(trim)
            {
                using var accepted=Trim(inputs[0],inputs[1],(SurfaceTrimKeep)recipe.Option,diagnostics,token);
                using var cut=BooleanHistoryModeling.Build(recipe.Option==(int)SurfaceTrimKeep.Inside?TopologyBooleanOperation.Common:TopologyBooleanOperation.Cut,maps);
                if(!cut.Diagnostics.AlgorithmDone||!cut.Diagnostics.ShapeIsValid||!cut.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution)||
                   Math.Abs(FaceArea(cut.RequireShape())-FaceArea(accepted))>Math.Max(1e-9,FaceArea(accepted)*1e-9))return null;
                return FinishOrdered(recipe.Inputs,maps,cut,HistoryAdapterVersion,assets,token,[..diagnostics]);
            }
            LocalFeatureResult built;
            try
            {
                built=MappedHistoryModeling.Build(maps,copies=>recipe.Operation switch
                {
                    SurfaceEditOperation.Sew=>SewMapped(copies,recipe.Value,recipe.Option==1,diagnostics,token),
                    SurfaceEditOperation.Repair=>RepairMapped(copies[0],recipe.Value,diagnostics,token),
                    SurfaceEditOperation.Analyze=>new(AnalyzeContinuity(copies[0],diagnostics,token),_=>[]),
                    SurfaceEditOperation.Trim=>TrimMapped(copies[0],copies[1],(SurfaceTrimKeep)recipe.Option,diagnostics,token),
                    SurfaceEditOperation.Extend=>recipe.Option==SurfaceEditRecipe.FreeBoundary?
                        ExtendFreeBoundaryMapped(copies[0],recipe.Value,diagnostics,token):ExtendMapped(copies[0],recipe.Value,recipe.Option),
                    SurfaceEditOperation.Fill=>FillMapped(copies[0],recipe.Option,(int)recipe.Value,diagnostics,token),
                    SurfaceEditOperation.Deform=>DeformMapped(copies[0],recipe.Value,recipe.Option,diagnostics),
                    SurfaceEditOperation.ReplaceFace=>ReplaceFaceMapped(copies[0],copies[1],recipe.Option,diagnostics,token),
                    _=>throw CadMessage.Failure("Kernel.SurfaceOperationUnsupported","Unsupported surface operation.")
                });
            }
            // The copies the history is read on are checked more strictly than the plain inputs; without them the operation goes on untraced.
            catch(Exception error) when(error is InvalidOperationException or ArgumentException&&error is not CadValidationException){return null;}
            using(built)
            {
            if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution))return null;
            var result=FinishOrdered(recipe.Inputs,maps,built,HistoryAdapterVersion,assets,token,[..diagnostics]);
            if(result.TopologyHistory is not null&&result.Geometry.Kind is not (BodyKind.Empty or BodyKind.Wire))return result;
            result.Dispose();return null;
            }
        }
        finally{foreach(var map in maps)map.Dispose();}
    }

    private static int Count(Shape shape,global::OCCT.TopAbs_ShapeEnum kind)=>NativeBrep.CountUnique(shape,kind);

    private static Shape Sew(IReadOnlyList<Shape> inputs,double tolerance,bool makeSolid,List<CadDiagnostic> diagnostics,CancellationToken token)
    {using var mapped=SewMapped(inputs,tolerance,makeSolid,diagnostics,token);return new Shape(mapped.Shape);}
    private static MappedShape SewMapped(IReadOnlyList<Shape> inputs,double tolerance,bool makeSolid,List<CadDiagnostic> diagnostics,CancellationToken token)
    {var sewn=SewTraced(inputs,tolerance,makeSolid,diagnostics,token,out var step);return step.Map(sewn);}
    /// <summary>Sewing with the replacements it records: a member it does not replace stays itself.</summary>
    private static Shape SewTraced(IReadOnlyList<Shape> inputs,double tolerance,bool makeSolid,List<CadDiagnostic> diagnostics,CancellationToken token,out HistoryStep step)
    {
        var sewing=global::OCCT.Handle_BRepBuilderAPI_Sewing.Create(tolerance);
        try
        {
            var sewn=Sewn(sewing,inputs,tolerance,makeSolid,diagnostics,token);
            step=HistoryStep.Replacing(s=>sewing.IsModified(s)?[sewing.Modified(s)]:sewing.IsModifiedSubShape(s)?[sewing.ModifiedSubShape(s)]:[]).Owns(sewing);
            return sewn;
        }
        catch{sewing.Dispose();throw;}
    }
    private static Shape Sewn(global::OCCT.Handle_BRepBuilderAPI_Sewing sewing,IReadOnlyList<Shape> inputs,double tolerance,bool makeSolid,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        int faces=0;
        foreach(var input in inputs)
        {
            faces+=Count(input,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            if(Count(input,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)==0)throw CadMessage.Failure("Kernel.SewingInputNeedsFaces","Every sewing input needs faces.");
            sewing.Add(input);
        }
        token.ThrowIfCancellationRequested();
        using(var progress=new global::OCCT.Message_ProgressRange())sewing.Perform(progress);
        var sewed=sewing.SewedShape();
        if(sewed.IsNull()){sewed.Dispose();throw CadMessage.Failure("Kernel.SewingProducedNoShape","Sewing produced no shape.");}
        int free=sewing.NbFreeEdges();
        diagnostics.Add(new("SURFACE.SEW",$"Sewed {faces} faces at {tolerance:g6} mm; {free} free edges remain."));
        if(!makeSolid)return sewed;
        try
        {
            var shells=sewed.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL);
            try
            {
                if(shells.Length!=1||free!=0)
                    throw CadMessage.Failure("Kernel.SewingNotOneClosedShell",$"A solid needs one closed shell; sewing left {shells.Length} shells and {free} free edges.",shells.Length,free);
                using var shell=global::OCCT.TopoDSFunctions.Shell(shells[0]);
                using var maker=new global::OCCT.BRepBuilderAPI_MakeSolid(shell);
                if(!maker.IsDone())throw CadMessage.Failure("Kernel.SewnShellNotClosable","The sewn shell could not be closed into a solid.");
                using var solid=maker.Solid();
                // Orient the shell outward: a negative volume means the material is inside-out.
                var oriented=new Shape(solid);
                if(oriented.InspectVolumeProperties().Mass<0){var reversed=oriented.Reversed();oriented.Dispose();oriented=reversed;}
                if(oriented.InspectVolumeProperties().Mass<=1e-9){oriented.Dispose();throw CadMessage.Failure("Kernel.SewnSolidNoVolume","The sewn solid encloses no volume.");}
                return oriented;
            }
            finally{foreach(var shell in shells)shell?.Dispose();}
        }
        finally{sewed.Dispose();}
    }

    private static Shape Trim(Shape sheet,Shape tool,SurfaceTrimKeep keep,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        if(Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0||Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)==0)
            throw CadMessage.Failure("Kernel.TrimNeedsSheetFirst","Trim needs a sheet body as its first input.");
        if(Count(tool,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)==0)
        {
            if(Count(tool,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)==0)throw CadMessage.Failure("Kernel.TrimToolMustBeSolidOrSheet","The trimming tool must be a solid or a sheet body.");
            using var mapped=TrimBySheet(sheet,tool,keep,diagnostics,token);return new Shape(mapped.Shape);
        }
        token.ThrowIfCancellationRequested();
        var result=keep==SurfaceTrimKeep.Inside?sheet.Common(tool):sheet.Cut(tool);
        double before=FaceArea(sheet),after=FaceArea(result);
        if(after<=Math.Max(1e-9,before*1e-9)){result.Dispose();throw CadMessage.Failure("Kernel.TrimRemovedWholeSheet","Trimming removed the whole sheet.");}
        if(Math.Abs(before-after)<=Math.Max(1e-9,before*1e-9)){result.Dispose();throw CadMessage.Failure("Kernel.TrimToolDoesNotCrossSheet","The trimming tool does not cross the sheet.");}
        return result;
    }

    /// <summary>Trimming by a sheet with the records of the split, of the pieces kept and of the sewing; trimming by a solid is a Boolean, traced as one.</summary>
    private static MappedShape TrimMapped(Shape sheet,Shape tool,SurfaceTrimKeep keep,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        if(Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0||Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)==0)
            throw CadMessage.Failure("Kernel.TrimNeedsSheetFirst","Trim needs a sheet body as its first input.");
        if(Count(tool,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)throw new InvalidOperationException("A solid trimming tool is traced as a Boolean.");
        if(Count(tool,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)==0)throw CadMessage.Failure("Kernel.TrimToolMustBeSolidOrSheet","The trimming tool must be a solid or a sheet body.");
        return TrimBySheet(sheet,tool,keep,diagnostics,token);
    }

    /// <summary>
    /// Splits the sheet by a sheet tool and keeps the split faces on one side of it. The side of each piece is the sign of
    /// the tool's oriented normal at the tool point nearest to an interior sample of that piece.
    /// </summary>
    private static MappedShape TrimBySheet(Shape sheet,Shape tool,SurfaceTrimKeep keep,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        int before=Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        using var splitShape=NativeHistoryOperations.Split([sheet],[tool],out var split);
        HistoryStep? owned=split;
        try
        {
        token.ThrowIfCancellationRequested();
        var pieces=splitShape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var toolFaces=tool.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            if(pieces.Length<=before)throw CadMessage.Failure("Kernel.TrimSheetDoesNotCrossSheet","The trimming sheet does not cross the sheet.");
            if(pieces.Length>4096)throw CadMessage.Failure("Kernel.TrimTooManyFaces","Trimming produced too many faces.");
            var kept=new List<Shape>();int removed=0;
            foreach(var piece in pieces)
            {
                token.ThrowIfCancellationRequested();
                double side=SideOf(piece,toolFaces);
                if(Math.Abs(side)<=1e-9)throw CadMessage.Failure("Kernel.TrimmedPieceOnTrimmingSheet","A trimmed piece lies on the trimming sheet; its side is ambiguous.");
                if((side>0)==(keep==SurfaceTrimKeep.Outside))kept.Add(piece);else removed++;
            }
            if(kept.Count==0)throw CadMessage.Failure("Kernel.TrimRemovedWholeSheet","Trimming removed the whole sheet.");
            if(removed==0)throw CadMessage.Failure("Kernel.TrimSheetDoesNotCrossSheet","The trimming sheet does not cross the sheet.");
            diagnostics.Add(new("SURFACE.TRIM",$"Split {before} faces into {pieces.Length}; kept {kept.Count}, removed {removed}."));
            if(kept.Count==1){var single=split.Then(HistoryStep.Keeping(kept[0]));owned=null;return single.Map(kept[0].Clone());}
            using var builder=new global::OCCT.BRep_Builder();var compound=new global::OCCT.TopoDS_Compound();
            try
            {
                builder.MakeCompound(compound);foreach(var face in kept)builder.Add(compound,face);
                var keeping=split.Then(HistoryStep.Keeping(compound));owned=keeping;
                // Split faces of one object share their edges, so sewing at a tight tolerance only rebuilds the shell.
                var sewn=SewTraced([compound],1e-6,false,[],token,out var sewing);
                var all=keeping.Then(sewing);owned=null;return all.Map(sewn);
            }
            finally{compound.Dispose();}
        }
        finally{foreach(var face in pieces)face?.Dispose();foreach(var face in toolFaces)face?.Dispose();}
        }
        catch{owned?.Dispose();throw;}
    }

    private static double SideOf(Shape piece,IReadOnlyList<Shape> toolFaces)
    {
        var grid=SurfaceModeling.SampleGrid(piece,9,9);
        var inside=grid.Samples.Where(s=>s.DomainState==SurfaceDomainState.Inside)
            .OrderBy(s=>Math.Abs(s.Uv.X-0.5)+Math.Abs(s.Uv.Y-0.5)).Cast<SurfaceEvaluationPoint?>().FirstOrDefault()?.Point??
            throw CadMessage.Failure("Kernel.TrimmedPieceNoInteriorSample","A trimmed piece has no interior sample.");
        var best=(Distance:double.PositiveInfinity,Side:0.0);
        foreach(var toolFace in toolFaces)
        {
            foreach(var limit in new[]{true,false})
            {
                var solutions=SurfaceModeling.ProjectPoint(toolFace,inside,limit);
                if(solutions.Count==0)continue;
                var nearest=solutions.MinBy(s=>s.Distance);
                if(nearest.Distance<best.Distance)
                {
                    var normal=SurfaceModeling.Evaluate(toolFace,nearest.Uv).Normal;
                    if(normal is {} n)
                    {
                        var p=inside;var q=nearest.Point;
                        best=(nearest.Distance,(p.X-q.X)*n.X+(p.Y-q.Y)*n.Y+(p.Z-q.Z)*n.Z);
                    }
                }
                break;
            }
        }
        return best.Side;
    }

    private static Shape Extend(Shape sheet,double length,int sides){using var mapped=ExtendMapped(sheet,length,sides);return new Shape(mapped.Shape);}
    /// <summary>
    /// BRepLib::ExtendFace keeps no record. The sheet's one face is rebuilt on its own surface, so by construction that face is the extended one;
    /// its edges and vertices are new and have no record.
    /// </summary>
    private static MappedShape ExtendMapped(Shape sheet,double length,int sides)
    {
        var faces=sheet.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            if(faces.Length!=1||Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)
                throw CadMessage.Failure("Kernel.ExtendNeedsSingleFaceSheet","Extend needs a sheet with exactly one face.");
            using var face=global::OCCT.TopoDSFunctions.Face(faces[0]);
            var extended=new global::OCCT.TopoDS_Face();
            global::OCCT.BRepLib.ExtendFace(face,length,(sides&1)!=0,(sides&2)!=0,(sides&4)!=0,(sides&8)!=0,extended);
            if(extended.IsNull()||FaceArea(extended)<=FaceArea(face)*(1+1e-9))
            {extended.Dispose();throw CadMessage.Failure("Kernel.FaceCannotExtendOnSides","The face surface cannot be extended on the chosen sides.");}
            return Rebuilt([faces[0]],[extended]).Map(extended);
        }
        finally{foreach(var face in faces)face?.Dispose();}
    }
    /// <summary>The record of faces this file builds one for one: source face i became face i. Edges and vertices get none.</summary>
    private static HistoryStep Rebuilt(IReadOnlyList<Shape> sources,IReadOnlyList<Shape> images)
    {
        if(sources.Count!=images.Count)throw new InvalidOperationException("Every rebuilt face needs its source.");
        var from=sources.Select(s=>new Shape(s)).ToArray();var to=images.Select(s=>new Shape(s)).ToArray();
        return HistoryStep.Replacing(s=>
        {
            if(s.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return [];
            for(int i=0;i<from.Length;i++)if(from[i].IsSame(s))return [new Shape(to[i])];
            return [];
        }).Owns([..from,..to]);
    }

    /// <summary>
    /// Extends every face side that lies wholly on the sheet's free boundary, then sews the faces back together.
    /// Each face must be untrimmed (bounded by its four UV iso-lines), so a side is either free or shared with a neighbour;
    /// shared sides keep their length and neighbouring extensions meet along the extended shared edges.
    /// </summary>
    private static Shape ExtendFreeBoundary(Shape sheet,double length,List<CadDiagnostic> diagnostics,CancellationToken token)
    {using var mapped=ExtendFreeBoundaryMapped(sheet,length,diagnostics,token);return new Shape(mapped.Shape);}
    /// <summary>Each face is extended on its own (no native record, so face i of the sheet is by construction face i built), then the sewing records follow.</summary>
    private static MappedShape ExtendFreeBoundaryMapped(Shape sheet,double length,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        if(Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)throw CadMessage.Failure("Kernel.ExtendNeedsOpenSheet","Extend needs an open sheet, not a solid.");
        using var adjacency=sheet.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int faceCount=adjacency.Ancestors.Count;
        if(faceCount==0)throw CadMessage.Failure("Kernel.ExtendNeedsSheetWithFaces","Extend needs a sheet with faces.");
        if(faceCount>256)throw CadMessage.Failure("Kernel.ExtendTooManyFaces","Extend supports sheets of at most 256 faces.");
        var bounds=new (double U1,double U2,double V1,double V2)[faceCount];
        for(int f=0;f<faceCount;f++)
        {
            using var face=global::OCCT.TopoDSFunctions.Face(adjacency.Ancestors[f]);
            double u1=0,u2=0,v1=0,v2=0;global::OCCT.BRepTools.UVBounds(face,ref u1,ref u2,ref v1,ref v2);
            bounds[f]=(u1,u2,v1,v2);
            // An untrimmed face has the area of its UV box; anything else would lose its trimming when extended.
            using var surface=global::OCCT.BRep_Tool.Surface(face);
            using var boxMaker=new global::OCCT.BRepBuilderAPI_MakeFace(surface,u1,u2,v1,v2,1e-7);using var box=boxMaker.Shape();
            double area=FaceArea(face),full=FaceArea(box);
            if(Math.Abs(full-area)>Math.Max(1e-9,full*1e-6))
                throw CadMessage.Failure("Kernel.ExtendFaceTrimmed",$"Face {f+1} is trimmed; free-boundary extend needs faces bounded by their four iso-lines.",f+1);
        }
        var free=new int[faceCount];var shared=new int[faceCount];
        for(int i=0;i<adjacency.Items.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            using var edge=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[i]);
            if(global::OCCT.BRep_Tool.Degenerated(edge))continue;
            var owners=adjacency.GetAncestorIndices(i);
            foreach(int f in owners.Span)
            {
                using var face=global::OCCT.TopoDSFunctions.Face(adjacency.Ancestors[f]);
                if(global::OCCT.BRep_Tool.IsClosed(edge,face))continue;
                double first=0,last=0;
                using var pcurve=global::OCCT.BRep_Tool.CurveOnSurface(edge,face,ref first,ref last);
                if(pcurve.IsNull())throw CadMessage.Failure("Kernel.SheetEdgeNoCurveOnFace","A sheet edge has no curve on its face.");
                using var mid=pcurve.Value((first+last)/2);
                var (u1,u2,v1,v2)=bounds[f];double tu=Math.Max(1e-9,(u2-u1)*1e-6),tv=Math.Max(1e-9,(v2-v1)*1e-6);
                int side=Math.Abs(mid.X()-u1)<=tu?1:Math.Abs(mid.X()-u2)<=tu?2:Math.Abs(mid.Y()-v1)<=tv?4:Math.Abs(mid.Y()-v2)<=tv?8:0;
                if(side==0)throw CadMessage.Failure("Kernel.ExtendFaceEdgeInsideDomain",$"Face {f+1} has an edge inside its UV domain; free-boundary extend needs untrimmed faces.",f+1);
                if(owners.Length==1)free[f]|=side;else shared[f]|=side;
            }
        }
        var faces=new List<Shape>();
        using var builder=new global::OCCT.BRep_Builder();var compound=new global::OCCT.TopoDS_Compound();
        try
        {
            builder.MakeCompound(compound);int extendedSides=0;
            for(int f=0;f<faceCount;f++)
            {
                int sides=free[f]&~shared[f];
                using var face=global::OCCT.TopoDSFunctions.Face(adjacency.Ancestors[f]);
                if(sides==0){var copy=face.Clone();faces.Add(copy);builder.Add(compound,copy);continue;}
                var extended=new global::OCCT.TopoDS_Face();
                global::OCCT.BRepLib.ExtendFace(face,length,(sides&1)!=0,(sides&2)!=0,(sides&4)!=0,(sides&8)!=0,extended);
                if(extended.IsNull()||FaceArea(extended)<=FaceArea(face)*(1+1e-9))
                {extended.Dispose();throw CadMessage.Failure("Kernel.FaceCannotExtendFreeSides",$"Face {f+1} cannot be extended on its free sides.",f+1);}
                faces.Add(extended);builder.Add(compound,extended);extendedSides+=System.Numerics.BitOperations.PopCount((uint)sides);
            }
            if(extendedSides==0)throw CadMessage.Failure("Kernel.NoFaceSideOnFreeBoundary","No face side lies wholly on the sheet's free boundary.");
            token.ThrowIfCancellationRequested();
            var rebuilt=Rebuilt([..Enumerable.Range(0,faceCount).Select(f=>adjacency.Ancestors[f])],faces);
            try
            {
                if(faceCount==1)
                {
                    diagnostics.Add(new("SURFACE.EXTEND",$"Extended {extendedSides} free face sides of {faceCount} faces by {length:g6} mm."));
                    var single=rebuilt;rebuilt=null;return single.Map(faces[0].Clone());
                }
                var sewn=SewTraced([compound],Math.Max(1e-6,length*1e-7),false,[],token,out var sewing);
                diagnostics.Add(new("SURFACE.EXTEND",$"Extended {extendedSides} free face sides of {faceCount} faces by {length:g6} mm."));
                var all=rebuilt.Then(sewing);rebuilt=null;return all.Map(sewn);
            }
            finally{rebuilt?.Dispose();}
        }
        finally{compound.Dispose();foreach(var face in faces)face.Dispose();}
    }

    /// <summary>Largest accepted angle (radians, ≈ 2°) between the patch and the sheet along a G1/G2 boundary.</summary>
    private const double MaxFillTangencyError=0.035;

    private static Shape Fill(Shape sheet,int index,int continuity,List<CadDiagnostic> diagnostics,CancellationToken token)
    {using var mapped=FillMapped(sheet,index,continuity,diagnostics,token);return new Shape(mapped.Shape);}
    /// <summary>The patch is new; the sheet's own members follow the sewing records.</summary>
    private static MappedShape FillMapped(Shape sheet,int index,int continuity,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        if(Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)throw CadMessage.Failure("Kernel.FillNeedsOpenSheet","Fill needs an open sheet, not a solid.");
        var wires=FreeBoundaryWires(sheet);
        try
        {
            var ordered=wires.OrderByDescending(w=>w.InspectProperties(MassPropertyKind.Length).Mass).ToArray();
            if(index>=ordered.Length)throw CadMessage.Failure("Kernel.FillBoundaryOutOfRange",$"The sheet has {ordered.Length} closed free boundaries; choose 0 to {Math.Max(0,ordered.Length-1)}.",ordered.Length,Math.Max(0,ordered.Length-1));
            var edges=ordered[index].GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
            try
            {
                using var filling=new global::OCCT.BRepOffsetAPI_MakeFilling();
                using var adjacency=continuity>0?sheet.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE):null;
                // BRepFill_Filling passes the enum value straight on as the plate constraint order 0..2, so curvature (G2) is value 2 (GeomAbs_C1).
                var order=continuity switch{2=>global::OCCT.GeomAbs_Shape.GeomAbs_C1,1=>global::OCCT.GeomAbs_Shape.GeomAbs_G1,_=>global::OCCT.GeomAbs_Shape.GeomAbs_C0};
                foreach(var member in edges)
                {
                    using var edge=global::OCCT.TopoDSFunctions.Edge(member);
                    if(adjacency is null){filling.Add(edge,global::OCCT.GeomAbs_Shape.GeomAbs_C0);continue;}
                    using var support=global::OCCT.TopoDSFunctions.Face(adjacency.Ancestors[SupportFace(adjacency,member)]);
                    filling.Add(edge,support,order,true);
                }
                token.ThrowIfCancellationRequested();
                using(var progress=new global::OCCT.Message_ProgressRange())filling.Build(progress);
                if(!filling.IsDone())throw CadMessage.Failure("Kernel.FreeBoundaryNotFilled","The free boundary could not be filled.");
                using var patch=filling.Shape();
                string tangency=continuity>0?$", G1 angle {filling.G1Error()*180/Math.PI:g3}°":"";
                string curvature=continuity>1?$", G2 {filling.G2Error():g3}":"";
                // The plate patch deforms an initial plane along its normal, so it cannot meet every tangency (e.g. a vertical
                // tube wall); a fill that misses the requested continuity is refused instead of committed as G0.
                if(continuity>0&&filling.G1Error()>MaxFillTangencyError)
                    throw CadMessage.Failure("Kernel.FillTangencyNotMet",$"The fill cannot meet tangency with the sheet here (angle error {filling.G1Error()*180/Math.PI:0.#}°); use G0 or a less steep boundary.",filling.G1Error()*180/Math.PI);
                diagnostics.Add(new("SURFACE.FILL",$"Filled boundary {index} of {ordered.Length} with {(continuity==0?"G0":continuity==1?"G1":"G2")} constraints (G0 deviation {filling.G0Error():g3} mm{tangency}{curvature})."));
                return SewMapped([sheet,patch],Math.Max(1e-6,filling.G0Error()*2+1e-6),false,diagnostics,token);
            }
            finally{foreach(var edge in edges)edge?.Dispose();}
        }
        finally{foreach(var wire in wires)wire?.Dispose();}
    }

    /// <summary>
    /// Closed wires of the sheet's own free edges: edges bounding exactly one face, other than seams and degenerate edges,
    /// grouped by shared vertices. Using the sheet's edges keeps their support faces for tangent fills.
    /// </summary>
    private static Shape[] FreeBoundaryWires(Shape sheet)=>FreeBoundaryWires(sheet,null);
    /// <summary>The same wires; <paramref name="members"/> gets, wire by wire, the full topology indices of its edges in the sheet.</summary>
    private static Shape[] FreeBoundaryWires(Shape sheet,List<int[]>? members)
    {
        using var adjacency=sheet.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var free=new List<int>();
        for(int i=0;i<adjacency.Items.Count;i++)
        {
            var faces=adjacency.GetAncestorIndices(i);if(faces.Length!=1)continue;
            using var edge=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[i]);
            if(global::OCCT.BRep_Tool.Degenerated(edge))continue;
            using var face=global::OCCT.TopoDSFunctions.Face(adjacency.Ancestors[faces.Span[0]]);
            if(global::OCCT.BRep_Tool.IsClosed(edge,face))continue;
            free.Add(i);
        }
        if(free.Count>4096)throw CadMessage.Failure("Kernel.FillTooManyFreeEdges","The sheet has too many free edges to fill.");
        var vertices=free.ToDictionary(i=>i,i=>adjacency.Items[i].GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX));
        bool Shares(int a,int b)=>vertices[a].Any(x=>vertices[b].Any(y=>x.IsSame(y)));
        var wires=new List<Shape>();
        try
        {
            var left=new List<int>(free);
            while(left.Count>0)
            {
                // Add edges in connected order so every Add touches the wire built so far.
                var added=new List<int>{left[0]};left.RemoveAt(0);
                using var maker=new global::OCCT.BRepBuilderAPI_MakeWire();
                using(var first=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[added[0]]))maker.Add(first);
                for(int next;(next=left.FindIndex(e=>added.Any(a=>Shares(a,e))))>=0;)
                {
                    using var edge=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[left[next]]);
                    maker.Add(edge);added.Add(left[next]);left.RemoveAt(next);
                }
                if(!maker.IsDone())continue;
                var wire=maker.Wire();
                if(!global::OCCT.BRep_Tool.IsClosed(wire)){wire.Dispose();continue;}
                wires.Add(wire);
                members?.Add([..added.Select(i=>NativeTopologyEditing.FindTopologyIndex(sheet,adjacency.Items[i]))]);
            }
            return [..wires];
        }
        catch{foreach(var wire in wires)wire.Dispose();throw;}
        finally{foreach(var list in vertices.Values)foreach(var vertex in list)vertex?.Dispose();}
    }

    /// <summary>The single sheet face bounded by a free-boundary edge. Free-bound analysis may hand back rebuilt edges,
    /// so an edge that is not the same topology is matched by its midpoint and length.</summary>
    private static int SupportFace(TopologyAdjacency adjacency,Shape member)
    {
        int match=-1;
        for(int i=0;i<adjacency.Items.Count&&match<0;i++)if(adjacency.Items[i].IsSame(member))match=i;
        if(match<0)
        {
            using var edge=global::OCCT.TopoDSFunctions.Edge(member);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);
            using var mid=curve.Value((curve.FirstParameter()+curve.LastParameter())/2);
            using var vertexMaker=new global::OCCT.BRepBuilderAPI_MakeVertex(mid);using var vertex=vertexMaker.Shape();
            double length=member.InspectProperties(MassPropertyKind.Length).Mass;
            for(int i=0;i<adjacency.Items.Count&&match<0;i++)
            {
                var candidate=adjacency.Items[i];
                if(adjacency.GetAncestorIndices(i).Length!=1||Math.Abs(candidate.InspectProperties(MassPropertyKind.Length).Mass-length)>1e-6*Math.Max(1,length))continue;
                using var distance=new global::OCCT.BRepExtrema_DistShapeShape(vertex,candidate);
                if(distance.IsDone()&&distance.NbSolution()>0&&distance.Value()<=1e-6*Math.Max(1,length))match=i;
            }
        }
        if(match<0)throw CadMessage.Failure("Kernel.FreeEdgeNoSupportingFace","A free-boundary edge has no supporting face for a tangent fill.");
        var faces=adjacency.GetAncestorIndices(match);
        if(faces.Length!=1)throw CadMessage.Failure("Kernel.FreeEdgeMustBoundOneFace","A free-boundary edge must bound exactly one sheet face.");
        return faces.Span[0];
    }

    private static Shape Repair(Shape source,double precision,List<CadDiagnostic> diagnostics,CancellationToken token)
    {using var mapped=RepairMapped(source,precision,diagnostics,token);return new Shape(mapped.Shape);}
    private static MappedShape RepairMapped(Shape source,double precision,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        var fixer=global::OCCT.Handle_ShapeFix_Shape.Create(source);
        try{var healed=Repaired(fixer,source,precision,diagnostics,token);var context=fixer.Context();return new MappedShape(healed,s=>[context.Apply(s)]).Owns(context,fixer);}
        catch{fixer.Dispose();throw;}
    }
    private static Shape Repaired(global::OCCT.Handle_ShapeFix_Shape fixer,Shape source,double precision,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        static (int Faces,int Edges,bool Valid) Census(Shape shape)=>(Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE),
            Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE),NativeBrep.IsValid(shape));
        var before=Census(source);
        fixer.SetPrecision(precision);fixer.SetMaxTolerance(Math.Max(precision,precision*10));
        token.ThrowIfCancellationRequested();
        bool changed;
        using(var progress=new global::OCCT.Message_ProgressRange())changed=fixer.Perform(progress);
        var fixedShape=fixer.Shape();
        var after=Census(fixedShape);
        diagnostics.Add(new("SURFACE.REPAIR",$"Repair {(changed?"changed":"did not change")} the shape: valid {before.Valid}→{after.Valid}, faces {before.Faces}→{after.Faces}, edges {before.Edges}→{after.Edges}."));
        if(!after.Valid){fixedShape.Dispose();throw CadMessage.Failure("Kernel.RepairCouldNotMakeValid","Repair could not make the shape valid at this precision.");}
        return fixedShape;
    }
}
