using System.Runtime.InteropServices;
using Avalonia.Media;
using Cadoryx.Db.Features;
using HarfBuzzSharp;
using SkiaSharp;

namespace Cadoryx.Ava.Views.EditorsA;

/// <summary>
/// The glyph outlines of a sketch text (Cadoryx.wpf/Views/SketchEditorWindow.xaml.cs, TextOutlines): closed polylines in sketch millimetres,
/// cap height <c>height</c>, baseline at 0. WPF built them with FormattedText.BuildGeometry and flattened them to 0.5 at an em of 100;
/// Avalonia has no public way to read a geometry's figures, so the outlines come from Skia (which Avalonia draws with): the interface's
/// font, each character from the first font that has it, flattened to the same tolerance at the same em. The glyphs and where they go
/// come from HarfBuzz (which Avalonia shapes its text with), as WPF's text layout gives them: the font's kerning, ligatures and marks.
/// </summary>
public static class SketchTextOutlines
{
    private const float Em=100;
    private const double Tolerance=0.5;

    public static IReadOnlyList<IReadOnlyList<Point2d>> Of(string text,double height)=>Of(text,height,FamilyName());

    /// <summary>The outlines in the font family <paramref name="family"/> (the default font when it is not installed).</summary>
    internal static IReadOnlyList<IReadOnlyList<Point2d>> Of(string text,double height,string family)
    {
        using var primary=SKTypeface.FromFamilyName(family,SKFontStyle.Normal)??SKTypeface.Default;
        using var font=new SKFont(primary,Em);
        // The baseline of the first line below its top, as WPF's FormattedText.Baseline: the font's ascent.
        double baseline=-font.Metrics.Ascent;
        if(!(baseline>0))baseline=Em;
        double scale=height/(baseline*0.72);
        var outlines=new List<IReadOnlyList<Point2d>>();
        var fallbacks=new List<SKTypeface>();
        try
        {
            double x=0;
            foreach(var (run,typeface) in Runs(text,primary,family,fallbacks))
            {
                using var runFont=ReferenceEquals(typeface,primary)?null:new SKFont(typeface,Em);
                var used=runFont??font;
                foreach(var glyph in Shape(run,typeface))
                {
                    using var path=used.GetGlyphPath(glyph.Glyph);
                    if(path is {IsEmpty:false})
                    {
                        // HarfBuzz's y grows upward, Skia's downward.
                        path.Offset((float)(x+glyph.OffsetX),(float)-glyph.OffsetY);
                        Flatten(path,outlines,scale);
                    }
                    x+=glyph.Advance;
                }
            }
        }
        finally{foreach(var fallback in fallbacks)fallback.Dispose();}
        return outlines;
    }

    /// <summary>A glyph as HarfBuzz places it: the glyph's number in its font, its advance and its offset, at an em of 100.</summary>
    internal readonly record struct ShapedGlyph(ushort Glyph,double Advance,double OffsetX,double OffsetY);

    /// <summary>
    /// The glyphs of <paramref name="run"/> in <paramref name="typeface"/>, shaped by HarfBuzz with the font's OpenType tables (kerning,
    /// ligatures, marks; an old 'kern' table too) and <paramref name="features"/>, at an em of 100.
    /// </summary>
    internal static ShapedGlyph[] Shape(string run,SKTypeface typeface,params Feature[] features)
    {
        if(run.Length==0)return [];
        using var face=new Face((_,tag)=>Table(typeface,tag));
        int unitsPerEm=typeface.UnitsPerEm>0?typeface.UnitsPerEm:face.UnitsPerEm;
        using var font=new HarfBuzzSharp.Font(face);
        font.SetFunctionsOpenType();
        font.SetScale(unitsPerEm,unitsPerEm);
        using var buffer=new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(run);
        buffer.GuessSegmentProperties();
        font.Shape(buffer,features);
        var infos=buffer.GlyphInfos;var positions=buffer.GlyphPositions;
        double unit=Em/(double)unitsPerEm;
        var glyphs=new ShapedGlyph[infos.Length];
        for(int i=0;i<glyphs.Length;i++)
            glyphs[i]=new((ushort)infos[i].Codepoint,positions[i].XAdvance*unit,positions[i].XOffset*unit,positions[i].YOffset*unit);
        return glyphs;
    }
    /// <summary>A table of the font for HarfBuzz, in memory of its own that HarfBuzz frees; null when the font has no such table.</summary>
    private static Blob? Table(SKTypeface typeface,Tag tag)
    {
        int size=typeface.GetTableSize(tag);
        if(size<=0)return null;
        var memory=Marshal.AllocCoTaskMem(size);
        if(!typeface.TryGetTableData(tag,0,size,memory)){Marshal.FreeCoTaskMem(memory);return null;}
        return new Blob(memory,size,MemoryMode.ReadOnly,()=>Marshal.FreeCoTaskMem(memory));
    }

