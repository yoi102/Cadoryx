using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct;

/// <summary>CAD storage/measurement orchestration over real SWIG TopoDS values.</summary>
public static partial class NativeBrep
{
    public static TopoDS_Shape Read(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("The input file does not exist.", fullPath);
        using var builder = new BRep_Builder();
        var shape = new TopoDS_Shape();
        try
        {
            if (!BRepTools.Read(shape, fullPath, builder) || shape.IsNull())
                throw new IOException("OCCT could not read the BRep asset.");
            return shape;
        }
        catch { shape?.Dispose(); throw; }
    }

    public static string Write(TopoDS_Shape shape, string filePath)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        RequireUsable(shape);
        if (!BRepTools.Write(shape, fullPath))
            throw new IOException("OCCT could not write the BRep asset.");
        return fullPath;
    }

    public static int CountUnique(TopoDS_Shape shape,TopAbs_ShapeEnum kind)
    {
        ArgumentNullException.ThrowIfNull(shape);
        using var members=new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape,kind,members);
        return members.Extent();
    }

    public static TopoDS_Shape BuildCompound(IReadOnlyList<TopoDS_Shape> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Count == 0)
            throw new ArgumentException("A compound requires at least one shape.", nameof(shapes));
        using var compound = new TopoDS_Compound();
        using var builder = new TopoDS_Builder();
        builder.MakeCompound(compound);
        using var alias = new TopoDS_Shape(compound);
        foreach (var child in shapes)
        {
            if (child is null)
                throw new ArgumentException("A shape collection contains null.", nameof(shapes));
            builder.Add(alias, child);
        }
        return new TopoDS_Shape(compound);
    }

    public static TopoDS_Shape CombineShapes(IReadOnlyList<TopoDS_Shape> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Count == 0)
            throw new ArgumentException("A compound requires at least one shape.", nameof(shapes));
        return shapes.Count == 1 ? shapes[0].Clone() : BuildCompound(shapes);
    }

    public static bool IsValid(TopoDS_Shape shape,bool geometryChecks=true,bool exact=false)
    {
        RequireUsable(shape);
        using var prepared=geometryChecks?WithPlaneCurves(shape):null;
        using var analyzer=new BRepCheck_Analyzer(prepared??shape,geometryChecks,false,exact);
        return analyzer.IsValid();
    }

    /// <summary>From this many wires on, a flat face is checked with its edges' curves on the plane kept.</summary>
    internal const int ManyWires=16;

    /// <summary>How many shapes were checked on a copy that keeps the curves of its flat many-holed faces on their planes.</summary>
    public static int PlaneCurveChecks=>Volatile.Read(ref planeCurveChecks);
    private static int planeCurveChecks;

    /// <summary>
    /// A copy of the shape for the validity check, or null when the shape itself is checked. An edge of a flat face usually has no
    /// curve on the plane stored: OCCT projects the edge on the plane each time the curve is asked for, and the check asks for it
    /// again for every pair of wires of the face. A board with a thousand holes took 31 to 51 s of a 14 MB STEP import that way
    /// (2026-12-04). The copy shares the geometry and stores, for the edges of flat faces with many wires, the very curve OCCT
    /// would project (BRepLib::BuildPCurveForEdgeOnPlane), so the check reads the same curves and comes to the same verdict.
    /// Only edges flagged same-parameter and same-range get a curve: for those the check compares a stored curve with the edge
    /// exactly as it compares the projected one.
    /// </summary>
    private static TopoDS_Shape? WithPlaneCurves(TopoDS_Shape shape)
    {
        bool many=false;
        using(var faces=new TopExp_Explorer(shape,TopAbs_ShapeEnum.TopAbs_FACE))
            for(;faces.More()&&!many;faces.Next()){using var face=faces.Current();many=face.NbChildren()>=ManyWires;}
        if(!many)return null;
        using var maker=new BRepBuilderAPI_Copy(shape,false,false);
        if(!maker.IsDone())return null;
        var copy=maker.Shape();
        try
        {
            using var faces=new TopExp_Explorer(copy,TopAbs_ShapeEnum.TopAbs_FACE);
            for(;faces.More();faces.Next())
            {
                using var member=faces.Current();
                if(member.NbChildren()<ManyWires)continue;
                using var face=TopoDSFunctions.Face(member);
                using var edges=new TopExp_Explorer(member,TopAbs_ShapeEnum.TopAbs_EDGE);
                for(;edges.More();edges.Next())
                {
                    using var current=edges.Current();using var edge=TopoDSFunctions.Edge(current);
                    // Does nothing for a face that is not flat and for an edge that has its curve on the face.
                    if(BRep_Tool.SameParameter(edge)&&BRep_Tool.SameRange(edge))BRepLib.BuildPCurveForEdgeOnPlane(edge,face);
                }
            }
            Interlocked.Increment(ref planeCurveChecks);
            return copy;
        }
        // A curve that cannot be built leaves the check as it was: on the shape itself.
        catch(Exception){copy?.Dispose();return null;}
    }

    public static (double MinX,double MinY,double MinZ,double MaxX,double MaxY,double MaxZ) Bounds(TopoDS_Shape shape)
    {
        RequireUsable(shape);
        using var bounds=new Bnd_Box();
        BRepBndLib.AddOptimal(shape,bounds,false,true);
        if(bounds.IsVoid()||bounds.IsOpen())
            throw new InvalidOperationException("OCCT did not produce finite shape bounds.");
        double minX=0,minY=0,minZ=0,maxX=0,maxY=0,maxZ=0;
        bounds.Get(ref minX,ref minY,ref minZ,ref maxX,ref maxY,ref maxZ);
        return(minX,minY,minZ,maxX,maxY,maxZ);
    }

    public static ModelBounds GetBoundingBox(this TopoDS_Shape shape)
    {
        var b=Bounds(shape);
        return new(new(b.MinX,b.MinY,b.MinZ),new(b.MaxX,b.MaxY,b.MaxZ));
    }

    private static void RequireUsable(TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if(shape.IsNull())throw new ArgumentException("A non-null OCCT shape is required.",nameof(shape));
    }

    internal static void RequireExactFaces(TopoDS_Shape shape)
    {
        RequireUsable(shape);
        using var explorer=new TopExp_Explorer(shape,TopAbs_ShapeEnum.TopAbs_FACE);
        while(explorer.More())
        {
            using var member=explorer.Current();
            using var face=TopoDSFunctions.Face(member);
            using var surface=BRep_Tool.Surface(face);
            if(surface.IsNull())throw new ArgumentException(
                "Exact modeling requires surface-backed faces; triangulation-only input is not an exact BRep.",nameof(shape));
            explorer.Next();
        }
    }

    public static TopoDS_Shape Transformed(this TopoDS_Shape shape,gp_Trsf transform)
    {
        // Preserve the original native CopyGeom/CopyMesh flags and shared identity.
        using var maker=new BRepBuilderAPI_Transform(shape,transform,false,false);
        if(!maker.IsDone())throw new InvalidOperationException("OCCT transform did not complete.");
        return maker.Shape();
    }

    public static TopoDS_Shape Transformed(this TopoDS_Shape shape, double x, double y, double z,
        double axisX, double axisY, double axisZ, double angle)
    {
        using var transform = NativePlacement.TranslationAndRotation(x, y, z, axisX, axisY, axisZ, angle);
        return shape.Transformed(transform);
    }

    public static TopoDS_Shape Translated(this TopoDS_Shape shape, double x, double y, double z)
    {
        using var transform = NativePlacement.TranslationAndRotation(x, y, z);
        return shape.Transformed(transform);
    }

    public static TopoDS_Shape Extrude(this TopoDS_Shape shape,gp_Vec direction)
    {
        RequireExactFaces(shape);ArgumentNullException.ThrowIfNull(direction);
        if(direction.SquareMagnitude()<=0)throw new ArgumentException("The extrusion direction must be non-zero.",nameof(direction));
        using var maker=new BRepPrimAPI_MakePrism(shape,direction,false,false);
        if(!maker.IsDone())throw new InvalidOperationException("OCCT prism did not complete.");
        return RequireResult(maker.Shape(),"prism");
    }

    public static TopoDS_Shape Revolve(this TopoDS_Shape shape,gp_Ax1 axis,double angleRadians)
    {
        RequireExactFaces(shape);ArgumentNullException.ThrowIfNull(axis);
        if(!double.IsFinite(angleRadians)||angleRadians==0||Math.Abs(angleRadians)>2*Math.PI)
            throw new ArgumentOutOfRangeException(nameof(angleRadians),"The revolution angle must be finite, non-zero, and at most one full turn.");
        using var maker=new BRepPrimAPI_MakeRevol(shape,axis,angleRadians,false);
        if(!maker.IsDone())throw new InvalidOperationException("OCCT revolution did not complete.");
        return RequireResult(maker.Shape(),"revolution");
    }

    private static TopoDS_Shape RequireResult(TopoDS_Shape result,string operation)
    {
        if(!result.IsNull())return result;
        result?.Dispose();throw new InvalidOperationException($"OCCT {operation} returned a null shape.");
    }

    public static TopoDS_Shape Clone(this TopoDS_Shape shape)=>new(shape);

    public static TopoDS_Shape Cut(this TopoDS_Shape source,TopoDS_Shape tool)
    {
        using var operation=new BRepAlgoAPI_Cut();
        return Boolean(source,tool,operation);
    }

    public static TopoDS_Shape Fuse(this TopoDS_Shape source,TopoDS_Shape tool)
    {
        using var operation=new BRepAlgoAPI_Fuse();
        return Boolean(source,tool,operation);
    }

    public static TopoDS_Shape Common(this TopoDS_Shape source,TopoDS_Shape tool)
    {
        using var operation=new BRepAlgoAPI_Common();
        return Boolean(source,tool,operation);
    }

    private static TopoDS_Shape Boolean(TopoDS_Shape source,TopoDS_Shape tool,BRepAlgoAPI_BooleanOperation operation)
    {
        RequireExactFaces(source);RequireExactFaces(tool);
        using var arguments=new NCollection_List_TopoDS_Shape();
        using var tools=new NCollection_List_TopoDS_Shape();
        using var argumentValue=arguments.Append(source);
        using var toolValue=tools.Append(tool);
        operation.SetArguments(arguments);operation.SetTools(tools);
        operation.SetNonDestructive(true);operation.SetRunParallel(false);
        using var progress=new Message_ProgressRange();operation.Build(progress);
        if(!operation.IsDone()||operation.HasErrors())
            throw new InvalidOperationException("OCCT Boolean operation did not complete.");
        var result=operation.Shape();
        if(result.IsNull())
        {
            result?.Dispose();throw new InvalidOperationException("OCCT Boolean operation returned a null shape.");
        }
        return result;
    }

    public static TopoDS_Shape[] GetFaces(this TopoDS_Shape shape)=>shape.GetSubShapes(TopAbs_ShapeEnum.TopAbs_FACE);

    public static TopoDS_Shape[] GetSubShapes(this TopoDS_Shape shape,TopAbs_ShapeEnum kind)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var members=new List<TopoDS_Shape>();
        try
        {
            using var explorer=new TopExp_Explorer(shape,kind);
            while(explorer.More())
            {
                using var current=explorer.Current();
                // Independent value wrapper: never export an explorer's borrowed pointer.
                var copy=new TopoDS_Shape(current);
                try {members.Add(copy);}catch {copy?.Dispose();throw;}
                explorer.Next();
            }
            return members.ToArray();
        }
        catch
        {
            foreach(var member in members)member?.Dispose();
            throw;
        }
    }
}
