using System.Collections.Immutable;
using Cadoryx.Db;

namespace Cadoryx.IO;

internal static partial class MessagePackSections
{
    /// <summary>Header [thickness, radius, K, layout] then one row per flange. Layout bit 0 is the flat pattern;
    /// bit 1 marks six-value rows (edge, length, angle, direction, start inset, end inset). Older four-value rows have no insets.</summary>
    private const int SheetMetalInsetRows=2;

    private static PackRecipe PackSheetMetal(SheetMetalRecipe recipe)=>new("sheet-metal",
        [recipe.Thickness,recipe.BendRadius,recipe.KFactor,(recipe.Flat?1:0)|SheetMetalInsetRows,
         ..recipe.Flanges.SelectMany(f=>new double[]{f.Edge,f.Length,f.AngleDegrees,(int)f.Direction,f.StartInset,f.EndInset})],
        T(recipe.Placement),[],recipe.Profile.Select(p=>new[]{p.X,p.Y}).ToArray(),0);

    private static SheetMetalRecipe ReadSheetMetalRecipe(PackRecipe value)
    {
        static bool Integral(double x)=>double.IsFinite(x)&&x==Math.Floor(x)&&Math.Abs(x)<=int.MaxValue;
        int stride=value.Numbers is {Length:>=4} header&&header[3] is 2 or 3?6:4;
        if(value.Numbers is not {Length:>=4} numbers||(numbers.Length-4)%stride!=0||value.Placement is null||value.Sources is not {Length:0}||
            value.Profile is null||value.Profile.Any(p=>p is not {Length:2})||value.Operation!=0||numbers[3] is not (0 or 1 or 2 or 3)||
            value.Holes is not null||value.PolygonHoles is not null||value.MixedCurves is not null||value.MixedHoles is not null||value.Islands is not null||
            value.SplineControls is not null||value.SplineHoles is not null||value.SplineKnots is not null||value.SplineHoleKnots is not null||
            value.Repetition is not null||value.Hole is not null||value.Extrusion is not null||value.Guided is not null||value.FaceFeature is not null||
            value.RevolveAxis is not null||value.HolePattern is not null||value.ExtrusionPattern is not null)
            throw new InvalidDataException("Unexpected sheet metal payload or companion.");
        var flanges=ImmutableArray.CreateBuilder<SheetMetalFlange>();
        for(int i=4;i<numbers.Length;i+=stride)
        {
            if(!Integral(numbers[i])||!Integral(numbers[i+3]))throw new InvalidDataException("Invalid sheet metal flange identity.");
            flanges.Add(new((int)numbers[i],numbers[i+1],numbers[i+2],(SheetMetalBendDirection)(int)numbers[i+3],
                stride==6?numbers[i+4]:0,stride==6?numbers[i+5]:0));
        }
        var recipe=new SheetMetalRecipe(value.Profile.Select(p=>new Point2d(p[0],p[1])).ToImmutableArray(),numbers[0],numbers[1],numbers[2],
            flanges.ToImmutable(),T(value.Placement),((int)numbers[3]&1)==1);
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error);}
        return recipe;
    }
}
