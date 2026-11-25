namespace Cadoryx.Commands.Assemblies;

/// <summary>
/// Budgets may be reduced for an interactive caller, never raised above the supported solver envelope. Instances, relations and time are
/// counted for each independent block; the totals and the total time bound the whole solve.
/// </summary>
public sealed record AssemblySolveOptions(int MaxInstances=64,int MaxRelations=256,int MaxIterations=100,
    TimeSpan? TimeBudget=null,int MaxTotalInstances=1024,int MaxTotalRelations=4096)
{
    internal TimeSpan Budget=>TimeBudget??TimeSpan.FromSeconds(5);
    /// <summary>The whole solve, with all its blocks.</summary>
    internal TimeSpan TotalBudget=>Budget*6;
    internal void Validate()
    {
        if(MaxInstances is <1 or >64||MaxRelations is <1 or >256||MaxIterations is <1 or >100||
            MaxTotalInstances is <1 or >1024||MaxTotalRelations is <1 or >4096||
            Budget<=TimeSpan.Zero||Budget>TimeSpan.FromSeconds(5))
            throw new ArgumentOutOfRangeException(nameof(AssemblySolveOptions));
    }
}

public enum AssemblySolveFailureReason
{None,InvalidReference,LimitExceeded,SharedParent,TimeBudget,IterationLimit,SingularJacobian,NoConvergence,InvalidCandidate}
