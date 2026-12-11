using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions.Drawings;
using CSMath;
using Point2d=Cadoryx.Db.Features.Point2d;
using SheetMetalBendDirection=Cadoryx.Db.Features.SheetMetalBendDirection;

namespace Cadoryx.Dwg;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the developed blank of a sheet-metal body as a DXF file for cutting,
/// 1:1 in millimetres, seen from its top face. The outline and its holes and cutouts are on <see cref="OutlineLayer"/> as true LINE,
/// ARC and CIRCLE entities, any other curve as the exact SPLINE of its B-spline (never a polyline); the bend lines are on
/// <see cref="BendUpLayer"/> and <see cref="BendDownLayer"/> and their notes on <see cref="NotesLayer"/>. ACadSharp writes DXF from
/// R13 (AC1012) on, and SPLINE exists from R13; the file is written as AutoCAD 2007 (AC1021), the first DXF version that holds its
/// text as UTF-8, so translated notes are kept exactly. It is written to memory, read back and compared entity by entity before it
/// is saved; it was not opened in AutoCAD.
/// </summary>
public static class SheetMetalFlatDxf
{
    public const ACadVersion Version=ACadVersion.AC1021;
    public const string OutlineLayer="OUTLINE",BendUpLayer="BEND_UP",BendDownLayer="BEND_DOWN",NotesLayer="BEND_NOTES";
    /// <summary>2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the layer of formed features' footprints and centre marks
    /// (phantom lines), there only when the blank has forms; the cuts made before forming are on <see cref="OutlineLayer"/>.</summary>
    public const string FormsLayer="FORMS";
    /// <summary>The height of a bend note's capitals, in millimetres.</summary>
    public const double NoteHeightMm=2.5;
    /// <summary>The highest spline degree the file takes (AutoCAD draws splines up to degree 11).</summary>
    public const int MaximumDegree=11;

