using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

internal static partial class MessagePackSections
{
    /// <summary>Numbers [kind, width, height, wall, closed, point count, x0, y0, z0, x1, …] and, when non-zero, the section rotation last.</summary>
    private static PackRecipe PackStructuralMember(StructuralMemberRecipe recipe)=>new("structural-member",
        [(int)recipe.Kind,recipe.Width,recipe.Height,recipe.Wall,recipe.Closed?1:0,recipe.Path.Length,..recipe.Path.SelectMany(p=>new[]{p.X,p.Y,p.Z}),
         ..(recipe.RotationDegrees==0?Array.Empty<double>():[recipe.RotationDegrees])],
        null,[],[],0);

    private static bool OnlyCoreFields(PackRecipe value)=>value.Placement is null&&value.Profile is {Length:0}&&value.Operation==0&&
        value.Holes is null&&value.PolygonHoles is null&&value.MixedCurves is null&&value.MixedHoles is null&&value.Islands is null&&
        value.SplineControls is null&&value.SplineHoles is null&&value.SplineKnots is null&&value.SplineHoleKnots is null&&
        value.Repetition is null&&value.Hole is null&&value.Extrusion is null&&value.Guided is null&&value.FaceFeature is null&&
        value.RevolveAxis is null&&value.HolePattern is null&&value.ExtrusionPattern is null;

    private static StructuralMemberRecipe ReadStructuralMember(PackRecipe value)
    {
        static bool Integral(double x)=>double.IsFinite(x)&&x==Math.Floor(x)&&Math.Abs(x)<=int.MaxValue;
        if(value.Numbers is not {Length:>=6} n||!OnlyCoreFields(value)||value.Sources is not {Length:0}||!Integral(n[0])||n[4] is not (0 or 1)||
            !Integral(n[5])||n[5] is < 2 or > StructuralMemberRecipe.MaxPoints||n.Length!=6+3*(int)n[5]&&n.Length!=7+3*(int)n[5])
            throw new CadMessage("IO.UnexpectedStructuralMemberPayloadCompanion","Unexpected structural member payload or companion.").Corrupt();
        var path=Enumerable.Range(0,(int)n[5]).Select(i=>new Vector3d(n[6+3*i],n[7+3*i],n[8+3*i])).ToImmutableArray();
        var recipe=new StructuralMemberRecipe((StructuralProfileKind)(int)n[0],n[1],n[2],n[3],path,n[4]==1){RotationDegrees=n.Length==7+3*(int)n[5]?n[^1]:0};
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }

    private static FilletWeldRecipe ReadFilletWeld(PackRecipe value)
    {
        if(value.Numbers is not {Length:1}||!OnlyCoreFields(value)||value.Sources is not {Length:2})
            throw new CadMessage("IO.UnexpectedFilletWeldPayloadCompanion","Unexpected fillet weld payload or companion.").Corrupt();
        var recipe=new FilletWeldRecipe(value.Sources.Select(G).ToImmutableArray(),value.Numbers[0]);
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
}

internal static partial class MessagePackSections
{
    /// <summary>Numbers [curve, bend radius, closed, point count, x0, y0, z0, …] and optionally [constraint count, (kind, a, b, value)…].</summary>
    private static Sketch3DRecipe ReadSketch3D(PackRecipe value)
    {
        static bool Integral(double x)=>double.IsFinite(x)&&x==Math.Floor(x)&&Math.Abs(x)<=int.MaxValue;
        if(value.Numbers is not {Length:>=4} n||!OnlyCoreFields(value)||value.Sources is not {Length:0}||!Integral(n[0])||n[2] is not (0 or 1)||
            !Integral(n[3])||n[3] is < 2 or > Sketch3DRecipe.MaxPoints||n.Length<4+3*(int)n[3])
            throw new CadMessage("IO.UnexpectedThreeDSketchPayloadCompanion","Unexpected 3D sketch payload or companion.").Corrupt();
        int tail=4+3*(int)n[3];var constraints=ImmutableArray.CreateBuilder<Sketch3DConstraint>();
        if(n.Length>tail)
        {
            if(!Integral(n[tail])||n[tail] is < 1 or > Sketch3DSolver.MaxConstraints||n.Length!=tail+1+4*(int)n[tail])throw new CadMessage("IO.MalformedThreeDSketchConstraints","Malformed 3D sketch constraints.").Corrupt();
            for(int i=tail+1;i<n.Length;i+=4)
            {
                if(!Integral(n[i])||!Integral(n[i+1])||!Integral(n[i+2]))throw new CadMessage("IO.MalformedThreeDSketchConstraint","Malformed 3D sketch constraint.").Corrupt();
                constraints.Add(new((Sketch3DConstraintKind)(int)n[i],(int)n[i+1],(int)n[i+2],n[i+3]));
            }
        }
        var recipe=new Sketch3DRecipe([..Enumerable.Range(0,(int)n[3]).Select(i=>new Vector3d(n[4+3*i],n[5+3*i],n[6+3*i]))],(Sketch3DCurve)(int)n[0],n[1],n[2]==1)
            {Constraints=constraints.ToImmutable()};
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
    private static PipeRecipe ReadPipe(PackRecipe value)
    {
        if(value.Numbers is not {Length:2}||!OnlyCoreFields(value)||value.Sources is not {Length:1})throw new CadMessage("IO.UnexpectedPipePayloadCompanion","Unexpected pipe payload or companion.").Corrupt();
        var recipe=new PipeRecipe(G(value.Sources[0]),value.Numbers[0],value.Numbers[1]);
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
}