    /// <summary>The family of the interface's text (WPF: the system's message font).</summary>
    private static string FamilyName()
    {
        try
        {
            var name=FontManager.Current.DefaultFontFamily.Name;
            if(!string.IsNullOrWhiteSpace(name)&&!name.StartsWith('$'))return name;
        }
        catch(InvalidOperationException){}
        return SKTypeface.Default.FamilyName;
    }

    /// <summary>The text cut where the font changes: a character the interface's font lacks comes from a font that has it.</summary>
    private static List<(string Run,SKTypeface Typeface)> Runs(string text,SKTypeface primary,string family,List<SKTypeface> fallbacks)
    {
        var runs=new List<(string,SKTypeface)>();
        var current=new System.Text.StringBuilder();SKTypeface? face=null;
        for(int i=0;i<text.Length;)
        {
            bool pair=char.IsSurrogatePair(text,i);
            int length=pair?2:1,codepoint=pair?char.ConvertToUtf32(text,i):text[i];
            var next=primary;
            if(!char.IsWhiteSpace(text,i)&&!primary.ContainsGlyph(codepoint))
            {
                next=fallbacks.FirstOrDefault(f=>f.ContainsGlyph(codepoint))??primary;
                if(ReferenceEquals(next,primary)&&SKFontManager.Default.MatchCharacter(family,SKFontStyle.Normal,null,codepoint) is {} found)
                {fallbacks.Add(found);next=found;}
            }
            if(face is not null&&!ReferenceEquals(face,next)){runs.Add((current.ToString(),face));current.Clear();}
            face=next;current.Append(text,i,length);i+=length;
        }
        if(face is not null&&current.Length>0)runs.Add((current.ToString(),face));
        return runs;
    }

    /// <summary>Each contour of <paramref name="path"/> as a polyline, its curves cut until no chord is farther than the tolerance from them.</summary>
    private static void Flatten(SKPath path,List<IReadOnlyList<Point2d>> outlines,double scale)
    {
        List<Point2d>? figure=null;
        Point2d Map(SKPoint p)=>new(p.X*scale,-p.Y*scale);
        void End(){if(figure is {Count:>0})outlines.Add(figure.ToArray());figure=null;}
        using var iterator=path.CreateRawIterator();
        var points=new SKPoint[4];
        SKPathVerb verb;
        while((verb=iterator.Next(points))!=SKPathVerb.Done)
        {
            switch(verb)
            {
                case SKPathVerb.Move:End();figure=[Map(points[0])];break;
                case SKPathVerb.Line:(figure??=[Map(points[0])]).Add(Map(points[1]));break;
                case SKPathVerb.Quad:
                {
                    figure??=[Map(points[0])];
                    var (p0,p1,p2)=(points[0],points[1],points[2]);
                    double d=Length(p0.X-2*p1.X+p2.X,p0.Y-2*p1.Y+p2.Y);
                    int n=Segments(d/(4*Tolerance));
                    for(int i=1;i<=n;i++)
                    {
                        double t=i/(double)n,u=1-t;
                        figure.Add(Map(new SKPoint((float)(u*u*p0.X+2*u*t*p1.X+t*t*p2.X),(float)(u*u*p0.Y+2*u*t*p1.Y+t*t*p2.Y))));
                    }
                    break;
                }
                case SKPathVerb.Conic:
                {
                    figure??=[Map(points[0])];
                    var (p0,p1,p2)=(points[0],points[1],points[2]);double w=iterator.ConicWeight();
                    double d=Length(p0.X-2*p1.X+p2.X,p0.Y-2*p1.Y+p2.Y)*Math.Max(1,w);
                    int n=Segments(d/(4*Tolerance));
                    for(int i=1;i<=n;i++)
                    {
                        double t=i/(double)n,u=1-t,a=u*u,b=2*w*u*t,c=t*t,s=a+b+c;
                        figure.Add(Map(new SKPoint((float)((a*p0.X+b*p1.X+c*p2.X)/s),(float)((a*p0.Y+b*p1.Y+c*p2.Y)/s))));
                    }
                    break;
                }
                case SKPathVerb.Cubic:
                {
                    figure??=[Map(points[0])];
                    var (p0,p1,p2,p3)=(points[0],points[1],points[2],points[3]);
                    double m=Math.Max(Length(p0.X-2*p1.X+p2.X,p0.Y-2*p1.Y+p2.Y),Length(p1.X-2*p2.X+p3.X,p1.Y-2*p2.Y+p3.Y));
                    int n=Segments(3*m/(4*Tolerance));
                    for(int i=1;i<=n;i++)
                    {
                        double t=i/(double)n,u=1-t;
                        double a=u*u*u,b=3*u*u*t,c=3*u*t*t,e=t*t*t;
                        figure.Add(Map(new SKPoint((float)(a*p0.X+b*p1.X+c*p2.X+e*p3.X),(float)(a*p0.Y+b*p1.Y+c*p2.Y+e*p3.Y))));
                    }
                    break;
                }
                case SKPathVerb.Close:End();break;
            }
        }
        End();
    }
    private static double Length(double x,double y)=>Math.Sqrt(x*x+y*y);
    private static int Segments(double squared)=>Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Max(0,squared))),1,256);
}
