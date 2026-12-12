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
/// 2026-12-10: sheet notes are written as plain entities, as in the DXF: their text as TEXT, borders as LINEs, each leader's path an
/// LWPOLYLINE with its arrowhead as LINEs (open), a SOLID (filled) or a closed LWPOLYLINE as wide as its radius (dot); no LEADER or MTEXT
/// entities are written.
/// ACadSharp writes and reads it; it was not opened in AutoCAD.
/// </summary>
public static class TechnicalDrawingDwg
{
    private sealed record Content(List<(string Layer,double X1,double Y1,double X2,double Y2)> Lines,List<(string Text,double X,double Y,double Height)> Texts)
    {
        /// <summary>2026-12-10: leaders' paths and dots (closed, as wide as their radius), and closed arrowheads.</summary>
        public List<(double[] Points,double[] Bulges,double Width,bool Closed)> Polylines {get;}=[];
        public List<double[]> Solids {get;}=[];
    }

    /// <param name="fileName">2026-12-10: the document's file name without extension, for a property linked to it.</param>
    public static void Write(DocumentSnapshot snapshot,string path,string? fileName=null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if(snapshot.DrawingSheets.Count==0)throw CadMessage.Failure("IO.NoDrawingSheetsExport","There are no drawing sheets to export.");
        snapshot.Validate();
        if(snapshot.DrawingSheets.Values.SelectMany(s=>s.Views).Any(v=>v.StaleReason is not null)||
           snapshot.DrawingSheets.Values.SelectMany(s=>s.Dimensions).Any(d=>d.StaleReason is not null)||
           snapshot.DrawingSheets.Values.Any(s=>s.DatumSymbols.Any(d=>d.StaleReason is not null)||
               s.ControlFrames.Any(f=>f.StaleReason is not null)||s.Balloons.Any(b=>b.StaleReason is not null)||s.WeldSymbols.Any(w=>w.StaleReason is not null)||s.SurfaceFinishSymbols.Any(f=>f.StaleReason is not null)||
               s.HoleTables.Any(t=>t.StaleReason is not null||t.Rows.Any(r=>r.StaleReason is not null))||s.SheetNotes.Any(n=>n.IsStale)||
               s.FlatSizes.Any(f=>f.StaleReason is not null)))
            throw CadMessage.Failure("IO.RefreshReselectStaleDrawingReferencesBeforeDWG","Refresh or reselect stale drawing references before DWG export.");
        var bytes=Create(snapshot,fileName);
        var full=Path.GetFullPath(path);
        if(Path.GetDirectoryName(full) is {Length:>0} directory)Directory.CreateDirectory(directory);
        var temp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,full,true);}
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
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
        // 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the outlines of formed features on flat patterns, as in the DXF:
        // phantom lines on layer PHANTOM, written only when a sheet has them.
        var phantoms=snapshot.DrawingSheets.Values.SelectMany(s=>s.Views).Any(v=>!v.Strokes.IsDefault&&v.Strokes.Any(s=>s.Kind==DrawingLineKind.FormOutline))?
            Layer("PHANTOM",Dashes("PHANTOM","_____ _ _ _____",12,-1.5,1,-1.5,1,-1.5)):null;
        var written=new Content([],[]);double offset=0;
        var sheets=snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        for(int index=0;index<sheets.Length;index++)
        {
            var layout=DrawingPageLayout.Create(snapshot,sheets[index],index+1,sheets.Length,fileName);
            // Page coordinates run down from the top; drawing Y runs up.
            (double X,double Y) P(Point2d p)=>(offset+p.X,layout.HeightMm-p.Y);
            foreach(var line in layout.Lines.Where(l=>l.Leader is null||l.Arrow))
            {
                var (x1,y1)=P(line.A);var (x2,y2)=P(line.B);var layer=line.Hidden?hidden:line.Centre?centres:line.Phantom&&phantoms is not null?phantoms:visible;
                document.Entities.Add(new Line(new XYZ(x1,y1,0),new XYZ(x2,y2,0)){Layer=layer});written.Lines.Add((layer.Name,x1,y1,x2,y2));
            }
            // 2026-12-10: sheet notes as the DXF has them: each leader's path a polyline, a closed arrowhead a solid, a dot a closed polyline as wide as its radius.
            foreach(var path in layout.Lines.Where(l=>l.Leader is not null&&!l.Arrow).GroupBy(l=>l.Leader))
            {
                var points=path.Select(l=>P(l.A)).Append(P(path.Last().B)).ToArray();
                document.Entities.Add(new LwPolyline(points.Select(p=>new LwPolyline.Vertex(new XY(p.X,p.Y)))){Layer=visible});
                written.Polylines.Add(([..points.SelectMany(p=>new[]{p.X,p.Y})],new double[points.Length],0,false));
            }
            foreach(var fill in layout.Fills)
            {
                if(fill.Centre is {} disc)
                {
                    var (cx,cy)=P(disc);double r=fill.RadiusMm;
                    document.Entities.Add(new LwPolyline([new LwPolyline.Vertex(new XY(cx-r/2,cy)){Bulge=1},new LwPolyline.Vertex(new XY(cx+r/2,cy)){Bulge=1}])
                        {Layer=visible,ConstantWidth=r,IsClosed=true});
                    written.Polylines.Add(([cx-r/2,cy,cx+r/2,cy],[1,1],r,true));continue;
                }
                var corners=fill.Points.Select(P).ToArray();if(corners.Length is <3 or >4)continue;var fourth=corners.Length==4?corners[3]:corners[2];
                document.Entities.Add(new Solid(new XYZ(corners[0].X,corners[0].Y,0),new XYZ(corners[1].X,corners[1].Y,0),new XYZ(fourth.X,fourth.Y,0),new XYZ(corners[2].X,corners[2].Y,0)){Layer=visible});
                written.Solids.Add([corners[0].X,corners[0].Y,corners[1].X,corners[1].Y,fourth.X,fourth.Y,corners[2].X,corners[2].Y]);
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
        // 2026-12-10: the polylines and solids of sheet notes' leaders come back as they were written.
        var polylines=document.Entities.OfType<LwPolyline>().Select(p=>(Points:p.Vertices.SelectMany(v=>new[]{v.Location.X,v.Location.Y}).ToArray(),Bulges:p.Vertices.Select(v=>v.Bulge).ToArray(),Width:p.ConstantWidth,Closed:p.IsClosed)).ToArray();
        var solids=document.Entities.OfType<Solid>().Select(s=>new[]{s.FirstCorner.X,s.FirstCorner.Y,s.SecondCorner.X,s.SecondCorner.Y,s.ThirdCorner.X,s.ThirdCorner.Y,s.FourthCorner.X,s.FourthCorner.Y}).ToArray();
        if(polylines.Length!=written.Polylines.Count||solids.Length!=written.Solids.Count||
           !polylines.Zip(written.Polylines).All(p=>p.First.Points.Length==p.Second.Points.Length&&p.First.Points.Zip(p.Second.Points).All(q=>Near(q.First,q.Second))&&
               p.First.Bulges.Zip(p.Second.Bulges).All(q=>Near(q.First,q.Second))&&Near(p.First.Width,p.Second.Width)&&p.First.Closed==p.Second.Closed)||
           !solids.Zip(written.Solids).All(p=>p.First.Zip(p.Second).All(q=>Near(q.First,q.Second))))
            throw CadMessage.Failure("IO.DWGFileReadBackDiffers","The DWG file that was read back differs from the drawing.");
        if(document.Entities.Count()!=lines.Length+texts.Length+polylines.Length+solids.Length||lines.Length!=written.Lines.Count||texts.Length!=written.Texts.Count||
           !lines.Zip(written.Lines).All(p=>p.First.Name==p.Second.Layer&&Near(p.First.Item2,p.Second.X1)&&Near(p.First.Item3,p.Second.Y1)&&Near(p.First.Item4,p.Second.X2)&&Near(p.First.Item5,p.Second.Y2))||
           !texts.Zip(written.Texts).All(p=>p.First.Value==p.Second.Text&&Near(p.First.X,p.Second.X)&&Near(p.First.Y,p.Second.Y)&&Near(p.First.Height,p.Second.Height)))
            throw CadMessage.Failure("IO.DWGFileReadBackDiffers","The DWG file that was read back differs from the drawing.");
    }
}
