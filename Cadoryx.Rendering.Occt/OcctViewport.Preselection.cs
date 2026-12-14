using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Rendering;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Rendering.Occt;

/// <summary>A face or edge selected in the view at the face or edge level, as exact topology of its body; an edge also names a face next to it.</summary>
public sealed record SubshapePick(OccurrencePath Path,BodyId Body,int FullTopologyIndex,string Fingerprint,TopologyKind Kind,string AdapterVersion,int? AdjacentFace);

public sealed partial class OcctViewport
{
    /// <summary>More selected faces or edges than this are only counted (a window over a large model would map them all).</summary>
    public const int MaxSubshapePicks=500;

    /// <summary>
    /// P9 (2026-12-09): the faces or edges now selected at the face or edge level, as the exact topology of their bodies, for a fillet,
    /// chamfer, shell or draft started after them. Faces and edges of a body shown from an imported source with its own styles are left out:
    /// that shape is not the body's own BRep.
    /// </summary>
    public IReadOnlyList<SubshapePick> ReadSelectedSubshapes()
    {
        if(reviewSelectionLevel==CadSelectionLevel.Entity||selectionKind is not null||assemblyDatumSelection is not null||MeasuresGeometry)return [];
        var picked=viewer.GetSelectedItems();
        try
        {
            if(picked.Count==0||picked.Count>MaxSubshapePicks)return [];
            bool binding=exactSelectionSource is not null||UsesMeasurementBinding;
            var result=new List<SubshapePick>(picked.Count);
            foreach(var item in picked)
            {
                Entry? entry=null;KeyValuePair<(OccurrencePath,BodyId),Entry>? key=null;
                foreach(var pair in entries)if(ReferenceEquals(pair.Value.Presentation,item.Presentation)){entry=pair.Value;key=pair;break;}
                if(entry is null||key is not {} found)continue;
                if(!binding&&entry.Geometry.Label is not null)continue;
                var table=entry.Geometry.Subshapes(binding);
                int index=table.IndexOf(item.Shape);
                if(index<0)continue;
                var kind=table.Kinds[index];
                if(kind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))continue;
                bool edge=kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
                result.Add(new(found.Key.Item1,found.Key.Item2,index,table.Fingerprint,edge?TopologyKind.Edge:TopologyKind.Face,
                    OcctGeometryKernel.HistoryAdapterVersion,edge&&table.AdjacentFace(index) is var face&&face>=0?face:null));
            }
            return result;
        }
        catch(Exception failure)when(failure is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.WriteLine($"Selected faces and edges could not be mapped: {failure.Message}");
            return [];
        }
        finally{foreach(var item in picked)item?.Dispose();}
    }

    /// <summary>Every face or edge detected under a client pixel (nearest first), with its detected rank for occluded "Select other".</summary>
    public IReadOnlyList<(SubshapePick Pick,int DetectedRank)> SubshapesAt(int x,int y)
    {
        if(reviewSelectionLevel==CadSelectionLevel.Entity||selectionKind is not null||assemblyDatumSelection is not null||MeasuresGeometry)return [];
        var detected=viewer.DetectAllShapesAt(x,y);
        try
        {
            bool binding=exactSelectionSource is not null||UsesMeasurementBinding;
            var result=new List<(SubshapePick,int)>();
            var seen=new HashSet<(OccurrencePath,BodyId,int,TopologyKind)>();
            for(int rank=0;rank<detected.Count;rank++)
            {
                var item=detected[rank];
                Entry? entry=null;KeyValuePair<(OccurrencePath,BodyId),Entry>? key=null;
                foreach(var pair in entries)if(ReferenceEquals(pair.Value.Presentation,item.Presentation)){entry=pair.Value;key=pair;break;}
                if(entry is null||key is not {} found)continue;
                if(!binding&&entry.Geometry.Label is not null)continue;
                var table=entry.Geometry.Subshapes(binding);
                int index=table.IndexOf(item.Shape);
                if(index<0)continue;
                var shapeKind=table.Kinds[index];
                if(shapeKind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))continue;
                bool edge=shapeKind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
                var kind=edge?TopologyKind.Edge:TopologyKind.Face;
                if(!seen.Add((found.Key.Item1,found.Key.Item2,index,kind)))continue;
                result.Add((new(found.Key.Item1,found.Key.Item2,index,table.Fingerprint,kind,
                    OcctGeometryKernel.HistoryAdapterVersion,edge&&table.AdjacentFace(index) is var face&&face>=0?face:null),rank));
            }
            SuppressHover();
            return result;
        }
        catch(Exception failure)when(failure is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.WriteLine($"Occluded subshapes could not be mapped: {failure.Message}");
            return [];
        }
        finally{foreach(var item in detected)item?.Dispose();}
    }

    /// <summary>
    /// Selects a specific occluded face/edge detected at <paramref name="x"/>,<paramref name="y"/> by rank; with <paramref name="toggle"/>
    /// adds it to the faces or edges chosen or takes it out (the "Select other" menu's check marks).
    /// </summary>
    public bool SelectSubshapeAt(int x,int y,int detectedRank,bool toggle=false)
    {
        bool ok=viewer.SelectDetectedAt(x,y,detectedRank,toggle);
        SuppressHover();
        return ok;
    }

    /// <summary>
    /// P10 (2026-12-09): the body under the pixel and the model point there, in the view's (world) coordinates and in the body's own; null
    /// over empty space. The point lies on the meshed body, near its exact face.
    /// </summary>
    public (OccurrencePath Path,BodyId Body,Vector3d World,Vector3d Local)? BodyPointAt(int x,int y)
    {
        try
        {
            if(viewer.PointUnderCursor(x,y) is not {} point)return null;
            using var detected=viewer.GetDetectedItem();
            SuppressHover();
            if(detected is null)return null;
            foreach(var pair in entries)
            {
                if(!ReferenceEquals(pair.Value.Presentation,detected.Presentation))continue;
                var world=new Vector3d(point.X,point.Y,point.Z);
                return (pair.Key.Item1,pair.Key.Item2,world,pair.Value.Item.WorldTransform.Inverse().Apply(world));
            }
            return null;
        }
        catch(Exception failure)when(failure is not OutOfMemoryException)
        {System.Diagnostics.Trace.WriteLine($"No body point under the pointer: {failure.Message}");return null;}
    }

    /// <summary>The full topology map of a body's shape: index of a subshape, its kind, the fingerprint, and the first face of each edge.</summary>
    private sealed class SubshapeTable : IDisposable
    {
        private readonly global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher members=new();
        private int[]? adjacentFaces;
        public string Fingerprint {get;}
        public global::OCCT.TopAbs_ShapeEnum[] Kinds {get;}
        public SubshapeTable(Shape shape)
        {
            try
            {
                using(var map=TopologySnapshot.Create(shape)){Fingerprint=map.Fingerprint;Kinds=map.Topology.Select(t=>t.Kind).ToArray();}
                global::OCCT.TopExp.MapShapes(shape,members);
                if(members.Extent()!=Kinds.Length)throw new InvalidOperationException("The topology map and the snapshot differ.");
            }
            catch{members.Dispose();throw;}
        }
        /// <summary>Zero-based index of the subshape, by identity or by its only partner (another location of the same shape); −1 if foreign.</summary>
        public int IndexOf(Shape selected)
        {
            int found=members.FindIndex(selected);
            if(found>0)return found-1;
            int partner=-1;
            for(int index=1;index<=members.Extent();index++)
            {
                using var member=members.FindKey(index);
                if(!member.IsPartner(selected))continue;
                if(partner>=0)return -1;
                partner=index-1;
            }
            return partner;
        }
        public int AdjacentFace(int edge)
        {
            if(adjacentFaces is null)
            {
                var faces=new int[Kinds.Length];Array.Fill(faces,-1);
                for(int index=1;index<=members.Extent();index++)
                {
                    if(Kinds[index-1]!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)continue;
                    using var face=members.FindKey(index);
                    using var explorer=new global::OCCT.TopExp_Explorer(face,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
                    for(;explorer.More();explorer.Next())
                    {
                        using var current=explorer.Current();
                        int at=members.FindIndex(current)-1;
                        if(at>=0&&faces[at]<0)faces[at]=index-1;
                    }
                }
                adjacentFaces=faces;
            }
            return edge>=0&&edge<adjacentFaces.Length?adjacentFaces[edge]:-1;
        }
        public void Dispose()=>members.Dispose();
    }
}
