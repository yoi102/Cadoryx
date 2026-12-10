using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Cadoryx.Db.Features;

/// <summary>The built-in forming tools (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5). The numbers are stored in files.</summary>
public enum SheetMetalFormTool
{
    /// <summary>A round dimple (emboss): diameter and depth on the picked face, side draft, die and punch radii.</summary>
    Dimple=0,
    /// <summary>An extruded (flanged) hole: the bore diameter and the height of its collar; the collar bends with the sheet's bend radius.</summary>
    ExtrudedHole=1,
    /// <summary>A louver: a tongue lanced along its front and raised at the front to the opening height, closed at both ends.</summary>
    Louver=2,
    /// <summary>A lanced bridge: a strip lanced along both sides and raised by its height between 45° ramps.</summary>
    LancedBridge=3,
}

/// <summary>
/// A forming tool placed at one or more points of one planar face of a sheet-metal body (2026-12-10, step 4 of
/// docs/CAD_WORKFLOW_COMPARISON.md 5.5). <see cref="Plane"/> has its origin on the picked face and its Z axis along the face's outward
/// normal; <see cref="Points"/> are the instances' centres in its X and Y. Every instance has the same tool and values, turned by
/// <see cref="AngleRadians"/> about the normal, and is formed <see cref="SheetMetalBendDirection.Up"/> (out of the picked face, along the
/// normal) or <see cref="SheetMetalBendDirection.Down"/> (into the material). The face is found again on every evaluation as the planar
/// face of the source in that plane that holds all the points, as a thread feature finds its cylinder; the sheet thickness is measured
/// there, not stored. The values a tool does not use are 0. The formed material keeps the thickness (see <see cref="SheetMetalForms"/>);
/// a flat pattern keeps the blank whole under each form and shows its outline, its centre and the cuts made before forming.
/// </summary>
public sealed record SheetMetalFormRecipe(GeometryAssetRef Source,RigidTransform3d Plane,ImmutableArray<Point2d> Points,SheetMetalFormTool Tool,
    SheetMetalBendDirection Direction,double AngleRadians,double Diameter,double Height,double DraftAngleRadians,double DieRadius,double PunchRadius,
    double Length,double Width,double BendRadius,double KFactor):GeometryRecipe,ISheetMetalFeatureRecipe
{
    /// <summary>The most instances one feature places.</summary>
    public const int MaximumPoints=256;
    /// <summary>The steepest side of a dimple, from the face normal.</summary>
    public const double MaximumDraftRadians=80*Math.PI/180;
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];

    /// <summary>The face's outward normal.</summary>
    [JsonIgnore] public Vector3d Normal=>Plane.Rotation.Rotate(Vector3d.UnitZ);
    /// <summary>The frame of the instance at <paramref name="point"/>: its origin there on the picked face, Z the normal, X turned by the angle.</summary>
    public RigidTransform3d InstanceFrame(Point2d point)=>Plane*RigidTransform3d.Translate(point.X,point.Y,0)*
        new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,AngleRadians));

    /// <summary>Whether the tool uses a value: the others must be 0.</summary>
    public static bool Uses(SheetMetalFormTool tool,string value)=>(tool,value) switch
    {
        (SheetMetalFormTool.Dimple,"Diameter" or "Height" or "DraftAngle" or "DieRadius" or "PunchRadius")=>true,
        (SheetMetalFormTool.ExtrudedHole,"Diameter" or "Height")=>true,
        (SheetMetalFormTool.Louver or SheetMetalFormTool.LancedBridge,"Length" or "Width" or "Height")=>true,
        // Every form keeps the sheet's bend radius and K-factor, which the features after it start from; a dimple bends with its own radii.
        (_,"KFactor" or "Angle" or "BendRadius")=>true,
        _=>false
    };

    public override void Validate()
    {
        Source.Validate();Plane.Validate();
        if(!Enum.IsDefined(Tool))throw CadMessage.Failure("Db.SheetMetalFormUnknownTool","Unknown forming tool.");
        if(Direction is not (SheetMetalBendDirection.Up or SheetMetalBendDirection.Down))throw CadMessage.Failure("Db.SheetMetalFormDirection","A form goes up or down.");
        if(Points.IsDefaultOrEmpty||Points.Length>MaximumPoints)
            throw CadMessage.Failure("Db.SheetMetalFormPointCount",$"A forming tool is placed at 1 to {MaximumPoints} points.",MaximumPoints);
        foreach(var p in Points)CadGuard.Finite(p.X,p.Y);
        for(int i=0;i<Points.Length;i++)for(int j=i+1;j<Points.Length;j++)
            if(double.Hypot(Points[i].X-Points[j].X,Points[i].Y-Points[j].Y)<1e-6)throw CadMessage.Failure("Db.SheetMetalFormDuplicatePoint","Two instances of the form are at the same point.");
        CadGuard.Finite(AngleRadians,Diameter,Height,DraftAngleRadians,DieRadius,PunchRadius,Length,Width,BendRadius,KFactor);
        if(Math.Abs(AngleRadians)>2*Math.PI+1e-12)throw CadMessage.Failure("Db.SheetMetalFormAngle","The angle of a form is at most one turn.");
        if(KFactor is <0 or >1)throw CadMessage.Failure("Db.SheetMetalFormKFactor","The K-factor is from 0 to 1.");
        foreach(var (name,value) in new[]{("Diameter",Diameter),("Height",Height),("DraftAngle",DraftAngleRadians),("DieRadius",DieRadius),("PunchRadius",PunchRadius),
            ("Length",Length),("Width",Width),("BendRadius",BendRadius)})
        {
            if(!Uses(Tool,name)){if(value!=0)throw CadMessage.Failure("Db.SheetMetalFormUnusedValue",$"This forming tool has no {name}.",name);continue;}
            if(value<0||value>100000)throw CadMessage.Failure("Db.SheetMetalFormValueRange",$"The {name} of a form must be from 0 to 100000.",name);
        }
        if(Height<=0)throw CadMessage.Failure("Db.SheetMetalFormHeight","The depth or height of a form must be positive.");
        switch(Tool)
        {
            case SheetMetalFormTool.Dimple or SheetMetalFormTool.ExtrudedHole when Diameter<=0:
                throw CadMessage.Failure("Db.SheetMetalFormDiameter","The diameter of a form must be positive.");
            case SheetMetalFormTool.Dimple when DraftAngleRadians>MaximumDraftRadians:
                throw CadMessage.Failure("Db.SheetMetalFormDraft","The side of a dimple is at most 80° from the normal.");
            case SheetMetalFormTool.Louver or SheetMetalFormTool.LancedBridge when Length<=0||Width<=0:
                throw CadMessage.Failure("Db.SheetMetalFormSize","The length and width of a form must be positive.");
        }
    }

    public bool Equals(SheetMetalFormRecipe? other)=>other is not null&&Source==other.Source&&Plane==other.Plane&&Points.SequenceEqual(other.Points)&&
        Tool==other.Tool&&Direction==other.Direction&&AngleRadians.Equals(other.AngleRadians)&&Diameter.Equals(other.Diameter)&&Height.Equals(other.Height)&&
        DraftAngleRadians.Equals(other.DraftAngleRadians)&&DieRadius.Equals(other.DieRadius)&&PunchRadius.Equals(other.PunchRadius)&&
        Length.Equals(other.Length)&&Width.Equals(other.Width)&&BendRadius.Equals(other.BendRadius)&&KFactor.Equals(other.KFactor);
    public override int GetHashCode()
    {
        var hash=new HashCode();hash.Add(Source);hash.Add(Plane);foreach(var p in Points)hash.Add(p);
        hash.Add(Tool);hash.Add(Direction);hash.Add(AngleRadians);hash.Add(Diameter);hash.Add(Height);hash.Add(Length);hash.Add(Width);hash.Add(BendRadius);hash.Add(KFactor);
        return hash.ToHashCode();
    }
}

