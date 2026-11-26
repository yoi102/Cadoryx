using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// The words shown for a drivable field of a parameter target. The stored property names (Radius, Flange0.StartInset,
/// Contour:…:Radius) are identities, not text: an unknown name is shown as it is rather than hidden.
/// </summary>
public static class ParameterFieldLabels
{
    private static string F(string format,params object[] args)=>string.Format(CultureInfo.CurrentCulture,format,args);
    public static string Label(DocumentSnapshot doc,ParameterTarget target)
    {
        string property=target.Property;
        if(target.Kind==ParameterTargetKind.Feature&&doc.Features.TryGetValue(new(target.Owner),out var feature))
        {
            if(feature.Recipe is DraftRecipe draft)
            {
                int index=draft.Programs.Select(p=>p.AngleProperty).ToList().IndexOf(property);
                if(index>=0)return F(Strings.ParamFieldDraftFormat,index+1);
            }
            if(feature.Recipe is ContourLocalRecipe contour&&Contour(contour,property) is {} label)return label;
        }
        int dot=property.IndexOf('.');
        if(property.StartsWith("Flange",StringComparison.Ordinal)&&dot>6&&
            int.TryParse(property.AsSpan(6,dot-6),NumberStyles.None,CultureInfo.InvariantCulture,out int flange))
            return F(Strings.ParamFieldFlangeFormat,flange+1,Simple(property[(dot+1)..]));
        if(property.StartsWith("Constraint",StringComparison.Ordinal)&&property.EndsWith(".Value",StringComparison.Ordinal)&&property.Length>16&&
            int.TryParse(property.AsSpan(10,property.Length-16),NumberStyles.None,CultureInfo.InvariantCulture,out int constraint))
            return F(Strings.ParamFieldConstraintFormat,constraint+1);
        return Simple(property);
    }
    private static string? Contour(ContourLocalRecipe recipe,string property)
    {
        var parts=property.Split(':');
        if(parts.Length is not (3 or 4)||parts[0]!="Contour"||!Guid.TryParseExact(parts[1],"N",out var id))return null;
        int program=recipe.Programs.Select(p=>p.Id).ToList().IndexOf(id);
        if(program<0)return null;
        string field=parts[2];
        if(parts.Length==4&&Guid.TryParseExact(parts[3],"N",out var row))
        {
            int index=recipe.Programs[program].Radius switch
            {
                SampledContourRadius law=>law.Samples.Select(s=>s.Id).ToList().IndexOf(row),
                SplineContourRadius law=>law.Poles.Select(s=>s.Id).ToList().IndexOf(row),
                _=>-1
            };
            if(index<0)return null;
            field=F(parts[2]=="PoleRadius"?Strings.ParamFieldPoleFormat:Strings.ParamFieldSampleFormat,index+1);
        }
        else field=Simple(field);
        return F(Strings.ParamFieldContourFormat,program+1,field);
    }
    /// <summary>The label of one plain field name; a name that is not known is returned unchanged.</summary>
    public static string Simple(string property)=>property switch
    {
        "Radius"=>Strings.ParamFieldRadius,"Height"=>Strings.ParamFieldHeight,"BottomRadius"=>Strings.ParamFieldBottomRadius,
        "TopRadius"=>Strings.ParamFieldTopRadius,"MajorRadius"=>Strings.ParamFieldMajorRadius,"MinorRadius"=>Strings.ParamFieldMinorRadius,
        "TopX"=>Strings.ParamFieldTopX,"Distance"=>Strings.ParamFieldDistance,"Backward"=>Strings.ParamFieldBackward,
        "Angle"=>Strings.ParamFieldAngle,"Count"=>Strings.ParamFieldCount,"Spacing"=>Strings.ParamFieldSpacing,
        "Diameter"=>Strings.ParamFieldDiameter,"Depth"=>Strings.ParamFieldDepth,"ThreadDepth"=>Strings.ParamFieldThreadDepth,
        "U"=>Strings.ParamFieldU,"V"=>Strings.ParamFieldV,"HeadDiameter"=>Strings.ParamFieldHeadDiameter,
        "HeadDepth"=>Strings.ParamFieldHeadDepth,"HeadAngle"=>Strings.ParamFieldHeadAngle,"Thickness"=>Strings.ParamFieldThickness,
        "Twist"=>Strings.ParamFieldTwist,"EndScale"=>Strings.ParamFieldEndScale,"Size"=>Strings.ParamFieldSize,
        "SecondDistance"=>Strings.ParamFieldSecondDistance,"StartRadius" or "First"=>Strings.ParamFieldStartRadius,
        "EndRadius" or "Last"=>Strings.ParamFieldEndRadius,"Offset"=>Strings.ParamFieldOffset,"Value"=>Strings.ParamFieldValue,
        "BendRadius"=>Strings.ParamFieldBendRadius,"KFactor"=>Strings.ParamFieldKFactor,"Length"=>Strings.ParamFieldLength,
        "StartInset"=>Strings.ParamFieldStartInset,"EndInset"=>Strings.ParamFieldEndInset,"Width"=>Strings.ParamFieldWidth,
        "Wall"=>Strings.ParamFieldWall,"Rotation"=>Strings.ParamFieldRotation,"OuterDiameter"=>Strings.ParamFieldOuterDiameter,
        "Leg"=>Strings.ParamFieldLeg,"FirstDerivative"=>Strings.ParamFieldFirstDerivative,"LastDerivative"=>Strings.ParamFieldLastDerivative,
        "ParameterA" or "ParameterB"=>F(Strings.ParamFieldParameterFormat,property[^1..]),
        "SeedA" or "SeedB"=>F(Strings.ParamFieldSeedFormat,property[^1..]),
        "LowerA" or "LowerB"=>F(Strings.ParamFieldLowerFormat,property[^1..]),
        "UpperA" or "UpperB"=>F(Strings.ParamFieldUpperFormat,property[^1..]),
        _=>property
    };
    /// <summary>An evaluated parameter value with its unit; angles are evaluated in radians and shown in degrees.</summary>
    public static string Value(double value,ParameterDimension dimension)=>dimension switch
    {
        ParameterDimension.Length=>value.ToString("G12",CultureInfo.CurrentCulture)+" mm",
        ParameterDimension.Angle=>(value*180/Math.PI).ToString("G12",CultureInfo.CurrentCulture)+"°",
        _=>value.ToString("G12",CultureInfo.CurrentCulture)
    };
}
