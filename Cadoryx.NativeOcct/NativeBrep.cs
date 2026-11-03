using OCCT;

namespace Cadoryx.NativeOcct;

/// <summary>CAD storage/measurement orchestration over real SWIG TopoDS values.</summary>
public static class NativeBrep
{
    public static TopoDS_Shape Read(string path)
    {
        using var builder=new BRep_Builder();
        var shape=new TopoDS_Shape();
        try
        {
            if(!BRepTools.Read(shape,Path.GetFullPath(path),builder)||shape.IsNull())
                throw new InvalidDataException("OCCT could not read the BRep asset.");
            return shape;
        }
        catch {shape.Dispose();throw;}
    }

    public static void Write(TopoDS_Shape shape,string path)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if(!BRepTools.Write(shape,Path.GetFullPath(path)))
            throw new IOException("OCCT could not write the BRep asset.");
    }

    public static int CountUnique(TopoDS_Shape shape,TopAbs_ShapeEnum kind)
    {
        ArgumentNullException.ThrowIfNull(shape);
        using var members=new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape,kind,members);
        return members.Extent();
    }

    public static bool IsValid(TopoDS_Shape shape,bool geometryChecks=true,bool exact=false)
    {
        using var analyzer=new BRepCheck_Analyzer(shape,geometryChecks,false,exact);
        return analyzer.IsValid();
    }

    public static (double MinX,double MinY,double MinZ,double MaxX,double MaxY,double MaxZ) Bounds(TopoDS_Shape shape)
    {
        using var bounds=new Bnd_Box();
        BRepBndLib.Add(shape,bounds,false);
        double minX=0,minY=0,minZ=0,maxX=0,maxY=0,maxZ=0;
        bounds.Get(ref minX,ref minY,ref minZ,ref maxX,ref maxY,ref maxZ);
        return(minX,minY,minZ,maxX,maxY,maxZ);
    }

    public static TopoDS_Shape Transformed(this TopoDS_Shape shape,gp_Trsf transform)
    {
        // Independent geometry; do not mutate an input TShape through an alias.
        using var maker=new BRepBuilderAPI_Transform(shape,transform,true,false);
        if(!maker.IsDone())throw new InvalidOperationException("OCCT transform did not complete.");
        return maker.Shape();
    }

    public static TopoDS_Shape Extrude(this TopoDS_Shape shape,gp_Vec direction)
    {
        using var maker=new BRepPrimAPI_MakePrism(shape,direction,true,true);
        if(!maker.IsDone())throw new InvalidOperationException("OCCT prism did not complete.");
        return maker.Shape();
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
        ArgumentNullException.ThrowIfNull(source);ArgumentNullException.ThrowIfNull(tool);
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
            result.Dispose();throw new InvalidOperationException("OCCT Boolean operation returned a null shape.");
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
                try {members.Add(copy);}catch {copy.Dispose();throw;}
                explorer.Next();
            }
            return members.ToArray();
        }
        catch
        {
            foreach(var member in members)member.Dispose();
            throw;
        }
    }
}
