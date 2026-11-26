using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions.Analysis;

/// <summary>How far a mesh is from the exact body and how well shaped it is; everything here is measured on the mesh itself.</summary>
public sealed record AnalysisMeshReport(double SizeMm,int Elements,int Nodes,double VolumeMm3,double ExactVolumeMm3,double AreaMm2,double ExactAreaMm2,
    double WorstFaceAreaError,double MinimumDihedralDegrees,double MaximumDihedralDegrees,double MinimumScaledJacobian,int StraightenedEdges)
{
    /// <summary>Beyond these the mesh is refused instead of being used.</summary>
    public const double MaximumVolumeError=.01,MaximumAreaError=.01,MaximumFaceAreaError=.05,SmallestDihedralDegrees=2;
    /// <summary>Relative to the exact body.</summary>
    public double VolumeError=>VolumeMm3/ExactVolumeMm3-1;
    public double AreaError=>AreaMm2/ExactAreaMm2-1;
}

/// <summary>
/// Ten-node tetrahedra (corners 0-3, then the middles of 01, 12, 02, 03, 13, 23) and the six-node triangles of the boundary
/// (corners 0-2 outward, then the middles of 01, 12, 20) with the face of the body each one lies on.
/// </summary>
public sealed record AnalysisMesh(Vector3d[] Nodes,int[] Elements,int[] Triangles,int[] TriangleFaces,AnalysisMeshReport Report)
{
    public int ElementCount=>Elements.Length/10;
    public int TriangleCount=>TriangleFaces.Length;
}

/// <summary>A point to put back on the exact body: on an edge at a curve parameter, or on a face at its surface parameters.</summary>
/// <param name="Near">Where the point is on the triangulation; a parameter that leads elsewhere is not used.</param>
/// <param name="Scale">The length of the elements around it.</param>
public readonly record struct AnalysisPlacement(int Edge,int Face,double U,double V,Vector3d Near,double Scale);

/// <summary>One face of a body as it is offered to a study: exact measures and a few triangles to show and pick it.</summary>
public sealed record AnalysisFace(ExactTopologySelection Selection,string SurfaceKind,double AreaMm2,Vector3d Centroid,Vector3d? Normal,ImmutableArray<Vector3d> Triangles)
{
    public int Index=>Selection.FullTopologyIndex;
}

/// <summary>Optional kernel capability: everything a static study needs to know about the exact geometry of one solid.</summary>
public interface IAnalysisGeometryKernel
{
    /// <summary>The faces of the current solid of a body, in the order of its exact map.</summary>
    Task<ImmutableArray<AnalysisFace>> ListAnalysisFacesAsync(DocumentSnapshot document,BodyId body,IAssetStore assets,CancellationToken token=default);
    /// <summary>Checks that the faces still belong to this exact geometry, then meshes it.</summary>
    Task<AnalysisMesh> MeshAnalysisBodyAsync(GeometryAssetRef geometry,IReadOnlyList<ExactTopologySelection> faces,AnalysisMeshOptions options,IAssetStore assets,
        IProgress<double>? progress=null,CancellationToken token=default);
}

/// <summary>Meshes a boundary in three steps: a linear mesh, the points to put on the exact body, and the quadratic mesh.</summary>
public sealed class AnalysisMeshDraft
{
    private static readonly (int A,int B)[] Middles=[(0,1),(1,2),(0,2),(0,3),(1,3),(2,3)];
    private readonly AnalysisSurface surface;
    private readonly LinearMesh mesh;
    private readonly double size;
    private readonly Dictionary<(int,int),int> middles=[];
    private readonly List<(int A,int B)> middleEnds=[];
    private readonly int[] placed;
    public IReadOnlyList<AnalysisPlacement> Placements {get;}

