using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

internal static partial class MessagePackSections
{
    /// <summary>Header [thickness, radius, K, layout] then one row per flange. Layout bit 0 is the flat pattern;
    /// bit 1 marks six-value rows (edge, length, angle, direction, start inset, end inset); bit 2 closes corners;
    /// bit 3 marks eight-value rows that end with the start and end radius of the bend (-1 for that of the part).
    /// Older four-value rows have no insets. Base cut-outs use the profile hole fields; curved edges add a third value (bulge) to every outline point.</summary>
    private const int SheetMetalInsetRows=2,SheetMetalClosedCorners=4,SheetMetalRadii=8;

    private static PackRecipe PackSheetMetal(SheetMetalRecipe recipe)=>new("sheet-metal",
        [recipe.Thickness,recipe.BendRadius,recipe.KFactor,(recipe.Flat?1:0)|SheetMetalInsetRows|(recipe.CloseCorners?SheetMetalClosedCorners:0)|(recipe.Flanges.Any(f=>f.HasRadii)?SheetMetalRadii:0),
         ..recipe.Flanges.SelectMany(f=>(double[])[f.Edge,f.Length,f.AngleDegrees,(int)f.Direction,f.StartInset,f.EndInset,..recipe.Flanges.Any(g=>g.HasRadii)?new[]{f.StartRadius??-1,f.EndRadius??-1}:[]])],
        T(recipe.Placement),[],recipe.HasArcs?recipe.Profile.Select((p,i)=>new[]{p.X,p.Y,recipe.Bulges[i]}).ToArray():recipe.Profile.Select(p=>new[]{p.X,p.Y}).ToArray(),0,
        Holes:recipe.RoundCutouts.IsDefaultOrEmpty?null:recipe.RoundCutouts.Select(c=>new PackCircularHole(c.Center.X,c.Center.Y,c.Radius)).ToArray(),
        PolygonHoles:recipe.Cutouts.IsDefaultOrEmpty?null:recipe.Cutouts.Select(h=>new PackPolygonHole(h.Select(p=>new[]{p.X,p.Y}).ToArray())).ToArray());

    private static SheetMetalRecipe ReadSheetMetalRecipe(PackRecipe value)
    {
        static bool Integral(double x)=>double.IsFinite(x)&&x==Math.Floor(x)&&Math.Abs(x)<=int.MaxValue;
        int stride=value.Numbers is {Length:>=4} header&&Integral(header[3])&&((int)header[3]&SheetMetalInsetRows)!=0?((int)value.Numbers[3]&SheetMetalRadii)!=0?8:6:4;
        if(value.Numbers is not {Length:>=4} numbers||(numbers.Length-4)%stride!=0||value.Placement is null||value.Sources is not {Length:0}||
            value.Profile is not {Length:>0}||!value.Profile.All(p=>p is {Length:2})&&!value.Profile.All(p=>p is {Length:3})||value.Operation!=0||!Integral(numbers[3])||numbers[3] is < 0 or > 15||((int)numbers[3]&(SheetMetalRadii|SheetMetalInsetRows))==SheetMetalRadii||((int)numbers[3]&SheetMetalClosedCorners)!=0&&((int)numbers[3]&SheetMetalInsetRows)==0||
            value.Holes is {Length:>64}||value.PolygonHoles is {Length:>64}||value.PolygonHoles?.Any(h=>h?.Vertices is not {Length:>=3 and <=256}||h.Vertices.Any(p=>p is not {Length:2}))==true||value.MixedCurves is not null||value.MixedHoles is not null||value.Islands is not null||
            value.SplineControls is not null||value.SplineHoles is not null||value.SplineKnots is not null||value.SplineHoleKnots is not null||
            value.Repetition is not null||value.Hole is not null||value.Extrusion is not null||value.Guided is not null||value.FaceFeature is not null||
            value.RevolveAxis is not null||value.HolePattern is not null||value.ExtrusionPattern is not null)
            throw new CadMessage("IO.UnexpectedSheetMetalPayloadCompanion","Unexpected sheet metal payload or companion.").Corrupt();
        var flanges=ImmutableArray.CreateBuilder<SheetMetalFlange>();
        for(int i=4;i<numbers.Length;i+=stride)
        {
            if(!Integral(numbers[i])||!Integral(numbers[i+3]))throw new CadMessage("IO.InvalidSheetMetalFlangeIdentity","Invalid sheet metal flange identity.").Corrupt();
            flanges.Add(new((int)numbers[i],numbers[i+1],numbers[i+2],(SheetMetalBendDirection)(int)numbers[i+3],
                stride>=6?numbers[i+4]:0,stride>=6?numbers[i+5]:0)
                {StartRadius=stride==8&&numbers[i+6]!=-1?numbers[i+6]:null,EndRadius=stride==8&&numbers[i+7]!=-1?numbers[i+7]:null});
        }
        if(stride==8&&flanges.All(f=>!f.HasRadii))throw new CadMessage("IO.SheetMetalBendRadiiMissing","Sheet metal bend radii are missing.").Corrupt();
        var recipe=new SheetMetalRecipe(value.Profile.Select(p=>new Point2d(p[0],p[1])).ToImmutableArray(),numbers[0],numbers[1],numbers[2],
            flanges.ToImmutable(),T(value.Placement),((int)numbers[3]&1)==1)
        {
            CloseCorners=((int)numbers[3]&SheetMetalClosedCorners)!=0,
            Bulges=value.Profile[0].Length==3?value.Profile.Select(p=>p[2]).ToImmutableArray():[],
            RoundCutouts=value.Holes is null?[]:value.Holes.Select(h=>new CircularSketchRegion(new(h.X,h.Y),h.Radius)).ToImmutableArray(),
            Cutouts=value.PolygonHoles is null?[]:value.PolygonHoles.Select(h=>h.Vertices.Select(p=>new Point2d(p[0],p[1])).ToImmutableArray()).ToImmutableArray()
        };
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
}
