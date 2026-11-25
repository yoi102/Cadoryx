using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Sketching;

public enum SketchSolveStatus { UnderConstrained, FullyConstrained, Inconsistent, DidNotConverge, InvalidInput, LimitExceeded }
public sealed record SketchSolveOptions(double LinearToleranceMm=1e-7,double AngularTolerance=1e-9,int MaxIterations=80,
    int MaxVariables=256,int MaxEquations=512,double CurvatureTolerancePerMm=1e-7,double CurvatureRateTolerancePerMm2=1e-7)
{
    public void Validate()
    {
        CadGuard.Positive(LinearToleranceMm,AngularTolerance,CurvatureTolerancePerMm,CurvatureRateTolerancePerMm2);
        if(MaxIterations is <1 or >500||MaxVariables is <1 or >512||MaxEquations is <1 or >1024||AngularTolerance>1e-3||CurvatureTolerancePerMm>1e-3||CurvatureRateTolerancePerMm2>1e-3)
            throw new CadValidationException("Invalid sketch solve limits.");
    }
}
public sealed record SketchConstraintResidual(SketchConstraintId ConstraintId,double NormalizedResidual);
/// <summary>How a point (0 fixed, 1 slides along Direction, 2 free) or the radius of a circle (0 or 1) can still move at the solution.</summary>
public sealed record SketchEntityFreedom(SketchEntityId Entity,int DegreesOfFreedom,Point2d? Direction);
public sealed record SketchSolveReport(SketchSolveStatus Status,CadSketch? Solution,int? DegreesOfFreedom,int? Rank,
    int VariableCount,int EquationCount,int Iterations,double MaxNormalizedResidual,
    ImmutableArray<SketchConstraintId> ConflictingConstraints,ImmutableArray<SketchConstraintId> RedundantConstraints,
    ImmutableArray<SketchConstraintResidual> Residuals,string Diagnostic)
{
    /// <summary>
    /// After a failure that is not proved: relations that could not be solved together from the drawn position. When
    /// <see cref="UnsolvedTogetherIsMinimal"/>, leaving out any one of them solves the rest. Another start may still succeed.
    /// </summary>
    public ImmutableArray<SketchConstraintId> UnsolvedTogether {get;init;}=[];
    public bool UnsolvedTogetherIsMinimal {get;init;}
    /// <summary>Every relation in a dependency at the solution; <see cref="RedundantConstraints"/> are the later ones of them.</summary>
    public ImmutableArray<SketchConstraintId> DependentConstraints {get;init;}=[];
    /// <summary>Per point and circle, after a successful solve.</summary>
    public ImmutableArray<SketchEntityFreedom> Freedom {get;init;}=[];
    public SketchRegionRoute RegionRoute {get;init;}
    public bool Succeeded=>Solution is not null&&Status is SketchSolveStatus.UnderConstrained or SketchSolveStatus.FullyConstrained;
}
public interface ISketchConstraintSolver
{
    string Version {get;}
    Task<SketchSolveReport> SolveAsync(CadSketch sketch,SketchSolveOptions? options=null,CancellationToken cancellationToken=default);
}