    private AnalysisMeshDraft(AnalysisSurface surface,LinearMesh mesh,FaceTrees faceTrees,double size)
    {
        this.surface=surface;this.mesh=mesh;this.size=size;int n=mesh.Points.Count;
        foreach(var t in mesh.Tets)
            foreach(var (a,b) in Middles)
            {
                var key=Key(t[a],t[b]);if(middles.TryAdd(key,middleEnds.Count))middleEnds.Add(key);
            }
        var scale=new double[n+middleEnds.Count];Array.Fill(scale,double.MaxValue);
        for(int m=0;m<middleEnds.Count;m++)
        {
            var (a,b)=middleEnds[m];double l=(mesh.Points[a]-mesh.Points[b]).Length;scale[n+m]=l;scale[a]=Math.Min(scale[a],l);scale[b]=Math.Min(scale[b],l);
        }
        var lengths=new double[surface.Edges.Length][];
        double Curve(int e,double s)
        {
            if(lengths[e] is not {} l)
            {
                var p=surface.Edges[e].Points;l=new double[p.Length];for(int i=1;i<l.Length;i++)l[i]=l[i-1]+(p[i]-p[i-1]).Length;
                lengths[e]=l;
            }
            return TetMesher.Parameter(surface.Edges[e],l,s);
        }
        var placements=new List<AnalysisPlacement>();placed=new int[n+middleEnds.Count];Array.Fill(placed,-1);
        void Place(int slot,AnalysisPlacement p){placed[slot]=placements.Count;placements.Add(p);}
        for(int v=0;v<n;v++)
        {
            var site=mesh.Sites[v];
            if(site.Edge>=0)Place(v,new(site.Edge,-1,Curve(site.Edge,site.U),0,mesh.Points[v],scale[v]));
            else if(site.Corner<0&&site.Faces.Length==1&&!surface.Planar[site.Faces[0]])Place(v,new(-1,site.Faces[0],site.U,site.V,mesh.Points[v],scale[v]));
        }
        foreach(var (key,s) in mesh.Segments)
            if(middles.TryGetValue(key,out int m))Place(n+m,new(s.Edge,-1,Curve(s.Edge,(s.From+s.To)/2),0,(mesh.Points[key.Item1]+mesh.Points[key.Item2])/2,scale[n+m]));
        foreach(var (a,b,c,face) in mesh.Boundary)
        {
            if(surface.Planar[face])continue;
            foreach(var (p,q) in new[]{(a,b),(b,c),(c,a)})
            {
                int slot=n+middles[Key(p,q)];if(placed[slot]>=0)continue;
                var hit=faceTrees.Closest(face,(mesh.Points[p]+mesh.Points[q])/2);
                int k6=6*hit.Triangle;var uv=surface.TriangleParameters;double w=1-hit.B-hit.C;
                Place(slot,new(-1,face,w*uv[k6]+hit.B*uv[k6+2]+hit.C*uv[k6+4],w*uv[k6+1]+hit.B*uv[k6+3]+hit.C*uv[k6+5],hit.Point,scale[slot]));
            }
        }
        Placements=placements;
    }
    private static (int,int) Key(int a,int b)=>a<b?(a,b):(b,a);

