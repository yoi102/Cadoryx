using System.Collections.Immutable;

namespace Cadoryx.Db.Features;

public enum HoleHead { Plain=0, Counterbore=1, Countersink=2 }
public enum ClearanceFit { Close=0, Normal=1, Loose=2 }
/// <summary>
/// A clearance hole from a catalog. 2026-12-09 (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2): a size of the newer tables
/// (<see cref="ClearanceCatalogs"/>: ISO 273 M1.6–M64, inch #2–1") names its <see cref="Catalog"/> and <see cref="Size"/> and leaves
/// <see cref="NominalMm"/> zero; without a catalog it is the common metric M3–M16 size of <see cref="MetricClearanceHoles"/>.
/// </summary>
public sealed record MetricClearanceSpec(int NominalMm,ClearanceFit Fit)
{
    public string? Catalog {get;init;}
    public string? Size {get;init;}
    /// <summary>"M8" or "1/4"; the fit is shown apart.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Designation=>Catalog is null?"M"+NominalMm.ToString(System.Globalization.CultureInfo.InvariantCulture):Size??"";
}
/// <summary>Explicit, versioned common metric clearance catalog. Does not claim all standard sizes or threaded geometry.</summary>
public static class MetricClearanceHoles
{
    public const string Catalog="metric-clearance-common-v1";
    private static readonly Dictionary<int,double[]> Sizes=new()
    {[3]=[3.2,3.4,3.6],[4]=[4.3,4.5,4.8],[5]=[5.3,5.5,5.8],[6]=[6.4,6.6,7],[8]=[8.4,9,10],[10]=[10.5,11,12],[12]=[13,13.5,14.5],[16]=[17,17.5,18.5]};
    public static IReadOnlyList<int> Nominals=>Sizes.Keys.Order().ToArray();
    public static double Diameter(MetricClearanceSpec spec)=>spec.Catalog is not null||spec.Size is not null
        ?(spec.NominalMm==0&&spec.Catalog is {} catalog&&spec.Size is {} size&&Enum.IsDefined(spec.Fit)?ClearanceCatalogs.Find(catalog,size).Diameter(spec.Fit)
            :throw CadMessage.Failure("Db.UnsupportedCommonMetricClearanceDesignation","Unsupported common metric clearance designation."))
        :Enum.IsDefined(spec.Fit)&&Sizes.TryGetValue(spec.NominalMm,out var sizes)
        ?sizes[(int)spec.Fit]:throw CadMessage.Failure("Db.UnsupportedCommonMetricClearanceDesignation","Unsupported common metric clearance designation.");
}
/// <summary>Drills along negative frame Z from the authored entry plane. U/V locate the hole on that plane.</summary>
public sealed record HoleRecipe(GeometryAssetRef Source,RigidTransform3d Frame,Point2d Position,double Diameter,
    bool Through=true,double Depth=0,HoleHead Head=HoleHead.Plain,double HeadDiameter=0,double HeadDepth=0,
    double HeadAngle=0,MetricClearanceSpec? Standard=null,Guid? Datum=null,Guid? DatumRevision=null,
    MetricThreadSpec? Thread=null):GeometryRecipe
{
    /// <summary>2026-12-09: the counterbore or countersink taken from a fastener; the head sizes must then equal its seat.</summary>
    public HoleSeatSpec? Seat {get;init;}
    /// <summary>
    /// 2026-12-09: a straight slot of this overall length (0 for a round hole), its width <see cref="Diameter"/>, its centre at
    /// <see cref="Position"/> and its long axis at <see cref="SlotAngle"/> radians from the frame's X axis.
    /// </summary>
    public double SlotLength {get;init;}
    public double SlotAngle {get;init;}
    /// <summary>Optional additional (U, V) hole positions on the same entry plane so one Hole feature can drill multiple identical holes.</summary>
    public ImmutableArray<Point2d> AdditionalPositions {get;init;}=[];
    [System.Text.Json.Serialization.JsonIgnore] public ImmutableArray<Point2d> AllPositions=>AdditionalPositions.IsDefaultOrEmpty?[Position]:[Position,..AdditionalPositions];
    [System.Text.Json.Serialization.JsonIgnore] public bool IsSlot=>SlotLength!=0;
    /// <summary>
    /// This hole in a frame whose local U axis is reversed, as a mirror copy's proper frame is: the U coordinate of every position and
    /// the slot's direction flip together, so each hole lands on the reflection of its seed (a slot's axis at -angle is its axis at π-angle).
    /// </summary>
    public HoleRecipe WithLocalUReversed()=>this with
    {
        Position=Position with{X=-Position.X},
        AdditionalPositions=AdditionalPositions.IsDefaultOrEmpty?AdditionalPositions:[..AdditionalPositions.Select(p=>p with{X=-p.X})],
        SlotAngle=SlotAngle==0?0:-SlotAngle
    };
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public double RecessDepth=>Head==HoleHead.Countersink?(HeadDiameter-Diameter)/(2*Math.Tan(HeadAngle/2)):HeadDepth;
    public override void Validate()
    {
        Source.Validate();Frame.Validate();CadGuard.Finite(Position.X,Position.Y,Diameter,Depth,HeadDiameter,HeadDepth,HeadAngle);
        if(!Enum.IsDefined(Head)||Diameter<=1e-6||Diameter>10000||Math.Abs(Position.X)>1_000_000||Math.Abs(Position.Y)>1_000_000||
            (Datum is null)!=(DatumRevision is null)||Datum==Guid.Empty||DatumRevision==Guid.Empty||
            (Through?Depth!=0:Depth<=1e-6||Depth>1_000_000))
            throw CadMessage.Failure("Db.InvalidHoleDimensionsLocationIdentity","Invalid hole dimensions, location or identity.");
        if(Head==HoleHead.Plain&&(HeadDiameter!=0||HeadDepth!=0||HeadAngle!=0)||
            Head!=HoleHead.Plain&&(HeadDiameter<=Diameter+1e-6||HeadDiameter>10000)||
            Head==HoleHead.Counterbore&&(HeadDepth<=1e-6||HeadDepth>1_000_000||HeadAngle!=0)||
            Head==HoleHead.Countersink&&(HeadDepth!=0||HeadAngle<Math.PI/3||HeadAngle>5*Math.PI/6)||
            !Through&&Head!=HoleHead.Plain&&RecessDepth>=Depth-1e-6)
            throw CadMessage.Failure("Db.InvalidCounterboreCountersinkDimensionsBlind","Invalid counterbore/countersink dimensions or blind-hole remaining depth.");
        if(Standard is {} spec&&Math.Abs(Diameter-MetricClearanceHoles.Diameter(spec))>1e-10)
            throw CadMessage.Failure("Db.ClearanceDiameterDiffersCatalogDetach","Clearance diameter differs from its catalog. Detach the standard to edit a custom diameter.");
        if(!AdditionalPositions.IsDefaultOrEmpty)
        {
            if(AdditionalPositions.Length>255)throw CadMessage.Failure("Db.InvalidHoleDimensionsLocationIdentity","Invalid hole dimensions, location or identity.");
            var all=AllPositions;
            for(int i=0;i<all.Length;i++)
            {
                CadGuard.Finite(all[i].X,all[i].Y);
                if(Math.Abs(all[i].X)>1_000_000||Math.Abs(all[i].Y)>1_000_000)throw CadMessage.Failure("Db.InvalidHoleDimensionsLocationIdentity","Invalid hole dimensions, location or identity.");
                for(int j=i+1;j<all.Length;j++)
                    if(double.Hypot(all[i].X-all[j].X,all[i].Y-all[j].Y)<1e-4)throw CadMessage.Failure("Db.InvalidHoleDimensionsLocationIdentity","Invalid hole dimensions, location or identity.");
            }
        }
        Thread?.ValidateForHole(Diameter,Through,Depth,Head,Standard);
        HoleStandardRules.Validate(this);
    }
    public HoleRecipe Refresh(DocumentSnapshot doc,DefinitionId owner)
    {
        if(Datum is not {} id)return this;
        if(!doc.Datums.Planes.TryGetValue(id,out var plane)||plane.PartId!=owner)
            throw CadMessage.Failure("Db.HoleDatumMissingBelongsAnother","Hole datum is missing or belongs to another part. Reselect or detach explicitly.");
        if(plane.IsStale)throw new DatumSourceUnavailableException();
        return this with{Frame=plane.Frame,DatumRevision=plane.Revision};
    }
    public void ValidateApplied(DocumentSnapshot doc,FeatureDefinition feature)
    {
        if(feature.Inputs.Length!=1||!doc.Features.TryGetValue(feature.Inputs[0],out var source)||source.PartId!=feature.PartId||
            !feature.IsStale&&(source.Result!=Source||source.IsStale||source.IsSuppressed))throw CadMessage.Failure("Db.HoleSourceFeatureIdentityNot","Hole source feature identity is not current.");
        var current=feature.IsStale?this:Refresh(doc,feature.PartId);
        if(!feature.IsStale&&(current.DatumRevision!=DatumRevision||!DatumPlanes.SameFrame(current.Frame,Frame)))throw CadMessage.Failure("Db.HoleDatumCacheStale","Hole datum cache is stale.");
    }
    public bool Equals(HoleRecipe? other)=>other is not null&&Source==other.Source&&Frame==other.Frame&&Position==other.Position&&
        Diameter.Equals(other.Diameter)&&Through==other.Through&&Depth.Equals(other.Depth)&&Head==other.Head&&
        HeadDiameter.Equals(other.HeadDiameter)&&HeadDepth.Equals(other.HeadDepth)&&HeadAngle.Equals(other.HeadAngle)&&
        Standard==other.Standard&&Datum==other.Datum&&DatumRevision==other.DatumRevision&&Thread==other.Thread&&
        Seat==other.Seat&&SlotLength.Equals(other.SlotLength)&&SlotAngle.Equals(other.SlotAngle)&&
        (AdditionalPositions.IsDefaultOrEmpty?other.AdditionalPositions.IsDefaultOrEmpty:!other.AdditionalPositions.IsDefaultOrEmpty&&AdditionalPositions.SequenceEqual(other.AdditionalPositions));
    public override int GetHashCode()
    {
        var hash=new HashCode();
        hash.Add(Source);hash.Add(Frame);hash.Add(Position);hash.Add(Diameter);hash.Add(Through);hash.Add(Depth);
        hash.Add(Head);hash.Add(HeadDiameter);hash.Add(HeadDepth);hash.Add(HeadAngle);hash.Add(Standard);
        hash.Add(Datum);hash.Add(DatumRevision);hash.Add(Thread);hash.Add(Seat);hash.Add(SlotLength);hash.Add(SlotAngle);
        if(!AdditionalPositions.IsDefaultOrEmpty)foreach(var p in AdditionalPositions)hash.Add(p);
        return hash.ToHashCode();
    }
}
