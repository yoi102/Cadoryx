using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using Cadoryx.Db;
using Point2d=Cadoryx.Db.Features.Point2d;
using Cadoryx.Db.Drawings;
using CSMath;

namespace Cadoryx.Dwg;

/// <summary>
/// Drawing sheets as a DWG file (AutoCAD 2018 format) in millimetres, from the same page layout the PDF prints and with the layers of the DXF export. Dimensions
/// are exploded into their lines and texts, as drawn. The file is written to memory, read back and compared line by line and text by text before it is saved.
/// ACadSharp writes and reads it; it was not opened in AutoCAD.
/// </summary>
public static class TechnicalDrawingDwg
{
    private sealed record Content(List<(string Layer,double X1,double Y1,double X2,double Y2)> Lines,List<(string Text,double X,double Y,double Height)> Texts);

    /// <param name="fileName">2026-12-10: the document's file name without extension, for a property linked to it.</param>
    public static void Write(DocumentSnapshot snapshot,string path,string? fileName=null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if(snapshot.DrawingSheets.Count==0)throw CadMessage.Failure("IO.NoDrawingSheetsExport","There are no drawing sheets to export.");
        snapshot.Validate();
        if(snapshot.DrawingSheets.Values.SelectMany(s=>s.Views).Any(v=>v.StaleReason is not null)||
           snapshot.DrawingSheets.Values.SelectMany(s=>s.Dimensions).Any(d=>d.StaleReason is not null))
            throw CadMessage.Failure("IO.RefreshReselectStaleDrawingReferencesBeforeDWG","Refresh or reselect stale drawing references before DWG export.");
        var bytes=Create(snapshot,fileName);var full=Path.GetFullPath(path);var temp=full+".tmp";
        File.WriteAllBytes(temp,bytes);File.Move(temp,full,true);
    }

    public static byte[] Create(DocumentSnapshot snapshot,string? fileName=null)
    {
        var document=new CadDocument(ACadVersion.AC1032);document.Header.InsUnits=UnitsType.Millimeters;
        // The default table style of a new document is not complete for AutoCAD (audit errors reported upstream); this drawing has no tables of that kind.
        document.TableStyles.Remove("Standard");document.RootDictionary.Remove("ACAD_TABLESTYLE");
        LineType Dashes(string name,string description,params double[] lengths)
        {
            var type=new LineType(name){Description=description};foreach(double length in lengths)type.AddSegment(new LineType.Segment{Length=length});
            document.LineTypes.Add(type);return type;
        }
        var dashed=Dashes("DASHED","__ __ __",3,-1.5);var centre=Dashes("CENTER","____ _ ____",7,-1.5,1,-1.5);
        Layer Layer(string name,LineType? type)
        {
            var layer=new Layer(name){Color=new Color((short)7)};if(type is not null)layer.LineType=type;document.Layers.Add(layer);return layer;
        }
        var visible=Layer("VISIBLE",null);var hidden=Layer("HIDDEN",dashed);var centres=Layer("CENTER",centre);var texts=Layer("TEXT",null);
        var written=new Content([],[]);double offset=0;
        var sheets=snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        for(int index=0;index<sheets.Length;index++)
        {
            var layout=DrawingPageLayout.Create(snapshot,sheets[index],index+1,sheets.Length,fileName);
            // Page coordinates run down from the top; drawing Y runs up.
            (double X,double Y) P(Point2d p)=>(offset+p.X,layout.HeightMm-p.Y);
            foreach(var line in layout.Lines)
            {
                var (x1,y1)=P(line.A);var (x2,y2)=P(line.B);var layer=line.Hidden?hidden:line.Centre?centres:visible;
                document.Entities.Add(new Line(new XYZ(x1,y1,0),new XYZ(x2,y2,0)){Layer=layer});written.Lines.Add((layer.Name,x1,y1,x2,y2));
            }
            foreach(var label in layout.Labels.Where(l=>!string.IsNullOrWhiteSpace(l.Text)))
            {
                // The capital height is about 0.7 of the font size; a field with a width limit shrinks to fit, estimating about 0.8 of the height per character.
                string text=label.Text.Replace("\r",string.Empty).Replace('\n',' ');double height=label.SizeMm*0.7;int characters=Math.Max(1,text.EnumerateRunes().Count());
                if(label.MaxWidthMm is {} width&&height*0.8*characters>width)height=width/(0.8*characters);
                var (x,y)=P(label.Position);
                // 2026-12-10: a centred or right-aligned text (parts list columns) hangs from its alignment point; its start is estimated as above.
                double start=label.Alignment switch{DrawingTextAlignment.Center=>x-height*0.8*characters/2,DrawingTextAlignment.Right=>x-height*0.8*characters,_=>x};
                var entity=new TextEntity(text){InsertPoint=new XYZ(start,y,0),Height=height,Layer=texts};
                if(label.Alignment!=DrawingTextAlignment.Left){entity.HorizontalAlignment=label.Alignment==DrawingTextAlignment.Center?TextHorizontalAlignment.Center:TextHorizontalAlignment.Right;entity.AlignmentPoint=new XYZ(x,y,0);}
                document.Entities.Add(entity);written.Texts.Add((text,start,y,height));
            }
            offset+=layout.WidthMm+20;
        }
        var problems=new List<string>();byte[] bytes;
        using(var stream=new MemoryStream())
        {
            DwgWriter.Write(stream,document,new DwgWriterConfiguration{CloseStream=false},
                (_,e)=>{if(e.NotificationType is NotificationType.Error or NotificationType.Warning or NotificationType.NotSupported)lock(problems)problems.Add(e.Message);});
            bytes=stream.ToArray();
        }
        if(problems.Count>0){string first=string.Join("; ",problems.Take(3));throw CadMessage.Failure("IO.DwgWriterNotWriteEverything","The DWG writer could not write everything: "+first,first);}
        Compare(bytes,written);return bytes;
    }
    private static void Compare(byte[] bytes,Content written)
    {
        using var stream=new MemoryStream(bytes,writable:false);var document=SketchDwgImport.Open(stream);
        if(document.Header.InsUnits!=UnitsType.Millimeters)throw CadMessage.Failure("IO.DWGFileReadBackNot","The DWG file that was read back is not in millimetres.");
        var lines=document.Entities.OfType<Line>().Select(l=>(l.Layer.Name,l.StartPoint.X,l.StartPoint.Y,l.EndPoint.X,l.EndPoint.Y)).ToArray();
        var texts=document.Entities.OfType<TextEntity>().Select(t=>(t.Value,t.InsertPoint.X,t.InsertPoint.Y,t.Height)).ToArray();
        static bool Near(double a,double b)=>Math.Abs(a-b)<=1e-9*Math.Max(1,Math.Abs(a));
        if(document.Entities.Count()!=lines.Length+texts.Length||lines.Length!=written.Lines.Count||texts.Length!=written.Texts.Count||
           !lines.Zip(written.Lines).All(p=>p.First.Name==p.Second.Layer&&Near(p.First.Item2,p.Second.X1)&&Near(p.First.Item3,p.Second.Y1)&&Near(p.First.Item4,p.Second.X2)&&Near(p.First.Item5,p.Second.Y2))||
           !texts.Zip(written.Texts).All(p=>p.First.Value==p.Second.Text&&Near(p.First.X,p.Second.X)&&Near(p.First.Y,p.Second.Y)&&Near(p.First.Height,p.Second.Height)))
            throw CadMessage.Failure("IO.DWGFileReadBackDiffers","The DWG file that was read back differs from the drawing.");
    }
}