    public static AnalysisMeshDraft Create(AnalysisSurface surface,AnalysisMeshOptions options,IProgress<double>? progress=null,CancellationToken token=default)
    {
        surface.Validate();options.Validate();
        var tree=new SurfaceTree(surface.Triangles);var faceTrees=new FaceTrees(surface);
        // Roughly six elements per cube of the wanted size; far too many are refused before any work.
        if(surface.VolumeMm3/Math.Pow(options.SizeMm,3)>options.MaximumElements)
            throw CadMessage.Failure("AnalysisMeshTooManyElementsFormat",$"The mesh needs more than {options.MaximumElements} elements: choose a larger mesh size.",options.MaximumElements);
        // Elements larger than a good part of the body itself cannot follow it.
        options=options with{SizeMm=Math.Min(options.SizeMm,.4*tree.Diagonal)};
        LinearMesh? best=null;double quality=-1,used=options.SizeMm;MeshShapeException? failure=null;
        int attempt=0;
        // The same few starts in the same order every time; a smaller size is the last resort for a body the wanted size cannot follow.
        foreach(var (factor,seed) in new[]{(1d,1UL),(1d,2UL),(1d,3UL),(.8,1UL),(.8,2UL),(.6,1UL),(.45,1UL)})
        {
            if(best is not null&&factor<1)break;
            token.ThrowIfCancellationRequested();double offset=attempt++*.9/8;
            try
            {
                var step=options with{SizeMm=options.SizeMm*factor};
                var mesh=new TetMesher(surface,tree,faceTrees,step,seed,p=>progress?.Report(Math.Min(1,offset+p*.12)),token).Build();
                new MeshOptimizer(mesh,surface,faceTrees,token).Run();
                CheckShape(surface,mesh);
                double q=mesh.Tets.Min(t=>MeshOptimizer.Quality(mesh.Points[t[0]],mesh.Points[t[1]],mesh.Points[t[2]],mesh.Points[t[3]]));
                if(q>quality){best=mesh;quality=q;used=step.SizeMm;}
                if(quality>=.17)break;// ten degrees
            }
            catch(MeshShapeException e){failure=e;}
            catch(CadValidationException) when(best is not null){break;}
        }
        if(best is null)throw failure is null?CadMessage.Failure("AnalysisMeshFailed","The body cannot be meshed with this size."):((failure.Data[CadMessage.DataKey] as CadMessage)?.Failure()??new CadValidationException(failure.Message));
        if(quality<=0)throw CadMessage.Failure("Kernel.MeshElementWithoutVolume","The mesh contains an element without volume: choose another mesh size.");
        if(best.Tets.Count>options.MaximumElements)throw CadMessage.Failure("Kernel.MeshTooManyElements",$"The mesh needs {best.Tets.Count} elements, more than the limit of {options.MaximumElements}: choose a larger mesh size.",best.Tets.Count,options.MaximumElements);
        progress?.Report(.95);
        return new(surface,best,faceTrees,used);
    }
    private static bool IsStraight(AnalysisEdge e)
    {
        var a=e.Points[0];var d=e.Points[^1]-a;double l=d.Length;
        return l>0&&e.Points.All(p=>(p-a).Cross(d).Length<=1e-9*l*l);
    }
    /// <summary>The boundary triangles must close, cover every face and nothing else, and hold one piece of material.</summary>
    private static void CheckShape(AnalysisSurface surface,LinearMesh mesh)
    {
        var areas=new double[surface.FaceCount];var edges=new Dictionary<(int,int),int>();
        foreach(var (a,b,c,face) in mesh.Boundary)
        {
            areas[face]+=(mesh.Points[b]-mesh.Points[a]).Cross(mesh.Points[c]-mesh.Points[a]).Length/2;
            foreach(var key in new[]{Key(a,b),Key(b,c),Key(c,a)})edges[key]=edges.GetValueOrDefault(key)+1;
        }
        foreach(var (key,count) in edges)
            if(count!=2){var p=mesh.Points[key.Item1];throw new CadMessage("Kernel.MeshSurfaceNotClosed",FormattableString.Invariant($"The mesh surface is not closed near ({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}) mm: choose a smaller mesh size."),p.X,p.Y,p.Z).On(new MeshShapeException(FormattableString.Invariant($"The mesh surface is not closed near ({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}) mm: choose a smaller mesh size.")));}
        for(int f=0;f<areas.Length;f++)
        {
            double error=areas[f]/surface.FaceAreas[f]-1;
            // A polygon must come out exactly; straight triangles only roughly follow anything else, the quadratic ones are measured later.
            bool polygon=surface.Planar[f]&&surface.Edges.All(e=>!e.Faces.Contains(f)||IsStraight(e));
            if(!(Math.Abs(error)<=(polygon?1e-7:.25)))
                throw new CadMessage("Kernel.MeshDoesNotCoverFace",$"The mesh does not cover face {surface.FaceIndices[f]} of the body (area off by {error:P2}): choose a smaller mesh size.",surface.FaceIndices[f],error).On(new MeshShapeException($"The mesh does not cover face {surface.FaceIndices[f]} of the body (area off by {error:P2}): choose a smaller mesh size."));
        }
        // One connected body.
        var parent=new int[mesh.Points.Count];for(int i=0;i<parent.Length;i++)parent[i]=i;
        int Root(int i){while(parent[i]!=i)i=parent[i]=parent[parent[i]];return i;}
        foreach(var t in mesh.Tets)for(int i=1;i<4;i++)parent[Root(t[i])]=Root(t[0]);
        if(mesh.Tets.Count>0&&mesh.Tets.Any(t=>Root(t[0])!=Root(mesh.Tets[0][0])))throw new CadMessage("Kernel.MeshFallsApart","The mesh falls apart into pieces: choose a smaller mesh size.").On(new MeshShapeException("The mesh falls apart into pieces: choose a smaller mesh size."));
    }

