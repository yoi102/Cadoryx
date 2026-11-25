using System.Globalization;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Drawings;

/// <summary>
/// Drawing sheets as an ASCII DXF (R12) in millimetres, from the same page layout the PDF prints: visible lines on
/// layer VISIBLE, hidden lines dashed on layer HIDDEN, text on layer TEXT. Sheets sit side by side, 20 mm apart.
/// Line weights and fonts are not carried; non-ASCII text uses DXF \U+XXXX escapes.
/// </summary>
public static class TechnicalDrawingDxf
{
    public static void Write(DocumentSnapshot snapshot,string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if(snapshot.DrawingSheets.Count==0)throw new CadValidationException("There are no drawing sheets to export.");
        snapshot.Validate();
        if(snapshot.DrawingSheets.Values.SelectMany(s=>s.Views).Any(v=>v.StaleReason is not null)||
           snapshot.DrawingSheets.Values.SelectMany(s=>s.Dimensions).Any(d=>d.StaleReason is not null))
            throw new CadValidationException("Refresh or reselect stale drawing references before DXF export.");
        var text=Create(snapshot);
        var full=Path.GetFullPath(path);var temp=full+".tmp";
        File.WriteAllText(temp,text,new UTF8Encoding(false));File.Move(temp,full,true);
    }

    /// <summary>The DXF text of every sheet.</summary>
    public static string Create(DocumentSnapshot snapshot)
    {
        var dxf=new StringBuilder();
        void G(int code,string value){dxf.Append(code.ToString(CultureInfo.InvariantCulture)).Append("\r\n").Append(value).Append("\r\n");}
        void N(int code,double value)=>G(code,value.ToString("0.######",CultureInfo.InvariantCulture));
        G(0,"SECTION");G(2,"HEADER");G(9,"$ACADVER");G(1,"AC1009");G(0,"ENDSEC");
        G(0,"SECTION");G(2,"TABLES");
        G(0,"TABLE");G(2,"LTYPE");G(70,"3");
        G(0,"LTYPE");G(2,"CONTINUOUS");G(70,"0");G(3,"Solid line");G(72,"65");G(73,"0");N(40,0);
        G(0,"LTYPE");G(2,"DASHED");G(70,"0");G(3,"__ __ __");G(72,"65");G(73,"2");N(40,4.5);N(49,3);N(49,-1.5);
        G(0,"LTYPE");G(2,"CENTER");G(70,"0");G(3,"____ _ ____");G(72,"65");G(73,"4");N(40,11);N(49,7);N(49,-1.5);N(49,1);N(49,-1.5);
        G(0,"ENDTAB");
        G(0,"TABLE");G(2,"LAYER");G(70,"4");
        foreach(var (name,type) in new[]{("VISIBLE","CONTINUOUS"),("HIDDEN","DASHED"),("CENTER","CENTER"),("TEXT","CONTINUOUS")})
        {G(0,"LAYER");G(2,name);G(70,"0");G(62,"7");G(6,type);}
        G(0,"ENDTAB");G(0,"ENDSEC");
        G(0,"SECTION");G(2,"ENTITIES");
        var sheets=snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        double offset=0;
        for(int index=0;index<sheets.Length;index++)
        {
            var layout=DrawingPageLayout.Create(sheets[index],index+1,sheets.Length);
            // Page coordinates run down from the top; DXF Y runs up.
            (double X,double Y) P(Point2d p)=>(offset+p.X,layout.HeightMm-p.Y);
            foreach(var line in layout.Lines)
            {
                var (x1,y1)=P(line.A);var (x2,y2)=P(line.B);
                G(0,"LINE");G(8,line.Hidden?"HIDDEN":line.Centre?"CENTER":"VISIBLE");if(line.Hidden)G(6,"DASHED");else if(line.Centre)G(6,"CENTER");
                N(10,x1);N(20,y1);N(30,0);N(11,x2);N(21,y2);N(31,0);
            }
            foreach(var label in layout.Labels.Where(l=>!string.IsNullOrWhiteSpace(l.Text)))
            {
                var (x,y)=P(label.Position);
                // The page size is a font size; DXF wants the capital height (about 0.7 of it). A field with a width limit
                // shrinks to fit as on the PDF, estimating about 0.8 of the height per character.
                double height=label.SizeMm*0.7;int characters=Math.Max(1,label.Text.EnumerateRunes().Count());
                if(label.MaxWidthMm is {} width&&height*0.8*characters>width)height=width/(0.8*characters);
                G(0,"TEXT");G(8,"TEXT");N(10,x);N(20,y);N(30,0);N(40,height);G(1,Escape(label.Text));
            }
            offset+=layout.WidthMm+20;
        }
        G(0,"ENDSEC");G(0,"EOF");
        return dxf.ToString();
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
