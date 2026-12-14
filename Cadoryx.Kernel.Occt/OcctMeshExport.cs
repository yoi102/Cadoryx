using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    /// <summary>
    /// OBJ or 3MF: the same triangulation as STL (one shared vertex list, millimetres), written as a Wavefront OBJ or a
    /// 3D Manufacturing Format package. Like STL they carry no feature history, constraints or exact surfaces.
    /// </summary>
    private static CadExportReport ExportMesh(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken token)
    {
        string full=Path.GetFullPath(path);string directory=Path.GetDirectoryName(full)!;Directory.CreateDirectory(directory);
        string stl=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".stl");string temp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var tessellated=ExportStl(snapshot,assets,stl,options with{BinaryStl=true},token);
            var (vertices,triangles)=ReadBinaryStl(stl,token);
            token.ThrowIfCancellationRequested();
            bool obj=Path.GetExtension(full).Equals(".obj",StringComparison.OrdinalIgnoreCase);
            if(obj)WriteObj(temp,snapshot.Name,vertices,triangles);else Write3Mf(temp,snapshot.Name,vertices,triangles);
            CadDurableFile.Replace(temp,full);
            var diagnostics=ImmutableArray.Create(new CadDiagnostic(obj?"EXPORT.OBJ_SEMANTICS":"EXPORT.3MF_SEMANTICS",
                (obj?"OBJ":"3MF")+" contains the triangulated surface in millimetres (the STL tessellation settings); it has no assembly names, colours, constraints or feature history."));
            // The tessellation's own warnings (threads and expressions that a mesh cannot keep, say) apply to this file too.
            diagnostics=diagnostics.AddRange(tessellated.Diagnostics.Where(d=>!d.Code.StartsWith("EXPORT.STL",StringComparison.Ordinal)));
            return new(full,obj?"OBJ":"3MF",diagnostics);
        }
        finally
        {
            if(File.Exists(stl))try{File.Delete(stl);}catch(IOException){}catch(UnauthorizedAccessException){}
            if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal static (List<(float X,float Y,float Z)> Vertices,List<(int A,int B,int C)> Triangles) ReadBinaryStl(string path,CancellationToken token=default)
    {
        using var stream=File.OpenRead(path);
        using var reader=new BinaryReader(stream);
        if(stream.Length<84)throw CadMessage.Failure("Kernel.MeshTooLargeToExport","The mesh is truncated or invalid.");
        reader.ReadBytes(80);uint count=reader.ReadUInt32();
        long expectedLength=84L+(long)count*50L;
        if(count>50_000_000||stream.Length<expectedLength)throw CadMessage.Failure("Kernel.MeshTooLargeToExport","The mesh is too large to export.");
        var vertices=new List<(float,float,float)>();var index=new Dictionary<(float,float,float),int>();var triangles=new List<(int,int,int)>((int)Math.Min(count,65536));
        int Vertex(){var v=(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());if(!index.TryGetValue(v,out var i)){i=vertices.Count;vertices.Add(v);index[v]=i;}return i;}
        for(uint t=0;t<count;t++)
        {
            if((t&4095)==0)token.ThrowIfCancellationRequested();
            reader.ReadBytes(12);int a=Vertex(),b=Vertex(),c=Vertex();reader.ReadUInt16();
            if(a!=b&&b!=c&&a!=c)triangles.Add((a,b,c));
        }
        return (vertices,triangles);
    }
    private static string F(float value)=>value.ToString("0.######",CultureInfo.InvariantCulture);
    private static void WriteObj(string path,string name,List<(float X,float Y,float Z)> vertices,List<(int A,int B,int C)> triangles)
    {
        using var writer=new StreamWriter(path,false,new UTF8Encoding(false));
        writer.WriteLine("# Cadoryx export, millimetres");writer.WriteLine("o "+name.Replace('\r',' ').Replace('\n',' '));
        foreach(var v in vertices)writer.WriteLine($"v {F(v.X)} {F(v.Y)} {F(v.Z)}");
        foreach(var t in triangles)writer.WriteLine($"f {t.A+1} {t.B+1} {t.C+1}");
    }
    private static void Write3Mf(string path,string name,List<(float X,float Y,float Z)> vertices,List<(int A,int B,int C)> triangles)
    {
        using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
        void Entry(string entry,string text){using var stream=zip.CreateEntry(entry,CompressionLevel.Optimal).Open();using var w=new StreamWriter(stream,new UTF8Encoding(false));w.Write(text);}
        Entry("[Content_Types].xml","<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"+
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"+
            "<Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/></Types>");
        Entry("_rels/.rels","<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"+
            "<Relationship Target=\"/3D/3dmodel.model\" Id=\"rel0\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/></Relationships>");
        using var modelStream=zip.CreateEntry("3D/3dmodel.model",CompressionLevel.Optimal).Open();
        using var w=new StreamWriter(modelStream,new UTF8Encoding(false));
        w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\">");
        w.Write("<metadata name=\"Title\">");w.Write(System.Security.SecurityElement.Escape(name));w.Write("</metadata><resources><object id=\"1\" type=\"model\"><mesh><vertices>");
        foreach(var v in vertices){w.Write("<vertex x=\"");w.Write(F(v.X));w.Write("\" y=\"");w.Write(F(v.Y));w.Write("\" z=\"");w.Write(F(v.Z));w.Write("\"/>");}
        w.Write("</vertices><triangles>");
        foreach(var t in triangles){w.Write("<triangle v1=\"");w.Write(t.A);w.Write("\" v2=\"");w.Write(t.B);w.Write("\" v3=\"");w.Write(t.C);w.Write("\"/>");}
        w.Write("</triangles></mesh></object></resources><build><item objectid=\"1\"/></build></model>");
    }
}
