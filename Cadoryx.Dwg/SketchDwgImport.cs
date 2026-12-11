using System.Collections.Immutable;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using Cadoryx.Db;
using Point2d=Cadoryx.Db.Features.Point2d;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using CSMath;

namespace Cadoryx.Dwg;

/// <summary>
/// Reads the model entities of a DWG file (R14 to 2018) that a sketch can take exactly: lines, circles, arcs, polylines with bulges, ellipses, splines and
/// points in the XY plane. Everything else is counted and left out, as with DXF files. ACadSharp reads the file.
/// </summary>
public static class SketchDwgImport
{
    public const long MaximumBytes=256L*1024*1024;

    public static SketchDxfContent Read(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>MaximumBytes)throw CadMessage.Failure("IO.DWGFileTooLarge","The DWG file is too large.");
        return Read(stream);
    }
    public static SketchDxfContent Read(Stream stream)
    {
        if(stream.CanSeek&&stream.Length>MaximumBytes)throw CadMessage.Failure("IO.DWGFileTooLarge","The DWG file is too large.");
        var skipped=new SortedDictionary<string,int>(StringComparer.Ordinal);var document=Open(stream);
        var (unit,factor)=Units(document.Header.InsUnits);var entities=ImmutableArray.CreateBuilder<SketchDxfEntity>();
        void Skip(string type)=>skipped[type]=skipped.GetValueOrDefault(type)+1;
        void CheckLimit(){if(entities.Count>SketchDxfImport.MaximumEntities)throw CadMessage.Failure("IO.SketchTakesUpDWGEntities",$"A sketch takes up to {SketchDxfImport.MaximumEntities} DWG entities.",SketchDxfImport.MaximumEntities);}
        Point2d P(XYZ p)=>new(Finite(p.X)*factor,Finite(p.Y)*factor);
        void Segment(Point2d a,Point2d b){if(double.Hypot(a.X-b.X,a.Y-b.Y)<=1e-6)Skip("LINE (no length)");else{entities.Add(new DxfLine(a,b));CheckLimit();}}
        void Polyline((Point2d Point,double Bulge)[] v,bool closed)
        {
            for(int i=0;i<(closed?v.Length:v.Length-1);i++)
            {
                var a=v[i].Point;var b=v[(i+1)%v.Length].Point;double bulge=Finite(v[i].Bulge);
                if(double.Hypot(a.X-b.X,a.Y-b.Y)<=1e-6)continue;
                if(Math.Abs(bulge)<1e-12){Segment(a,b);continue;}
                entities.Add(new DxfArc(a,new((a.X+b.X)/2+bulge*(b.Y-a.Y)/2,(a.Y+b.Y)/2-bulge*(b.X-a.X)/2),b));
                CheckLimit();
            }
        }
        foreach(var entity in document.Entities)
        {
            string type=entity.ObjectName;
            switch(entity)
            {
                case Arc arc when Flat(arc.Normal,arc.Thickness,arc.Center.Z):
                {
                    var c=P(arc.Center);double r=Positive(arc.Radius)*factor,from=Finite(arc.StartAngle),to=Finite(arc.EndAngle);
                    double span=SketchDxfImport.PositiveAngleSpan(from,to),start=SketchDxfImport.NormalizeLargeAngle(from);
                    Point2d On(double a)=>new(c.X+r*Math.Cos(a),c.Y+r*Math.Sin(a));
                    if(span>=Math.Tau-1e-12)entities.Add(new DxfCircle(c,r));else entities.Add(new DxfArc(On(start),On(start+span/2),On(start+span)));break;
                }
                case Circle circle when entity is not Arc&&Flat(circle.Normal,circle.Thickness,circle.Center.Z):entities.Add(new DxfCircle(P(circle.Center),Positive(circle.Radius)*factor));break;
                case Line line when Flat(line.Normal,line.Thickness,line.StartPoint.Z,line.EndPoint.Z):Segment(P(line.StartPoint),P(line.EndPoint));break;
                case Point point when Flat(point.Normal,point.Thickness,point.Location.Z):entities.Add(new DxfPoint(P(point.Location)));break;
                case Ellipse ellipse when Flat(ellipse.Normal,ellipse.Thickness,ellipse.Center.Z,ellipse.MajorAxisEndPoint.Z):
                {
                    var major=P(ellipse.MajorAxisEndPoint);double ratio=Positive(ellipse.RadiusRatio),from=Finite(ellipse.StartParameter),to=Finite(ellipse.EndParameter);
                    double span=SketchDxfImport.PositiveAngleSpan(from,to),start=SketchDxfImport.NormalizeLargeAngle(from);
                    var geometry=new SketchEllipseGeometry(P(ellipse.Center),major,new(-major.Y*ratio,major.X*ratio),start,Math.Min(Math.Tau,span));geometry.Validate();entities.Add(new DxfEllipse(geometry));break;
                }
                case LwPolyline poly when Flat(poly.Normal,poly.Thickness,poly.Elevation):
                    Polyline([..poly.Vertices.Select(v=>(new Point2d(Finite(v.Location.X)*factor,Finite(v.Location.Y)*factor),v.Bulge))],poly.IsClosed);break;
                case Polyline2D poly when Flat(poly.Normal,poly.Thickness,poly.Elevation)&&poly.SmoothSurface==SmoothSurfaceType.NoSmooth&&
                    poly.Vertices.All(v=>(v.Flags&(VertexFlags.SplineVertexFromSplineFitting|VertexFlags.SplineFrameControlPoint|VertexFlags.CurveFittingExtraVertex))==0):
                    Polyline([..poly.Vertices.Select(v=>(P(v.Location),v.Bulge))],poly.IsClosed);break;
                case Spline spline:Spline(spline);break;
                case Arc or Circle or Line or Point or Ellipse or LwPolyline or Polyline2D:Skip(type+" (3D)");break;
                default:Skip(type);break;
            }
            if(entities.Count>SketchDxfImport.MaximumEntities)throw CadMessage.Failure("IO.SketchTakesUpDWGEntities",$"A sketch takes up to {SketchDxfImport.MaximumEntities} DWG entities.",SketchDxfImport.MaximumEntities);
        }
        return new(entities.ToImmutable(),[..skipped.Select(s=>(s.Key,s.Value))],unit);

        void Spline(Spline spline)
        {
            if(spline.ControlPoints.Any(p=>p.Z!=0)||spline.FitPoints.Any(p=>p.Z!=0)){Skip("SPLINE (3D)");return;}
            int degree=spline.Degree,count=spline.ControlPoints.Count;var knots=spline.Knots.Select(Finite).ToArray();var weights=spline.Weights.Select(Finite).ToArray();
            // A spline stored only by points to pass through is not a curve this program can take without choosing it.
            if(degree<1||count<2||knots.Length!=count+degree+1||weights.Length!=0&&weights.Length!=count){Skip("SPLINE (incomplete)");return;}
            if(weights.Length>0&&weights.All(w=>w==weights[0]))weights=[];
            var distinct=new List<double>();var multiplicities=new List<int>();
            foreach(double k in knots){if(distinct.Count>0&&Math.Abs(k-distinct[^1])<=1e-12*Math.Max(1,Math.Abs(k)))multiplicities[^1]++;else{distinct.Add(k);multiplicities.Add(1);}}
            var geometry=new SketchFreeformGeometry(SketchFreeformKind.BSpline,[..spline.ControlPoints.Select(P)],[..weights],[..distinct],[..multiplicities],degree,false,knots[degree],knots[count]);
            try{geometry.Validate();}catch(CadValidationException){Skip("SPLINE (unsupported)");return;}
            entities.Add(new DxfSpline(geometry));
        }
    }
    /// <summary>Reads a file strictly: what the reader reports as an error is an error here.</summary>
    internal static CadDocument Open(Stream stream)
    {
        var errors=new List<string>();
        try
        {
            var document=DwgReader.Read(stream,new DwgReaderConfiguration{Failsafe=false},(_,e)=>{if(e.NotificationType==NotificationType.Error)lock(errors)errors.Add(e.Message);});
            if(errors.Count>0){string first=string.Join("; ",errors.Take(3));throw CadMessage.Failure("IO.DwgNotReadCompletely","The DWG file could not be read completely: "+first,first);}
            return document;
        }
        catch(Exception error) when(error is not (CadValidationException or OutOfMemoryException or OperationCanceledException))
        {throw CadMessage.Failure("IO.DwgNotRead","The DWG file could not be read: "+error.Message,error.Message);}
    }
    private static (string Unit,double Factor) Units(UnitsType unit)=>unit switch
    {
        UnitsType.Inches=>("in",25.4),UnitsType.Feet=>("ft",304.8),UnitsType.Millimeters=>("mm",1),UnitsType.Centimeters=>("cm",10),UnitsType.Meters=>("m",1000),
        UnitsType.Microns=>("µm",.001),UnitsType.Decimeters=>("dm",100),UnitsType.Unitless=>("mm (not stated)",1),
        _=>throw CadMessage.Failure("IO.DWGLengthUnitNotSupported",$"The DWG length unit {unit} is not supported.",unit)
    };
    private static double Finite(double v)=>double.IsFinite(v)?v:throw CadMessage.Failure("IO.DWGFileHoldsNumberNot","The DWG file holds a number that is not finite.");
    private static double Positive(double v)=>Finite(v)>0?v:throw CadMessage.Failure("IO.DWGRadiusRatioPositive","A DWG radius or ratio must be positive.");
    private static bool Flat(XYZ normal,double thickness,params ReadOnlySpan<double> heights)
    {
        if(normal.X!=0||normal.Y!=0||!(normal.Z>0)||thickness!=0)return false;
        foreach(var z in heights)if(z!=0)return false;
        return true;
    }
}

public sealed class SketchDwgReader : ISketchDwgReader
{
    public SketchDxfContent Read(string path) => SketchDwgImport.Read(path);
}
