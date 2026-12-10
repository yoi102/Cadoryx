using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Drawing dimensions, geometric tolerances and datums as semantic PMI on the exported solids. Only annotations that belong to one body whose
/// exported faces are proved to be the dimensioned ones are written; the others are reported with the reason.
/// </summary>
internal static class ExchangePmi
{
    internal sealed record Item(XdePmi Pmi,BodyId Body,int First,int? Second,ImmutableArray<(string Name,int Face)> DatumFaces);
    internal sealed record Plan(ImmutableArray<Item> Items,ImmutableArray<string> Skipped);

    internal static Plan Collect(DocumentSnapshot snapshot)
    {
        var items=ImmutableArray.CreateBuilder<Item>();var skipped=ImmutableArray.CreateBuilder<string>();var seen=new HashSet<string>();
        void Add(Item item)
        {
            // One feature drawn on several sheets is one annotation of the model.
            if(seen.Add($"{item.Body} {item.First} {item.Second} {item.Pmi} {string.Join(",",item.DatumFaces)}"))items.Add(item);
        }
        foreach(var sheet in snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id))
        {
            void Skip(string what,string why)=>skipped.Add($"{sheet.Name}: {what}: {why}");
            foreach(var d in sheet.Dimensions)
            {
                string what=$"dimension {d.Kind} {d.Value:0.###}";
                XdePmiKind? kind=d.Kind switch{DrawingMeasureKind.Length or DrawingMeasureKind.Horizontal or DrawingMeasureKind.Vertical=>XdePmiKind.Length,DrawingMeasureKind.Angle=>XdePmiKind.Angle,
                    DrawingMeasureKind.Radius=>XdePmiKind.Radius,DrawingMeasureKind.Diameter=>XdePmiKind.Diameter,_=>null};
                if(d.StaleReason is not null){Skip(what,"stale");continue;}
                if(kind is null){Skip(what,d.Kind==DrawingMeasureKind.ArcLength?"STEP PMI has no arc length size":"an ordinate is a drawing coordinate, not a size of the model");continue;}
                if(d.Hole is not null){Skip(what,"a hole callout is written as its diameter only");}
                if(d.Second is {} second&&(second.BodyId!=d.First.BodyId||!second.Path.Equals(d.First.Path))){Skip(what,"between two instances or bodies");continue;}
                if(d.Fit is {} joined&&joined.Contains('/')){Skip(what,"a joined fit belongs to two parts; the size is written without it");}
                bool tolerated=d.UpperTolerance!=0||d.LowerTolerance!=0;
                // A distance that is not square to both planes has no place between two faces.
                if(kind==XdePmiKind.Length&&(d.First.Geometry!=AssemblyDatumGeometry.PlaneFace||d.Second!.Geometry!=AssemblyDatumGeometry.PlaneFace)){Skip(what,"only distances between two planes are written");continue;}
                if(d.First.Geometry==AssemblyDatumGeometry.CircleEdge||d.Second?.Geometry==AssemblyDatumGeometry.CircleEdge){Skip(what,"only faces are written");continue;}
                Add(new(new(kind.Value,d.Value,tolerated?d.UpperTolerance:null,tolerated?-d.LowerTolerance:null,d.Fit is {} fit&&!fit.Contains('/')?Class(fit):null),
                    d.First.BodyId,d.First.FullTopologyIndex,d.Second?.FullTopologyIndex,[]));
            }
            foreach(var datum in sheet.DatumSymbols)
            {
                string what=$"datum {datum.Name}";
                if(datum.StaleReason is not null){Skip(what,"stale");continue;}
                if(datum.Source.Kind!=TopologyKind.Face){Skip(what,"only faces are written");continue;}
                Add(new(new(XdePmiKind.Datum,0,Name:datum.Name),datum.Source.BodyId,datum.Source.FullTopologyIndex,null,[]));
            }
            foreach(var frame in sheet.ControlFrames)
            {
                string what=$"tolerance {frame.Characteristic} {frame.ToleranceMm:0.###}";
                if(frame.StaleReason is not null){Skip(what,"stale");continue;}
                if(frame.Source.Kind!=TopologyKind.Face){Skip(what,"only faces are written");continue;}
                if(frame.OrderedDatumGroups.Any(g=>g.References.Length!=1||g.References.Any(r=>r.BoundaryCondition!=DrawingMaterialCondition.None)))
                {Skip(what,"common datums and datum material boundaries are not written");continue;}
                var datums=frame.OrderedDatumGroups.Select(g=>sheet.DatumSymbols.Single(s=>s.Id==g.References[0].Id)).ToArray();
                if(datums.Any(s=>s.Source.BodyId!=frame.Source.BodyId||!s.Source.Path.Equals(frame.Source.Path)||s.Source.Kind!=TopologyKind.Face)){Skip(what,"its datums are on another body");continue;}
                Add(new(new(XdePmiKind.GeometricTolerance,frame.ToleranceMm,Name:frame.Characteristic switch
                    {
                        DrawingGeometricCharacteristic.Circularity=>"CircularityOrRoundness",DrawingGeometricCharacteristic.ProfileLine=>"ProfileOfLine",
                        DrawingGeometricCharacteristic.ProfileSurface=>"ProfileOfSurface",var other=>other.ToString()
                    },DiameterZone:frame.DiameterZone,MaterialCondition:frame.MaterialCondition switch{DrawingMaterialCondition.Maximum=>"M",DrawingMaterialCondition.Least=>"L",_=>"None"})
                    {Datums=[..datums.Select(s=>s.Name)]},frame.Source.BodyId,frame.Source.FullTopologyIndex,null,[..datums.Select(s=>(s.Name,s.Source.FullTopologyIndex))]));
            }
            // 2026-12-10: a sheet note is text of the drawing; STEP PMI here carries sizes, tolerances and datums of the model only.
            foreach(var note in sheet.SheetNotes)
                Skip($"note \"{(note.Text.Length>40?note.Text[..40]+"…":note.Text).Replace('\n',' ')}\"","sheet notes are drawing text and are not written as PMI");
        }
        return new(items.ToImmutable(),skipped.ToImmutable());
    }
    // js is written like its name in STEP.
    private static string Class(string fit)=>fit;

    /// <summary>Writes the planned items of each exported body; returns what was written.</summary>
    internal static ImmutableArray<XdePmi> Write(XdeDocument native,DocumentSnapshot snapshot,IAssetStore assets,Plan plan,IReadOnlyDictionary<BodyId,XdeLabel> labels,ImmutableArray<string>.Builder skipped)
    {
        var written=ImmutableArray.CreateBuilder<XdePmi>();
        foreach(var group in plan.Items.GroupBy(i=>i.Body))
        {
            if(!labels.TryGetValue(group.Key,out var label)){foreach(var i in group)skipped.Add($"{i.Pmi}: its body is not exported");continue;}
            using var source=OcctGeometryBridge.ReadShape(snapshot.Bodies[group.Key].Geometry,assets);using var sourceMap=TopologySnapshot.Create(source);
            using var exported=label.Shape;using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            global::OCCT.TopExp.MapShapes(exported,members);
            Shape? Member(int index)
            {
                if(index>=sourceMap.Topology.Count||members.Extent()!=sourceMap.Topology.Count)return null;
                using var original=sourceMap.CopySubshape(sourceMap.Select(index));var member=members.FindKey(index+1);
                if(Same(original,member))return member;
                member.Dispose();return null;
            }
            // Features before the tolerances that refer to them.
            foreach(var item in group.OrderBy(i=>i.Pmi.Kind==XdePmiKind.GeometricTolerance))
            {
                using var first=Member(item.First);using var second=item.Second is {} index?Member(index):null;
                if(first is null||item.Second is not null&&second is null){skipped.Add($"{item.Pmi}: the exported face could not be proved to be the dimensioned one");continue;}
                if(item.Pmi.Kind==XdePmiKind.Datum){native.AddDatum(label.Entry,first,item.Pmi.Name!);written.Add(item.Pmi);continue;}
                if(item.Pmi.Kind!=XdePmiKind.GeometricTolerance){native.AddDimension(label.Entry,first,second,item.Pmi);written.Add(item.Pmi);continue;}
                var datums=item.DatumFaces.Select(d=>(d.Name,Shape:Member(d.Face))).ToArray();
                try
                {
                    if(datums.Any(d=>d.Shape is null)){skipped.Add($"{item.Pmi}: a datum face could not be proved");continue;}
                    native.AddGeometricTolerance(label.Entry,first,item.Pmi,[..datums.Select(d=>(d.Name,d.Shape!,label.Entry))]);written.Add(item.Pmi);
                }
                finally{foreach(var d in datums)d.Shape?.Dispose();}
            }
        }
        return written.ToImmutable();
    }
    private static bool Same(Shape a,Shape b)
    {
        if(a.ShapeType()!=b.ShapeType()||a.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
        using var fa=global::OCCT.TopoDSFunctions.Face(a);using var fb=global::OCCT.TopoDSFunctions.Face(b);
        if(fa.GetFaceSurfaceSnapshot().SurfaceType!=fb.GetFaceSurfaceSnapshot().SurfaceType)return false;
        var pa=fa.InspectProperties(MassPropertyKind.Area);var pb=fb.InspectProperties(MassPropertyKind.Area);
        double scale=Math.Max(1,Math.Abs(pa.Mass));
        return Math.Abs(pa.Mass-pb.Mass)<=1e-7*scale&&double.Hypot(double.Hypot(pa.CenterOfMass.X-pb.CenterOfMass.X,pa.CenterOfMass.Y-pb.CenterOfMass.Y),pa.CenterOfMass.Z-pb.CenterOfMass.Z)<=1e-6*Math.Max(1,Math.Sqrt(scale));
    }
}
