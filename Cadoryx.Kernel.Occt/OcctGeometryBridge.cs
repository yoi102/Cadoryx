using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.NativeOcct;
using Shape = OCCT.TopoDS_Shape;
using System.Diagnostics;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;

namespace Cadoryx.Kernel.Occt;

/// <summary>Only native adapters use this bridge. Each read constructs an independent native graph.</summary>
public static partial class OcctGeometryBridge
{
    public readonly record struct ShapeStoreTiming(double TopologyMs,double ValidityMs,double BoundsMs,
        double VolumeMs,double WriteMs,double StageMs);
    public static Shape ReadShape(GeometryAssetRef geometry,IAssetStore assets)
    {
        geometry.Validate();
        if(geometry.SerializedOccurrences is not null)
        {
            using var graph=ReadOccurrenceShape(geometry,assets);
            // Resolve creates a separate native root handle before the query owner is released.
            return graph.Resolve([]);
        }
        if(geometry.SerializedReferences is not null)
        {
            var graph=ReadReferencedShape(geometry,assets);
            // Transfer the root to the caller. Members own separate handles into this same graph.
            try
            {
                foreach(var member in graph.Members)
                    try{member?.Dispose();}catch(Exception){}
                return graph.Root;
            }
            catch{graph.Root?.Dispose();throw;}
        }
        using var lease=assets.Acquire(geometry.AssetId);using var files=new KernelFiles();
        var format=geometry.Format??AssetFormatPolicy.Inspect(lease.Content.Span);
        AssetFormatPolicy.RequireBRep(format);AssetFormatPolicy.VerifyPayload(format,lease.Content.Span);
        var path=files.PathFor("input.brep");File.WriteAllBytes(path,lease.Content.ToArray());
        return NativeBrep.Read(path);
    }
    /// <summary>Root and members belong to this one decoded graph. File import never proves original capture.</summary>
    public static BrepReferenceRestoreResult ReadReferencedShape(GeometryAssetRef geometry,IAssetStore assets)
    {
        geometry.Validate();var references=geometry.SerializedReferences??throw CadMessage.Failure("Kernel.NoStoredReferenceEvidence","No stored native reference evidence; explicitly select the current graph.");
        using var boundary=assets.Acquire(geometry.AssetId);using var table=assets.Acquire(references.TableAssetId);
        var referenceFormat=references.Format??AssetFormatPolicy.Inspect(table.Content.Span);
        AssetFormatPolicy.RequireReferenceTable(referenceFormat);AssetFormatPolicy.VerifyPayload(referenceFormat,table.Content.Span);
        var format=geometry.Format??AssetFormatPolicy.Inspect(boundary.Content.Span);
        AssetFormatPolicy.RequireBRep(format);AssetFormatPolicy.VerifyPayload(format,boundary.Content.Span);
        SerializedReferenceAssetPolicy.VerifyBinding(boundary.Content.Span,table.Content.Span);
        return BrepReferenceSnapshot.Open(boundary.Content.Span,table.Content.Span).Restore();
    }
    public static int FindDecodedReferenceIndex(BrepReferenceRestoreResult graph,int referenceIndex)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if((uint)referenceIndex>=(uint)graph.Members.Count)throw new ArgumentOutOfRangeException(nameof(referenceIndex));
        int actual=NativeTopologyEditing.FindTopologyIndex(graph.Root,graph.Members[referenceIndex]);
        if(actual<0||actual!=graph.Report.Rows[referenceIndex].DecodedTopologyIndex)
            throw CadMessage.Failure("Kernel.StoredReferenceNotInRoot","Stored reference is not an actual member of this decoded root.");
        return actual;
    }
    public static BrepOccurrenceRestoreResult ReadOccurrenceShape(GeometryAssetRef geometry,IAssetStore assets,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();geometry.Validate();
        var occurrences=geometry.SerializedOccurrences??throw CadMessage.Failure("Kernel.NoStoredOccurrenceGraph","No complete stored current occurrence graph; explicitly select current geometry.");
        using var boundary=assets.Acquire(geometry.AssetId);using var table=assets.Acquire(occurrences.TableAssetId);
        var format=geometry.Format??AssetFormatPolicy.Inspect(boundary.Content.Span);
        AssetFormatPolicy.RequireBRep(format);AssetFormatPolicy.VerifyPayload(format,boundary.Content.Span);
        var tableFormat=occurrences.Format??AssetFormatPolicy.Inspect(table.Content.Span);
        AssetFormatPolicy.RequireOccurrenceTable(tableFormat);AssetFormatPolicy.VerifyPayload(tableFormat,table.Content.Span);
        SerializedOccurrenceAssetPolicy.VerifyBinding(boundary.Content.Span,table.Content.Span);
        return BrepOccurrenceSnapshot.Open(boundary.Content.Span,table.Content.Span,token).Restore(token);
    }
    /// <summary>Explicit current selection only. Context labels guard freshness; actual paths are verified by the native decoder.</summary>
    public static Shape ResolveCurrentOccurrence(Cadoryx.Db.DocumentSnapshot current,DocumentId expectedDocument,BodyId body,
        GeometryAssetRef expected,IReadOnlyList<int> path,IAssetStore assets,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();expected.Validate();
        if(current.Id!=expectedDocument||!current.Bodies.TryGetValue(body,out var selected)||selected.Geometry!=expected||
            selected.Producer is {} producer&&(!current.Features.TryGetValue(producer,out var feature)||feature.IsStale||feature.IsSuppressed))
            throw CadMessage.Failure("Kernel.OccurrenceSelectionStale","Occurrence selection is foreign or stale; select the current body explicitly.");
        using var graph=ReadOccurrenceShape(expected,assets,token);var member=graph.Resolve(path);
        try{token.ThrowIfCancellationRequested();return member;}catch{member?.Dispose();throw;}
    }
    /// <summary>The primary BRep and complete table are produced by one native Capture. No proof flag is persisted.</summary>
    public static GeometryResult StoreShapeWithOccurrences(Shape shape,IAssetStore assets,CancellationToken token=default,
        Action<BrepOccurrenceReport>? captureEvidence=null)
    {
        token.ThrowIfCancellationRequested();var snapshot=BrepOccurrenceSnapshot.Capture(shape,token);
        return StoreCapturedOccurrences(shape,snapshot,assets,token,captureEvidence);
    }
    /// <summary>Optional current-path evidence for already valid geometry. Only capture rejection permits
    /// ordinary geometry; asset staging, callbacks, disposal and cancellation failures still propagate.</summary>
    public static GeometryResult StoreShapeWithPreferredOccurrences(Shape shape,IAssetStore assets,CancellationToken token=default,
        Action<BrepOccurrenceReport>? captureEvidence=null)
    {
        ArgumentNullException.ThrowIfNull(shape);ArgumentNullException.ThrowIfNull(assets);token.ThrowIfCancellationRequested();
        if(!NativeBrep.IsValid(shape))throw CadMessage.Failure("Kernel.InvalidGeometryNoCaptureFallback","Cannot retain invalid geometry as an occurrence capture fallback.");
        BrepOccurrenceSnapshot snapshot;
        try{snapshot=BrepOccurrenceSnapshot.Capture(shape,token);}
        catch(ArgumentException error)
        {
            // SDK26 uses InvalidArgument for bounded row/depth/byte rejection. It also
            // covers other capture rejections, so preserve the actual reason and do not
            // label every rejection as a budget failure or publish a partial table.
            token.ThrowIfCancellationRequested();using var ordinary=StoreShape(shape,assets);
            token.ThrowIfCancellationRequested();return new(ordinary.Geometry,GeometryAssetLease.Acquire(ordinary.Geometry,assets),
                [new("MODELING.OCCURRENCE_CAPTURE_UNAVAILABLE","Complete current occurrence capture was unavailable: "+error.Message+
                    " Geometry was retained without an occurrence table; explicitly select its decoded graph.")]);
        }
        return StoreCapturedOccurrences(shape,snapshot,assets,token,captureEvidence);
    }
    private static GeometryResult StoreCapturedOccurrences(Shape shape,BrepOccurrenceSnapshot snapshot,IAssetStore assets,
        CancellationToken token,Action<BrepOccurrenceReport>? captureEvidence)
    {
        // Both callers capture this actual shape once immediately before entering.
        // The primary boundary and table remain from that same snapshot; metadata
        // serialization is temporary and is never used as the table's boundary.
        using var metadata=StoreShape(shape,assets);IAssetLease? boundary=null,table=null;
        try
        {
            token.ThrowIfCancellationRequested();boundary=assets.Stage(snapshot.CopyBrepBytes());table=assets.Stage(snapshot.CopyOccurrenceTable());
            var geometry=metadata.Geometry with{AssetId=boundary.Id,SerializedOccurrences=new(table.Id,Format:AssetFormatPolicy.CurrentOccurrenceTable)};
            geometry.Validate();SerializedOccurrenceAssetPolicy.VerifyBinding(boundary.Content.Span,table.Content.Span);
            token.ThrowIfCancellationRequested();captureEvidence?.Invoke(snapshot.Report);token.ThrowIfCancellationRequested();
            var owned=GeometryAssetLease.Own(boundary,table);boundary=null;table=null;return new(geometry,owned);
        }
        finally{boundary?.Dispose();table?.Dispose();}
    }
    /// <summary>Captures borrowed native members while the actual source root is alive. No proof flags enter storage.</summary>
    public static GeometryResult StoreShapeWithReferences(Shape shape,IEnumerable<Shape> references,IAssetStore assets,
        CancellationToken token=default,Action<BrepReferenceReport>? captureEvidence=null)
    {
        token.ThrowIfCancellationRequested();var snapshot=BrepReferenceSnapshot.Capture(shape,references);
        token.ThrowIfCancellationRequested();using var metadata=StoreShape(shape,assets);
        return StoreCapturedReferences(metadata.Geometry,snapshot,assets,token,captureEvidence);
    }
    internal static GeometryResult StoreCapturedReferences(GeometryAssetRef metadata,BrepReferenceSnapshot snapshot,IAssetStore assets,
        CancellationToken token,Action<BrepReferenceReport>? captureEvidence=null)
    {
        IAssetLease? boundary=null,table=null;
        try
        {
            boundary=assets.Stage(snapshot.CopyBrepBytes());table=assets.Stage(snapshot.CopyReferenceTable());
            var geometry=metadata with{AssetId=boundary.Id,SerializedReferences=new(table.Id,Format:AssetFormatPolicy.CurrentReferenceTable)};
            geometry.Validate();SerializedReferenceAssetPolicy.VerifyBinding(boundary.Content.Span,table.Content.Span);
            token.ThrowIfCancellationRequested();captureEvidence?.Invoke(snapshot.Report);
            var owned=GeometryAssetLease.Own(boundary,table);boundary=null;table=null;
            return new(geometry,owned);
        }
        finally{boundary?.Dispose();table?.Dispose();}
    }
    public static XdeDocument ReadContext(AssetId id,IAssetStore assets,AssetFormat? declaredFormat=null)
    {
        using var lease=assets.Acquire(id);using var files=new KernelFiles();
        var format=declaredFormat??AssetFormatPolicy.Inspect(lease.Content.Span);AssetFormatPolicy.RequireXde(format);AssetFormatPolicy.VerifyPayload(format,lease.Content.Span);
        var path=files.PathFor("context.xbf");File.WriteAllBytes(path,lease.Content.ToArray());
        return XdeDocument.Open(path);
    }
    public static GeometryResult StoreShape(Shape shape,IAssetStore assets,Action<ShapeStoreTiming>? timing=null,bool adaptiveVolume=false)
    {
        long start=Stopwatch.GetTimestamp();
        int vertices=NativeBrep.CountUnique(shape,OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
        int edges=NativeBrep.CountUnique(shape,OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        int faces=NativeBrep.CountUnique(shape,OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int solids=NativeBrep.CountUnique(shape,OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        bool empty=vertices==0&&edges==0&&faces==0;
        double topologyMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;start=Stopwatch.GetTimestamp();
        if(!empty&&!NativeBrep.IsValid(shape))throw CadMessage.Failure("Kernel.OcctInvalidTopology","OCCT produced invalid topology.");
        double validityMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;start=Stopwatch.GetTimestamp();
        var kind=empty?BodyKind.Empty:solids==1?BodyKind.Solid:solids>1?BodyKind.Compound:faces>0?BodyKind.Sheet:BodyKind.Wire;
        Bounds3d box;
        if(empty)box=new(Vector3d.Zero,Vector3d.Zero);
        else
        {
            var nativeBounds=NativeBrep.Bounds(shape);
            box=new(new(nativeBounds.MinX,nativeBounds.MinY,nativeBounds.MinZ),new(nativeBounds.MaxX,nativeBounds.MaxY,nativeBounds.MaxZ));
        }
        var presentationBounds=empty?null:InspectNativePresentationBounds(shape);
        double boundsMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;start=Stopwatch.GetTimestamp();
        // Authored exact freeform profiles need adaptive quadrature; fixed integration
        // can misreport a valid elliptical offset prism's persisted volume.
        // NativeVolumeProperties keeps the original exact pcurve/support spans
        // and simultaneous moment error budgets. Plain BRepGProp alone is not
        // equivalent for rational/conic trims or the retained knot-break cases.
        double volume=solids>0?Math.Abs(adaptiveVolume?
            shape.InspectAdaptiveVolumeProperties(1e-11).Properties.Mass:
            shape.InspectVolumeProperties().Mass):0;
        double volumeMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;start=Stopwatch.GetTimestamp();
        using var files=new KernelFiles();var path=files.PathFor("result.brep");NativeBrep.Write(shape,path);
        double writeMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;start=Stopwatch.GetTimestamp();
        var lease=assets.Stage(KernelFiles.Read(path));
        double stageMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        try
        {
            var reference=new GeometryAssetRef(lease.Id,GeometryRevisionId.New(),kind,box,volume,Format:AssetFormatPolicy.CurrentBRep,PresentationBounds:presentationBounds);reference.Validate();
            timing?.Invoke(new(topologyMs,validityMs,boundsMs,volumeMs,writeMs,stageMs));
            return new(reference,lease);
        }
        catch{lease?.Dispose();throw;}
    }
    public static global::OCCT.gp_Trsf ToNative(RigidTransform3d transform)
    {
        transform.Validate();var q=transform.Rotation;double angle=2*Math.Acos(Math.Clamp(q.W,-1,1));
        var axis=new Vector3d(q.X,q.Y,q.Z);axis=axis.Length<1e-12?Vector3d.UnitZ:axis.Normalized();
        return global::Cadoryx.NativeOcct.NativePlacement.TranslationAndRotation(transform.Translation.X,transform.Translation.Y,transform.Translation.Z,axis.X,axis.Y,axis.Z,angle);
    }
    public static RigidTransform3d FromNative(global::OCCT.gp_Trsf t)
    {
        var x=new Vector3d(t.Value(1,1),t.Value(2,1),t.Value(3,1));
        var y=new Vector3d(t.Value(1,2),t.Value(2,2),t.Value(3,2));
        var z=new Vector3d(t.Value(1,3),t.Value(2,3),t.Value(3,3));
        if(Math.Abs(x.Length-1)>1e-7||Math.Abs(y.Length-1)>1e-7||Math.Abs(z.Length-1)>1e-7||
            Math.Abs(x.Dot(y))>1e-7||Math.Abs(x.Cross(y).Dot(z)-1)>1e-7)
            throw new CadMessage("Kernel.ScaledPlacementsMustBeBaked","Scaled or mirrored assembly placements must be baked before import.").On(new NotSupportedException("Scaled or mirrored assembly placements must be baked before import."));
        double a=x.X,b=y.X,c=z.X,d=x.Y,e=y.Y,f=z.Y,g=x.Z,h=y.Z,i=z.Z;
        Quaterniond q;
        double trace=a+e+i;
        if(trace>0){var s=Math.Sqrt(trace+1)*2;q=new((h-f)/s,(c-g)/s,(d-b)/s,s/4);}
        else if(a>e&&a>i){var s=Math.Sqrt(1+a-e-i)*2;q=new(s/4,(b+d)/s,(c+g)/s,(h-f)/s);}
        else if(e>i){var s=Math.Sqrt(1+e-a-i)*2;q=new((b+d)/s,s/4,(f+h)/s,(c-g)/s);}
        else{var s=Math.Sqrt(1+i-a-e)*2;q=new((c+g)/s,(f+h)/s,s/4,(d-b)/s);}
        var result=new RigidTransform3d(new(t.Value(1,4),t.Value(2,4),t.Value(3,4)),q);result.Validate();return result;
    }
    public static uint ToArgb(XdeColor color)
    {
        static uint Srgb(double v)=>(uint)Math.Round(255*(v<=0.0031308?v*12.92:1.055*Math.Pow(v,1/2.4)-0.055));
        return ((uint)Math.Round(color.Alpha*255)<<24)|(Srgb(color.Red)<<16)|(Srgb(color.Green)<<8)|Srgb(color.Blue);
    }
    public static XdeColor ToXdeColor(uint argb)
    {
        static double Linear(uint v){double n=v/255.0;return n<=0.04045?n/12.92:Math.Pow((n+0.055)/1.055,2.4);}
        return new(Linear((argb>>16)&255),Linear((argb>>8)&255),Linear(argb&255),(argb>>24)/255.0);
    }
    private static Bounds3d Bounds(global::Cadoryx.NativeOcct.ModelBounds b)=>new(new(b.Minimum.X,b.Minimum.Y,b.Minimum.Z),new(b.Maximum.X,b.Maximum.Y,b.Maximum.Z));

    /// <summary>Returns exact full-topology edge indices and midpoints for edges generated outside the original box boundaries.</summary>
    public static (int Index, Cadoryx.Db.Vector3d Midpoint)[] FindGeneratedBoxEdgeMidpoints(
        GeometryAssetRef geometry, Cadoryx.Db.Features.BoxRecipe producer, IAssetStore assets)
    {
        using var shape = ReadShape(geometry, assets);
        var edges = shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            var seen = new HashSet<int>();
            var results = new List<(int Index, Cadoryx.Db.Vector3d Midpoint)>();
            foreach (var edge in edges)
            {
                int index = NativeTopologyEditing.FindTopologyIndex(shape, edge);
                if (index < 0 || !seen.Add(index)) continue;
                if (BoxTopology.Classify(edge, producer, Cadoryx.Db.History.TopologyKind.Edge).Count != 0) continue;
                var curve = edge.GetEdgeCurveSnapshot();
                if (!double.IsFinite(curve.FirstParameter) || !double.IsFinite(curve.LastParameter)) continue;
                var p = edge.EvaluateEdge((curve.FirstParameter + curve.LastParameter) / 2).Point;
                results.Add((index, new Cadoryx.Db.Vector3d(p.X, p.Y, p.Z)));
            }
            return [.. results];
        }
        finally
        {
            foreach (var edge in edges) edge?.Dispose();
        }
    }
}
internal sealed class KernelFiles : IDisposable
{
    private readonly string directory;
    public KernelFiles(){directory=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Cadoryx",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);}
    public string PathFor(string fileName)=>System.IO.Path.Combine(directory,fileName);
    /// <summary>The bytes of a file written here a moment ago. A virus scanner may hold it for a short time, which is no reason to fail.</summary>
    public static byte[] Read(string path)
    {
        for(int attempt=0;;attempt++)
            try
            {
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                var bytes=new byte[stream.Length];stream.ReadExactly(bytes);return bytes;
            }
            // Sharing and lock violations only.
            catch(IOException error) when((error.HResult&0xFFFF) is 32 or 33&&attempt<100){Thread.Sleep(20);}
    }
    public void Dispose()
    {
        var boundary=System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Cadoryx"))+System.IO.Path.DirectorySeparatorChar;
        if(!System.IO.Path.GetFullPath(directory).StartsWith(boundary,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Invalid temporary directory.");
        try{Directory.Delete(directory,true);}
        catch(IOException){/* Antivirus may briefly hold a file; startup cleanup may reclaim it. */}
        catch(UnauthorizedAccessException){/* Antivirus or indexer may hold a read-only lock briefly. */}
    }
}
