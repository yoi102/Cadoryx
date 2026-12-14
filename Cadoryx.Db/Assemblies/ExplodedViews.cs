using System.Collections.Immutable;

namespace Cadoryx.Db.Assemblies;

/// <summary>One translational displacement step for a top-level assembly component in a saved exploded view.</summary>
public sealed record ExplodedViewStep(ComponentSlotId Slot,Vector3d Direction,double DistanceMm)
{
    public Vector3d Displacement=>Direction.Length>1e-12?Direction.Normalized()*DistanceMm:Vector3d.Zero;
    public void Validate()
    {
        CadGuard.Id(Slot);Direction.Validate();
        if(Direction.Length<=1e-12)throw CadMessage.Failure("Db.ExplodedStepDirectionZero","An exploded view step needs a direction.");
        if(!double.IsFinite(DistanceMm)||DistanceMm<0||DistanceMm>1e9)throw CadMessage.Failure("Db.ExplodedStepDistanceInvalid","An exploded view step moves its component zero or more mm.");
    }
}

/// <summary>A named multi-step exploded view configuration for an assembly.</summary>
public sealed record ExplodedViewDefinition(Guid Id,string Name,ImmutableArray<ExplodedViewStep> Steps)
{
    public const int MaxSteps=256;
    public void Validate()
    {
        if(Id==Guid.Empty)throw CadMessage.Failure("Db.InvalidConfiguration","Exploded view id must be non-empty.");
        CadGuard.Name(Name);
        if(Steps.IsDefault||Steps.Length>MaxSteps)throw CadMessage.Failure("Db.InvalidConfiguration","Invalid exploded view steps.");
        foreach(var step in Steps)step.Validate();
    }
}

/// <summary>Saved exploded view definitions for the document; empty when only default radial explosion is used.</summary>
public sealed record ExplodedViewBook(ImmutableArray<ExplodedViewDefinition> Views,Guid? Active=null)
{
    public const int MaxViews=64;
    public static ExplodedViewBook Empty {get;}=new([]);
    public bool IsEmpty=>Views.IsDefaultOrEmpty;
    public ExplodedViewDefinition? ActiveView=>Active is {} id?Views.FirstOrDefault(v=>v.Id==id):Views.FirstOrDefault();
    public void Validate()
    {
        if(Views.IsDefault||Views.Length>MaxViews)throw CadMessage.Failure("Db.InvalidConfigurationTable","Invalid exploded view table.");
        if(Views.Select(v=>v?.Id).Distinct().Count()!=Views.Length)throw CadMessage.Failure("Db.ConfigurationIdsUnique","Exploded view ids must be unique.");
        foreach(var view in Views)
        {
            if(view is null)throw CadMessage.Failure("Db.InvalidConfiguration","Invalid exploded view.");
            view.Validate();
        }
        if(Active is {} active&&Views.All(v=>v.Id!=active))throw CadMessage.Failure("Db.ActiveConfigurationMissing","The active exploded view is missing.");
    }
}
