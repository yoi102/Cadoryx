using System.Globalization;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Drawings;

/// <summary>
/// Drawing sheets as an ASCII DXF (R12) in millimetres, from the same page layout the PDF prints: visible lines on
/// layer VISIBLE, hidden lines dashed on layer HIDDEN, text on layer TEXT. Dimensions are DIMENSION entities over their drawn blocks. Sheets sit side by side, 20 mm apart.
/// 2026-12-10: a sheet note is its lines of TEXT, its border as LINEs, and each leader a POLYLINE with its arrowhead as LINEs (open), a SOLID (filled) or a filled-circle POLYLINE (dot).
/// Line weights and fonts are not carried; non-ASCII text uses DXF \U+XXXX escapes.
/// </summary>
public static class TechnicalDrawingDxf
{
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
            throw CadMessage.Failure("IO.RefreshReselectStaleDrawingReferences","Refresh or reselect stale drawing references before DXF export.");
        var text=Create(snapshot,fileName);
        var full=Path.GetFullPath(path);
        if(Path.GetDirectoryName(full) is {Length:>0} directory)Directory.CreateDirectory(directory);
        var temp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,text,new UTF8Encoding(false));File.Move(temp,full,true);}
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    /// <summary>The DXF text of every sheet.</summary>
    public static string Create(DocumentSnapshot snapshot,string? fileName=null)
    {
        var dxf=new StringBuilder();int dimensionNumber=0;
        void G(int code,string value){dxf.Append(code.ToString(CultureInfo.InvariantCulture)).Append("\r\n").Append(value).Append("\r\n");}
        void N(int code,double value)=>G(code,value.ToString("0.######",CultureInfo.InvariantCulture));
        G(0,"SECTION");G(2,"HEADER");G(9,"$ACADVER");G(1,"AC1009");G(0,"ENDSEC");
        G(0,"SECTION");G(2,"TABLES");
        // 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the outlines of formed features on flat patterns are phantom lines
        // on layer PHANTOM; the line type and layer are written only when a sheet has them.
        bool phantom=snapshot.DrawingSheets.Values.SelectMany(s=>s.Views).Any(v=>!v.Strokes.IsDefault&&v.Strokes.Any(s=>s.Kind==DrawingLineKind.FormOutline));
        G(0,"TABLE");G(2,"LTYPE");G(70,phantom?"4":"3");
        G(0,"LTYPE");G(2,"CONTINUOUS");G(70,"0");G(3,"Solid line");G(72,"65");G(73,"0");N(40,0);
        G(0,"LTYPE");G(2,"DASHED");G(70,"0");G(3,"__ __ __");G(72,"65");G(73,"2");N(40,4.5);N(49,3);N(49,-1.5);
        G(0,"LTYPE");G(2,"CENTER");G(70,"0");G(3,"____ _ ____");G(72,"65");G(73,"4");N(40,11);N(49,7);N(49,-1.5);N(49,1);N(49,-1.5);
        if(phantom){G(0,"LTYPE");G(2,"PHANTOM");G(70,"0");G(3,"_____ _ _ _____");G(72,"65");G(73,"6");N(40,18.5);N(49,12);N(49,-1.5);N(49,1);N(49,-1.5);N(49,1);N(49,-1.5);}
        G(0,"ENDTAB");
        G(0,"TABLE");G(2,"LAYER");G(70,phantom?"5":"4");
        foreach(var (name,type) in new[]{("VISIBLE","CONTINUOUS"),("HIDDEN","DASHED"),("CENTER","CENTER"),("TEXT","CONTINUOUS")}.Concat(phantom?new[]{("PHANTOM","PHANTOM")}:Array.Empty<(string,string)>()))
        {G(0,"LAYER");G(2,name);G(70,"0");G(62,"7");G(6,type);}
        G(0,"ENDTAB");G(0,"ENDSEC");
        var main=dxf;var blocks=new StringBuilder();dxf=new StringBuilder();
        G(0,"SECTION");G(2,"ENTITIES");
        var sheets=snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        double offset=0;
        for(int index=0;index<sheets.Length;index++)
        {
            var layout=DrawingPageLayout.Create(snapshot,sheets[index],index+1,sheets.Length,fileName);
            // Page coordinates run down from the top; DXF Y runs up.
            (double X,double Y) P(Point2d p)=>(offset+p.X,layout.HeightMm-p.Y);
            void Line(DrawingPageLine line)
            {
                var (x1,y1)=P(line.A);var (x2,y2)=P(line.B);
                G(0,"LINE");G(8,line.Hidden?"HIDDEN":line.Centre?"CENTER":line.Phantom?"PHANTOM":"VISIBLE");
                if(line.Hidden)G(6,"DASHED");else if(line.Centre)G(6,"CENTER");else if(line.Phantom)G(6,"PHANTOM");
                N(10,x1);N(20,y1);N(30,0);N(11,x2);N(21,y2);N(31,0);
            }
            void Text(DrawingPageLabel label)
            {
                var (x,y)=P(label.Position);
                // The page size is a font size; DXF wants the capital height (about 0.7 of it). A field with a width limit
                // shrinks to fit as on the PDF, estimating about 0.8 of the height per character.
                double height=label.SizeMm*0.7;int characters=Math.Max(1,label.Text.EnumerateRunes().Count());
                if(label.MaxWidthMm is {} width&&height*0.8*characters>width)height=width/(0.8*characters);
                // 2026-12-10: a centred or right-aligned text (parts list columns) is justified at its alignment point (groups 72 and 11).
                double start=label.Alignment switch{DrawingTextAlignment.Center=>x-height*0.8*characters/2,DrawingTextAlignment.Right=>x-height*0.8*characters,_=>x};
                G(0,"TEXT");G(8,"TEXT");N(10,start);N(20,y);N(30,0);N(40,height);G(1,Escape(label.Text));
                if(label.Alignment!=DrawingTextAlignment.Left){G(72,label.Alignment==DrawingTextAlignment.Center?"1":"2");N(11,x);N(21,y);N(31,0);}
            }
            foreach(var line in layout.Lines.Where(l=>l.Dimension is null&&(l.Leader is null||l.Arrow)))Line(line);
            // 2026-12-10: the path of a sheet note's leader is one polyline; a closed arrowhead is a SOLID, a dot a polyline as wide as its radius round half of it (a filled circle, as DONUT draws it).
            foreach(var path in layout.Lines.Where(l=>l.Leader is not null&&!l.Arrow).GroupBy(l=>l.Leader))
            {
                var points=path.Select(l=>l.A).Append(path.Last().B).ToArray();
                G(0,"POLYLINE");G(8,"VISIBLE");G(66,"1");N(10,0);N(20,0);N(30,0);G(70,"0");
                foreach(var point in points){var (x,y)=P(point);G(0,"VERTEX");G(8,"VISIBLE");N(10,x);N(20,y);N(30,0);}
                G(0,"SEQEND");G(8,"VISIBLE");
            }
            foreach(var fill in layout.Fills)
            {
                if(fill.Centre is {} centre)
                {
                    var (cx,cy)=P(centre);double r=fill.RadiusMm;
                    G(0,"POLYLINE");G(8,"VISIBLE");G(66,"1");N(10,0);N(20,0);N(30,0);G(70,"1");N(40,r);N(41,r);
                    foreach(double x in new[]{cx-r/2,cx+r/2}){G(0,"VERTEX");G(8,"VISIBLE");N(10,x);N(20,cy);N(30,0);N(40,r);N(41,r);N(42,1);}
                    G(0,"SEQEND");G(8,"VISIBLE");continue;
                }
                var corners=fill.Points.Select(P).ToArray();if(corners.Length is <3 or >4)continue;var fourth=corners.Length==4?corners[3]:corners[2];
                // SOLID takes its corners as a zigzag: 1, 2, then 3 opposite 1 and 4 opposite 2.
                G(0,"SOLID");G(8,"VISIBLE");N(10,corners[0].X);N(20,corners[0].Y);N(30,0);N(11,corners[1].X);N(21,corners[1].Y);N(31,0);
                N(12,fourth.X);N(22,fourth.Y);N(32,0);N(13,corners[2].X);N(23,corners[2].Y);N(33,0);
            }
            foreach(var label in layout.Labels.Where(l=>l.Dimension is null&&!string.IsNullOrWhiteSpace(l.Text)))Text(label);
            foreach(var dimension in sheets[index].Dimensions)
            {
                // A dimension is its drawing in an anonymous block, as R12 has it, with its text spelled out: the sheet is on paper scale.
                var lines=layout.Lines.Where(l=>l.Dimension==dimension.Id).ToArray();var labels=layout.Labels.Where(l=>l.Dimension==dimension.Id&&!string.IsNullOrWhiteSpace(l.Text)).ToArray();
                // 2026-12-09: R12 has no arc length among its dimension types, so an arc length is written as it is drawn, not as a linear one.
                if(lines.Length==0||labels.Length==0||dimension.Kind==DrawingMeasureKind.ArcLength){foreach(var line in lines)Line(line);foreach(var label in labels)Text(label);continue;}
                string block="*D"+(++dimensionNumber).ToString(CultureInfo.InvariantCulture);var entities=dxf;dxf=blocks;
                G(0,"BLOCK");G(8,"VISIBLE");G(2,block);G(70,"1");N(10,0);N(20,0);N(30,0);G(3,block);
                foreach(var line in lines)Line(line);foreach(var label in labels)Text(label);
                G(0,"ENDBLK");dxf=entities;
                var (tx,ty)=P(labels[0].Position);var (ax,ay)=P(lines[0].A);var (bx,by)=P(lines.Length>1?lines[1].A:lines[0].B);
                int type=dimension.Kind switch{DrawingMeasureKind.Angle=>2,DrawingMeasureKind.Diameter=>3,DrawingMeasureKind.Radius=>4,DrawingMeasureKind.OrdinateX=>6+64,DrawingMeasureKind.OrdinateY=>6,
                    DrawingMeasureKind.Length=>1,_=>0};
                double? rotation=dimension.Kind==DrawingMeasureKind.Vertical?90:null;
                // 2026-12-14: a length measured square to faces (its dimension line, drawn last, not along its two points) is a rotated linear dimension along that line.
                if(dimension.Kind==DrawingMeasureKind.Length&&lines.Length>=3)
                {
                    var (lx1,ly1)=P(lines[^1].A);var (lx2,ly2)=P(lines[^1].B);
                    double along=Math.Atan2(ly2-ly1,lx2-lx1),points=Math.Atan2(by-ay,bx-ax);
                    if(Math.Abs(Math.Sin(along-points))>1e-9){type=0;rotation=(along*180/Math.PI%180+180)%180;}
                }
                G(0,"DIMENSION");G(8,"VISIBLE");G(2,block);N(10,tx);N(20,ty);N(30,0);N(11,tx);N(21,ty);N(31,0);
                G(70,type.ToString(CultureInfo.InvariantCulture));G(1,Escape(labels[0].Text));
                N(13,ax);N(23,ay);N(33,0);N(14,bx);N(24,by);N(34,0);
                if(type is 2 or 3 or 4){N(15,bx);N(25,by);N(35,0);}
                if(rotation is {} degrees)N(50,degrees);
            }
            offset+=layout.WidthMm+20;
        }
        G(0,"ENDSEC");G(0,"EOF");
        // Blocks come before the entities that use them.
        return main+"0\r\nSECTION\r\n2\r\nBLOCKS\r\n"+blocks+"0\r\nENDSEC\r\n"+dxf;
    }

    // DXF text is one line: other characters than printable ASCII become \U+XXXX (four digits, so characters beyond
    // U+FFFF become "?"). A backslash stays itself: single-line TEXT has no backslash escape of its own.
    private static string Escape(string text)
    {
        var result=new StringBuilder();
        foreach(var rune in text.Replace("\r",string.Empty).Replace('\n',' ').EnumerateRunes())
            if(rune.Value is >=32 and <127)result.Append((char)rune.Value);
            else if(rune.Value>0xFFFF)result.Append('?');
            else result.Append("\\U+").Append(rune.Value.ToString("X4",CultureInfo.InvariantCulture));
        return result.ToString();
    }
}
