using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Xunit;

namespace Cadoryx.Tests.Assemblies;

/// <summary>
/// 2026-12-09 (A2): a mate keeps a distance between its faces and a direction. Which mates may carry them, and which way each direction
/// keeps the moving face or axis.
/// </summary>
public sealed class MateOptionsTests
{
    private static readonly DocumentId Document=DocumentId.New();
    private static readonly DefinitionId Part=DefinitionId.New();
    private static readonly Vector3d Z=new(0,0,1);
    private static AssemblyConstraint Mate(AssemblyConstraintKind kind,double offset=0,AssemblyMateAlignment alignment=AssemblyMateAlignment.Either)
    {
        bool axes=kind is not (AssemblyConstraintKind.Coincident or AssemblyConstraintKind.Distance);
        return new(AssemblyConstraintId.New(),"Mate",kind,new(Document,[ComponentSlotId.New()]),Part,new(Document,[ComponentSlotId.New()]),Part,
            PrimaryLocalAxis:axes?Z:default,SecondaryLocalAxis:axes?Z:default,OffsetMm:offset,Alignment:alignment);
    }
    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;

    [Theory]
    [InlineData(AssemblyConstraintKind.PlanarMate,2.5,AssemblyMateAlignment.Either,true)]
    [InlineData(AssemblyConstraintKind.PlanarMate,-2.5,AssemblyMateAlignment.Aligned,true)]
    [InlineData(AssemblyConstraintKind.Coaxial,0,AssemblyMateAlignment.Opposed,true)]
    [InlineData(AssemblyConstraintKind.ParallelAxes,0,AssemblyMateAlignment.Aligned,true)]
    // An offset is only a plane mate's; a plane mate's faces face each other unless flipped, so "opposed" is not one of its values.
    [InlineData(AssemblyConstraintKind.Coaxial,1,AssemblyMateAlignment.Either,false)]
    [InlineData(AssemblyConstraintKind.PlanarMate,0,AssemblyMateAlignment.Opposed,false)]
    // A distance or an angle relation has no direction to flip.
    [InlineData(AssemblyConstraintKind.Distance,0,AssemblyMateAlignment.Aligned,false)]
    [InlineData(AssemblyConstraintKind.AngleAxes,0,AssemblyMateAlignment.Opposed,false)]
    [InlineData(AssemblyConstraintKind.PlanarMate,double.NaN,AssemblyMateAlignment.Either,false)]
    [InlineData(AssemblyConstraintKind.PlanarMate,2e7,AssemblyMateAlignment.Either,false)]
    [InlineData(AssemblyConstraintKind.PlanarMate,0,(AssemblyMateAlignment)7,false)]
    public void OnlyAPlaneMateKeepsADistanceAndOnlyFacesAndAxesAreFlipped(AssemblyConstraintKind kind,double offset,AssemblyMateAlignment alignment,bool valid)
    {
        var mate=Mate(kind,offset,alignment);
        if(valid){mate.Validate(Document);Assert.True(mate.HasMateOptions);return;}
        Assert.Equal("Db.InvalidAssemblyConstraint",Key(Assert.Throws<CadValidationException>(()=>mate.Validate(Document))));
    }

    [Fact]
    public void EachDirectionKeepsTheMovingFaceOrAxisItsOwnWay()
    {
        var x=new Vector3d(1,0,0);var reversed=new Vector3d(-1,0,0);
        // A plane mate's faces face each other, or the same way once flipped.
        Assert.Equal(reversed,Mate(AssemblyConstraintKind.PlanarMate).TargetDirection(x,x));
        Assert.Equal(x,Mate(AssemblyConstraintKind.PlanarMate,alignment:AssemblyMateAlignment.Aligned).TargetDirection(x,reversed));
        // Axes kept either way follow the way the moving axis points now (the meaning of mates written before the flip).
        Assert.Equal(x,Mate(AssemblyConstraintKind.Coaxial).TargetDirection(x,new Vector3d(1,0.1,0)));
        Assert.Equal(reversed,Mate(AssemblyConstraintKind.Coaxial).TargetDirection(x,new Vector3d(-1,0.1,0)));
        Assert.Equal(x,Mate(AssemblyConstraintKind.Coaxial,alignment:AssemblyMateAlignment.Aligned).TargetDirection(x,reversed));
        Assert.Equal(reversed,Mate(AssemblyConstraintKind.ParallelAxes,alignment:AssemblyMateAlignment.Opposed).TargetDirection(x,x));
        // A mate written before has neither, and nothing new to declare in its file.
        Assert.False(Mate(AssemblyConstraintKind.PlanarMate).HasMateOptions);Assert.False(Mate(AssemblyConstraintKind.Coaxial).HasMateOptions);
        Assert.True(Mate(AssemblyConstraintKind.PlanarMate).CanFlip);Assert.False(Mate(AssemblyConstraintKind.Distance).CanFlip);Assert.False(Mate(AssemblyConstraintKind.Tangent).CanFlip);
    }
}