    public static void Write(SheetMetalFlatPattern blank,DrawingCaptionLanguage language,string path)
    {
        ArgumentNullException.ThrowIfNull(blank);ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes=Create(blank,language);
        var full=Path.GetFullPath(path);
        if(Path.GetDirectoryName(full) is {Length:>0} directory)Directory.CreateDirectory(directory);
        var temp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,full,true);}
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    public static byte[] Create(SheetMetalFlatPattern blank,DrawingCaptionLanguage language)
    {
        ArgumentNullException.ThrowIfNull(blank);blank.Validate();
        var document=new CadDocument(Version);document.Header.InsUnits=UnitsType.Millimeters;
        LineType Dashes(string name,string description,params double[] lengths)
        {
            var type=new LineType(name){Description=description};foreach(double length in lengths)type.AddSegment(new LineType.Segment{Length=length});
            document.LineTypes.Add(type);return type;
        }
        var dashed=Dashes("DASHED","__ __ __",3,-1.5);var centre=Dashes("CENTER","____ _ ____",7,-1.5,1,-1.5);
        Layer Layer(string name,short color,LineType? type)
        {
            var layer=new Layer(name){Color=new Color(color)};if(type is not null)layer.LineType=type;document.Layers.Add(layer);return layer;
        }
        var outline=Layer(OutlineLayer,7,null);var up=Layer(BendUpLayer,3,centre);var down=Layer(BendDownLayer,1,dashed);var notes=Layer(NotesLayer,2,null);
        static XYZ P(Point2d p)=>new(p.X,p.Y,0);
        foreach(var curve in blank.Loops.SelectMany(l=>l.Curves))document.Entities.Add(CurveEntity(curve,outline));
        foreach(var bend in blank.Bends)
        {
            document.Entities.Add(new Line(P(bend.Start),P(bend.End)){Layer=bend.Direction==SheetMetalBendDirection.Up?up:down});
            // The note reads along the bend line (never upside down), just beside its middle.
            double angle=Math.Atan2(bend.End.Y-bend.Start.Y,bend.End.X-bend.Start.X);
            if(angle>Math.PI/2+1e-12)angle-=Math.PI;else if(angle<=-Math.PI/2+1e-12)angle+=Math.PI;
            var middle=new Point2d((bend.Start.X+bend.End.X)/2-1.2*Math.Sin(angle),(bend.Start.Y+bend.End.Y)/2+1.2*Math.Cos(angle));
            document.Entities.Add(new TextEntity(SheetMetalFlatViews.Note(bend,language)){InsertPoint=P(middle),Height=NoteHeightMm,Rotation=angle,Layer=notes});
        }
        // 2026-12-10 (step 4): each formed feature's cuts made before forming on the outline layer, its footprint and centre mark as phantom lines on FORMS.
        if(!blank.Forms.IsDefaultOrEmpty)
        {
            var forms=Layer(FormsLayer,6,Dashes("PHANTOM","_____ _ _ _____",12,-1.5,1,-1.5,1,-1.5));
            foreach(var form in blank.Forms)
            {
                foreach(var curve in form.Cuts)document.Entities.Add(CurveEntity(curve,outline));
                foreach(var curve in form.Outline.Concat(form.Mark))document.Entities.Add(CurveEntity(curve,forms));
            }
        }
        var problems=new List<string>();byte[] bytes;
        using(var stream=new MemoryStream())
        {
            DxfWriter.Write(stream,document,false,new DxfWriterConfiguration(),
                (_,e)=>{if(e.NotificationType is NotificationType.Error or NotificationType.Warning or NotificationType.NotSupported)lock(problems)problems.Add(e.Message);});
            bytes=stream.ToArray();
        }
        if(problems.Count>0){string first=string.Join("; ",problems.Take(3));throw CadMessage.Failure("IO.FlatDxfWriterIncomplete","The DXF writer could not write the flat pattern completely: "+first,first);}
        Compare(bytes,blank,language);return bytes;
    }

    private static Entity CurveEntity(FlatPatternCurve curve,Layer layer)=>curve.Kind switch
    {
        FlatPatternCurveKind.Line=>new Line(new XYZ(curve.Start.X,curve.Start.Y,0),new XYZ(curve.End.X,curve.End.Y,0)){Layer=layer},
        FlatPatternCurveKind.Circle=>new Circle{Center=new XYZ(curve.Center.X,curve.Center.Y,0),Radius=curve.Radius,Layer=layer},
        FlatPatternCurveKind.Arc=>Arc(curve,layer),
        _=>Spline(curve,layer)
    };

    /// <summary>An arc counter-clockwise from its start angle to its end angle, as DXF has it; a clockwise arc is written from its end.</summary>
    private static Arc Arc(FlatPatternCurve curve,Layer layer)
    {
        double start=curve.Sweep>=0?curve.StartAngle:curve.StartAngle+curve.Sweep;
        start=(start%Math.Tau+Math.Tau)%Math.Tau;double end=start+Math.Abs(curve.Sweep);if(end>=Math.Tau)end-=Math.Tau;
        return new Arc{Center=new XYZ(curve.Center.X,curve.Center.Y,0),Radius=curve.Radius,StartAngle=start,EndAngle=end,Layer=layer};
    }

    private static Spline Spline(FlatPatternCurve curve,Layer layer)
    {
        if(curve.Degree>MaximumDegree)
            throw CadMessage.Failure("IO.FlatDxfSplineDegree",$"A contour of the flat pattern is a spline of degree {curve.Degree}; DXF splines go up to degree {MaximumDegree}.",curve.Degree,MaximumDegree);
        bool rational=curve.Weights.Any(w=>Math.Abs(w-1)>1e-15);
        var spline=new Spline{Degree=curve.Degree,Layer=layer,Normal=XYZ.AxisZ,Flags=SplineFlags.Planar|(rational?SplineFlags.Rational:SplineFlags.None)};
        spline.Knots.AddRange(curve.Knots);
        foreach(var pole in curve.Poles)spline.ControlPoints.Add(new XYZ(pole.X,pole.Y,0));
        if(rational)spline.Weights.AddRange(curve.Weights);
        return spline;
    }

    /// <summary>Reads the file back and checks every entity against the blank: the same layers, kinds, ends, centres, radii, angles, spline data and notes.</summary>
    private static void Compare(byte[] bytes,SheetMetalFlatPattern blank,DrawingCaptionLanguage language)
    {
        CadDocument document;
        using(var stream=new MemoryStream(bytes,writable:false))
        {
            var errors=new List<string>();
            document=DxfReader.Read(stream,(_,e)=>{if(e.NotificationType==NotificationType.Error)lock(errors)errors.Add(e.Message);});
            if(errors.Count>0)throw Differs();
        }
        static CadValidationException Differs()=>CadMessage.Failure("IO.FlatDxfReadBackDiffers","The flat-pattern DXF file that was read back differs from the flat pattern.");
        static bool Near(double a,double b)=>Math.Abs(a-b)<=1e-9*Math.Max(1,Math.Abs(a));
        static bool At(XYZ p,Point2d q)=>Near(p.X,q.X)&&Near(p.Y,q.Y)&&p.Z==0;
        if(document.Header.Version!=Version||document.Header.InsUnits!=UnitsType.Millimeters)throw Differs();
        var entities=document.Entities.ToArray();var curves=blank.Loops.SelectMany(l=>l.Curves).ToArray();
        var formed=(blank.Forms.IsDefault?[]:blank.Forms).SelectMany(f=>f.Cuts.Select(c=>(Curve:c,Layer:OutlineLayer)).Concat(f.Outline.Concat(f.Mark).Select(c=>(Curve:c,Layer:FormsLayer)))).ToArray();
        if(entities.Length!=curves.Length+2*blank.Bends.Length+formed.Length)throw Differs();
        for(int i=0;i<formed.Length;i++)
            if(!Same(formed[i].Curve,entities[curves.Length+2*blank.Bends.Length+i],formed[i].Layer))throw Differs();
        for(int i=0;i<curves.Length;i++)if(!Same(curves[i],entities[i],OutlineLayer))throw Differs();
        bool Same(FlatPatternCurve curve,Entity entity,string layer)=>entity.Layer.Name==layer&&(curve.Kind,entity) switch
            {
                (FlatPatternCurveKind.Line,Line line)=>At(line.StartPoint,curve.Start)&&At(line.EndPoint,curve.End),
                (FlatPatternCurveKind.Circle,Circle circle) when entity is not ACadSharp.Entities.Arc=>At(circle.Center,curve.Center)&&Near(circle.Radius,curve.Radius),
                (FlatPatternCurveKind.Arc,ACadSharp.Entities.Arc arc)=>Arc(curve,arc.Layer) is var written&&At(arc.Center,curve.Center)&&Near(arc.Radius,curve.Radius)&&
                    Near(arc.StartAngle,written.StartAngle)&&Near(arc.EndAngle,written.EndAngle),
                (FlatPatternCurveKind.Spline,Spline spline)=>spline.Degree==curve.Degree&&spline.Knots.Count==curve.Knots.Length&&
                    spline.Knots.Zip(curve.Knots).All(k=>Near(k.First,k.Second))&&spline.ControlPoints.Count==curve.Poles.Length&&
                    spline.ControlPoints.Zip(curve.Poles).All(p=>At(p.First,p.Second))&&
                    (spline.Weights.Count==0?curve.Weights.All(w=>Math.Abs(w-1)<=1e-15):spline.Weights.Count==curve.Weights.Length&&spline.Weights.Zip(curve.Weights).All(w=>Near(w.First,w.Second))),
                _=>false
            };
        for(int i=0;i<blank.Bends.Length;i++)
        {
            var bend=blank.Bends[i];
            if(entities[curves.Length+2*i] is not Line line||line.Layer.Name!=(bend.Direction==SheetMetalBendDirection.Up?BendUpLayer:BendDownLayer)||
               !At(line.StartPoint,bend.Start)||!At(line.EndPoint,bend.End)||
               entities[curves.Length+2*i+1] is not TextEntity note||note.Layer.Name!=NotesLayer||note.Value!=SheetMetalFlatViews.Note(bend,language)||!Near(note.Height,NoteHeightMm))
                throw Differs();
        }
    }
}

public sealed class SheetMetalFlatDxfWriter : ISheetMetalFlatDxfWriter
{
    public void Write(SheetMetalFlatPattern blank, DrawingCaptionLanguage language, string path) =>
        SheetMetalFlatDxf.Write(blank, language, path);
}
