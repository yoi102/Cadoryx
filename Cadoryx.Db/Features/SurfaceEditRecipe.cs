using System.Collections.Immutable;

namespace Cadoryx.Db.Features;

/// <summary>Surface modeling and controlled repair operations on existing exact bodies.</summary>
public enum SurfaceEditOperation
{
    /// <summary>Sew sheets/shells (Inputs ≥ 1) with <see cref="SurfaceEditRecipe.Value"/> as tolerance; Option 1 requires a closed solid.</summary>
    Sew=0,
    /// <summary>Trim the first input sheet by the second input. A solid tool keeps the part outside (Option 0) or inside (1) it;
    /// a sheet tool splits the sheet and keeps the side its normal points to (0) or the opposite side (1).</summary>
    Trim=1,
    /// <summary>Extend the single face of a sheet by <see cref="SurfaceEditRecipe.Value"/> mm; Option is a side mask (1 U-, 2 U+, 4 V-, 8 V+),
    /// or <see cref="SurfaceEditRecipe.FreeBoundary"/> to extend every face side of a (multi-face) sheet that lies wholly on its free boundary.</summary>
    Extend=2,
    /// <summary>Fill the closed free boundary number <see cref="SurfaceEditRecipe.Option"/> (largest first) of a sheet and sew it on;
    /// <see cref="SurfaceEditRecipe.Value"/> is the continuity with the adjacent sheet faces (0 = G0, 1 = G1, 2 = G2).</summary>
    Fill=3,
    /// <summary>Shape healing with <see cref="SurfaceEditRecipe.Value"/> as working precision; the result reports what changed.</summary>
    Repair=4,
    /// <summary>Flat pattern of an existing sheet-metal solid (planar faces joined by cylindrical bends): <see cref="SurfaceEditRecipe.Value"/>
    /// is the K-factor and <see cref="SurfaceEditRecipe.Option"/> the rank (largest first) of the planar face that stays fixed.</summary>
    Unfold=5,
    /// <summary>Freeform edit of a single untrimmed B-spline or Bezier face (other surfaces are converted to NURBS first): control point
    /// <see cref="SurfaceEditRecipe.Option"/> (row-major, U then V) moves <see cref="SurfaceEditRecipe.Value"/> mm along the surface normal.</summary>
    Deform=6,
    /// <summary>Continuity analysis: the body is unchanged and the report gives the G0 gap, G1 angle and curvature jump across every shared edge.</summary>
    Analyze=7,
    /// <summary>Replace face: the face of the first input (a solid) numbered <see cref="SurfaceEditRecipe.Option"/> (−1 = the face nearest to the
    /// replacement) is replaced by the second input's surface; the solid is extended or cut back to it and the sheet stays as a dependency.</summary>
    ReplaceFace=8
}

public enum SurfaceTrimKeep { Outside=0, Inside=1 }

public sealed record SurfaceEditRecipe(SurfaceEditOperation Operation,ImmutableArray<GeometryAssetRef> Inputs,double Value=0,int Option=0):GeometryRecipe
{
    public const int AllSides=15;
    /// <summary>Extend option: every face side lying on the sheet's free boundary.</summary>
    public const int FreeBoundary=16;
    public override IEnumerable<GeometryAssetRef> AssetInputs=>Inputs.IsDefault?[]:Inputs;

    public static int InputCount(SurfaceEditOperation operation,int requested)=>operation switch
    {
        SurfaceEditOperation.Sew=>Math.Clamp(requested,1,256),
        SurfaceEditOperation.Trim or SurfaceEditOperation.ReplaceFace=>2,
        _=>1
    };

    public override void Validate()
    {
        if(!Enum.IsDefined(Operation)||Inputs.IsDefaultOrEmpty)throw CadMessage.Failure("Db.ChooseSurfaceOperationInputBodies","Choose a surface operation and its input bodies.");
        foreach(var input in Inputs)input.Validate();
        if(Inputs.Length!=InputCount(Operation,Inputs.Length)||Inputs.Distinct().Count()!=Inputs.Length)
            throw CadMessage.Failure("Db.SurfaceOperationWrongNumberDistinct","The surface operation has the wrong number of distinct inputs.");
        if(!double.IsFinite(Value))throw CadMessage.Failure("Db.SurfaceOperationValueFinite","Surface operation value must be finite.");
        bool valid=Operation switch
        {
            SurfaceEditOperation.Sew=>Value is > 0 and <= 10&&Option is 0 or 1,
            SurfaceEditOperation.Trim=>Value==0&&Option is 0 or 1,
            SurfaceEditOperation.Extend=>Value is > 0 and <= 100_000&&(Option is >= 1 and <= AllSides||Option==FreeBoundary),
            SurfaceEditOperation.Fill=>Value is 0 or 1 or 2&&Option is >= 0 and < 1024,
            SurfaceEditOperation.Repair=>Value is > 0 and <= 10&&Option==0,
            SurfaceEditOperation.Unfold=>Value is >= 0 and <= 1&&Option is >= 0 and < 1024,
            SurfaceEditOperation.Deform=>Value!=0&&Math.Abs(Value)<=100_000&&Option is >= 0 and < 1_048_576,
            SurfaceEditOperation.Analyze=>Value==0&&Option==0,
            SurfaceEditOperation.ReplaceFace=>Value==0&&Option is >= -1 and < 4096,
            _=>false
        };
        if(!valid)throw CadMessage.Failure("Db.SurfaceOperationParametersOutsideTheir","Surface operation parameters are outside their allowed range.");
    }
}