    public AnalysisMesh Complete(IReadOnlyList<Vector3d> exact)
    {
        if(exact.Count!=Placements.Count)throw new ArgumentException("One point is needed for every placement.",nameof(exact));
        int n=mesh.Points.Count;var nodes=new Vector3d[n+middleEnds.Count];
        for(int v=0;v<n;v++)
        {
            nodes[v]=mesh.Sites[v].Corner>=0?surface.Corners[mesh.Sites[v].Corner]:placed[v]>=0?exact[placed[v]]:mesh.Points[v];
            if((nodes[v]-mesh.Points[v]).Length>(placed[v]>=0?Math.Min(.1*size,.3*Placements[placed[v]].Scale):.1*size))throw CadMessage.Failure("Kernel.MeshBoundaryPointOffSurface","A point of the body boundary does not lie on its own surface: the body cannot be meshed.");
        }
        for(int m=0;m<middleEnds.Count;m++){var (a,b)=middleEnds[m];nodes[n+m]=placed[n+m]>=0?exact[placed[n+m]]:(nodes[a]+nodes[b])/2;}
        int elements=mesh.Tets.Count;var connect=new int[10*elements];
        for(int e=0;e<elements;e++)
        {
            var t=mesh.Tets[e];for(int i=0;i<4;i++)connect[10*e+i]=t[i];
            for(int i=0;i<6;i++)connect[10*e+4+i]=n+middles[Key(t[Middles[i].A],t[Middles[i].B])];
        }
        // Curved sides that fold an element are brought back towards straight ones, in halves and then entirely.
        var eased=new Dictionary<int,int>();
        for(bool again=true;again;)
        {
            again=false;
            for(int e=0;e<elements;e++)
            {
                var span=connect.AsSpan(10*e,10);if(QuadraticTetrahedron.SmallestScaledJacobian(nodes,span)>=.15)continue;
                for(int i=0;i<6;i++)
                {
                    int node=span[4+i];var middle=(nodes[span[Middles[i].A]]+nodes[span[Middles[i].B]])/2;var bow=nodes[node]-middle;
                    if(bow.Length<=1e-12*size)continue;
                    int steps=eased[node]=eased.GetValueOrDefault(node)+1;nodes[node]=steps>3?middle:middle+bow/2;again=true;
                }
            }
        }
        int straightened=eased.Count;
        var triangles=new int[6*mesh.Boundary.Count];var faces=new int[mesh.Boundary.Count];var areas=new double[surface.FaceCount];
        for(int k=0;k<mesh.Boundary.Count;k++)
        {
            var (a,b,c,face)=mesh.Boundary[k];int[] t=[a,b,c,n+middles[Key(a,b)],n+middles[Key(b,c)],n+middles[Key(c,a)]];
            t.CopyTo(triangles,6*k);faces[k]=surface.FaceIndices[face];areas[face]+=QuadraticTriangle.Area(nodes,t);
        }
        double volume=0,jacobian=double.MaxValue,low=180,high=0;
        for(int e=0;e<elements;e++)
        {
            var span=connect.AsSpan(10*e,10);volume+=QuadraticTetrahedron.Volume(nodes,span);jacobian=Math.Min(jacobian,QuadraticTetrahedron.SmallestScaledJacobian(nodes,span));
            QuadraticTetrahedron.Dihedrals(nodes[span[0]],nodes[span[1]],nodes[span[2]],nodes[span[3]],ref low,ref high);
        }
        double worst=0;for(int f=0;f<areas.Length;f++)worst=Math.Max(worst,Math.Abs(areas[f]/surface.FaceAreas[f]-1));
        var report=new AnalysisMeshReport(size,elements,nodes.Length,volume,surface.VolumeMm3,areas.Sum(),surface.AreaMm2,worst,low,high,jacobian,straightened);
        if(!(Math.Abs(report.VolumeError)<=AnalysisMeshReport.MaximumVolumeError)||!(Math.Abs(report.AreaError)<=AnalysisMeshReport.MaximumAreaError)||!(worst<=AnalysisMeshReport.MaximumFaceAreaError))
            throw CadMessage.Failure("Kernel.MeshDiffersFromBody",$"The mesh differs too much from the body (volume {report.VolumeError:P3}, area {report.AreaError:P3}, worst face {worst:P2}): choose a smaller mesh size.",report.VolumeError,report.AreaError,worst);
        if(!(jacobian>0)||!(low>=AnalysisMeshReport.SmallestDihedralDegrees))
            throw CadMessage.Failure("Kernel.MeshBadlyShapedElements",$"The mesh contains badly shaped elements (smallest angle {low:0.##}°): choose another mesh size.",low);
        Renumber(nodes,connect,triangles);
        return new(nodes,connect,triangles,faces,report);
    }
    /// <summary>Numbers the nodes along the longest direction, which keeps the matrix narrow.</summary>
    private static void Renumber(Vector3d[] nodes,int[] connect,int[] triangles)
    {
        double X(Func<Vector3d,double> f)=>nodes.Max(f)-nodes.Min(f);
        double dx=X(p=>p.X),dy=X(p=>p.Y),dz=X(p=>p.Z);Func<Vector3d,double> along=dx>=dy&&dx>=dz?p=>p.X:dy>=dz?p=>p.Y:p=>p.Z;
        var order=Enumerable.Range(0,nodes.Length).OrderBy(i=>along(nodes[i])).ThenBy(i=>i).ToArray();
        var target=new int[nodes.Length];for(int i=0;i<order.Length;i++)target[order[i]]=i;
        var moved=order.Select(i=>nodes[i]).ToArray();moved.CopyTo(nodes,0);
        for(int i=0;i<connect.Length;i++)connect[i]=target[connect[i]];
        for(int i=0;i<triangles.Length;i++)triangles[i]=target[triangles[i]];
    }
}