/// <summary>The values of a forming tool that parameters can link to (angles in radians, as the recipe keeps them).</summary>
public static class SheetMetalFormParameters
{
    private static readonly string[] All=["Diameter","Height","DraftAngle","DieRadius","PunchRadius","Length","Width","BendRadius","KFactor","Angle"];
    public static IEnumerable<string> Keys(SheetMetalFormRecipe r)=>All.Where(k=>SheetMetalFormRecipe.Uses(r.Tool,k));
    public static bool Has(SheetMetalFormRecipe r,string property)=>Keys(r).Contains(property);
    public static bool IsAngle(string property)=>property is "DraftAngle" or "Angle";
    public static double Read(SheetMetalFormRecipe r,string property)=>property switch
    {
        "Diameter"=>r.Diameter,"Height"=>r.Height,"DraftAngle"=>r.DraftAngleRadians,"DieRadius"=>r.DieRadius,"PunchRadius"=>r.PunchRadius,
        "Length"=>r.Length,"Width"=>r.Width,"BendRadius"=>r.BendRadius,"KFactor"=>r.KFactor,"Angle"=>r.AngleRadians,
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
    public static SheetMetalFormRecipe Write(SheetMetalFormRecipe r,string property,double value)=>property switch
    {
        "Diameter"=>r with{Diameter=value},"Height"=>r with{Height=value},"DraftAngle"=>r with{DraftAngleRadians=value},"DieRadius"=>r with{DieRadius=value},
        "PunchRadius"=>r with{PunchRadius=value},"Length"=>r with{Length=value},"Width"=>r with{Width=value},"BendRadius"=>r with{BendRadius=value},
        "KFactor"=>r with{KFactor=value},"Angle"=>r with{AngleRadians=value},
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
    /// <summary>A short text of the tool and its size for the model tree, in millimetres.</summary>
    public static string Size(SheetMetalFormRecipe r)
    {
        static string N(double v)=>v.ToString("0.###",CultureInfo.InvariantCulture);
        return r.Tool switch
        {
            SheetMetalFormTool.Dimple or SheetMetalFormTool.ExtrudedHole=>"⌀"+N(r.Diameter)+" × "+N(r.Height),
            _=>N(r.Length)+" × "+N(r.Width)+" × "+N(r.Height)
        };
    }
}
