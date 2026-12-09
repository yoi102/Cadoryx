using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>What a hole is made for (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2).</summary>
public enum HoleKind{Custom,Clearance,Tapped,Pipe}
public sealed record HoleKindChoice(HoleKind Value,string Label);
public sealed record HoleStandardChoice(HoleStandard Value,string Label);
/// <summary>A fastener whose seat a counterbore or countersink takes; "" for none, when its sizes are typed.</summary>
public sealed record HoleSeatChoice(string Fastener,string Label);

/// <summary>
/// The hole's standard, type, size and fit, its fastener's seat and its slot (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2):
/// the form goes standard (ISO metric or unified inch), type (a size of one's own, a clearance hole, a tapped hole or a pipe thread),
/// size, then the clearance class, as the SOLIDWORKS Hole Wizard does. A clearance size or thread gives the diameter; a fastener chosen
/// for a counterbore or countersink gives the head's sizes until it is set back to none, when they can be typed.
/// </summary>
public partial class HoleEditorViewModel
{
    public IReadOnlyList<HoleStandardChoice> Standards {get;}=[new(HoleStandard.IsoMetric,Strings.HoleStandardIso),new(HoleStandard.UnifiedInch,Strings.HoleStandardInch)];
    public IReadOnlyList<HoleKindChoice> Kinds {get;}=[new(HoleKind.Custom,Strings.HoleKindCustom),new(HoleKind.Clearance,Strings.HoleKindClearance),
        new(HoleKind.Tapped,Strings.HoleKindTapped),new(HoleKind.Pipe,Strings.HoleKindPipe)];
    [ObservableProperty] private HoleStandard standard=HoleStandard.IsoMetric;
    [ObservableProperty] private HoleKind kind;
    [ObservableProperty] private bool isSlot;
    [ObservableProperty] private double slotLength=6,slotAngle;
    private string clearanceSize="M3",threadSize="M3",seatSize="M3";private string? seatFastener;
    private IReadOnlyList<string> clearanceSizes=ClearanceCatalogs.Of(HoleStandard.IsoMetric).Select(s=>s.Size).ToArray();
    private IReadOnlyList<string> threadSizes=ThreadCatalogs.Of(HoleStandard.IsoMetric).Where(s=>s.Internal).Select(s=>s.Size).ToArray();
    private IReadOnlyList<HoleSeatChoice> seats=[new("",Strings.HoleSeatNone)];
    private IReadOnlyList<string> seatSizes=[];
    /// <summary>The sizes of the chosen standard; a list is replaced only when what it holds changes, so a picker keeps its choice.</summary>
    public IReadOnlyList<string> ClearanceSizes=>clearanceSizes;
    public IReadOnlyList<string> ThreadSizes=>threadSizes;
    public IReadOnlyList<HoleSeatChoice> Seats=>seats;
    public IReadOnlyList<string> SeatSizes=>seatSizes;
    // A picker that loses its list sets null: that is no choice and is ignored.
    public string? ClearanceSize {get=>clearanceSize;set{if(value is null||value==clearanceSize)return;clearanceSize=value;OnPropertyChanged();}}
    public string? ThreadSize {get=>threadSize;set{if(value is null||value==threadSize)return;threadSize=value;OnPropertyChanged();}}
    public string? SeatSize {get=>seatSize;set{if(value is null||value==seatSize)return;seatSize=value;OnPropertyChanged();}}
    /// <summary>The fastener whose head the counterbore or countersink is made for; null when its sizes are typed.</summary>
    public string? SeatFastener {get=>seatFastener;set{if(value==seatFastener)return;seatFastener=value;OnPropertyChanged();}}
    /// <summary>The seat picker's value: "" for none.</summary>
    public string? SeatChoice {get=>seatFastener??"";set{if(value is null)return;SeatFastener=value.Length==0?null:value;}}

    /// <summary>A clearance hole (before 2026-12-09 a check box of its own).</summary>
    public bool UseStandard {get=>Kind==HoleKind.Clearance;set{if(value)Kind=HoleKind.Clearance;else if(Kind==HoleKind.Clearance)Kind=HoleKind.Custom;}}
    /// <summary>A tapped hole or a pipe thread (before 2026-12-09 a check box of its own, for metric coarse threads).</summary>
    public bool UseThread {get=>Kind is HoleKind.Tapped or HoleKind.Pipe;set{if(value){if(!UseThread)Kind=HoleKind.Tapped;}else if(UseThread)Kind=HoleKind.Custom;}}
    /// <summary>The ISO metric size of a clearance hole by its nominal diameter, as before 2026-12-09 (0 for another size).</summary>
    public int Nominal {get=>MetricNominal(clearanceSize);set{Standard=HoleStandard.IsoMetric;ClearanceSize="M"+value.ToString(CultureInfo.InvariantCulture);}}
    /// <summary>The ISO metric coarse thread by its nominal diameter, as before 2026-12-09 (0 for another size).</summary>
    public int ThreadNominal
    {
        get=>Kind==HoleKind.Tapped?MetricNominal(threadSize):0;
        set{Standard=HoleStandard.IsoMetric;if(Kind!=HoleKind.Tapped)Kind=HoleKind.Tapped;ThreadSize="M"+value.ToString(CultureInfo.InvariantCulture);}
    }
    private static int MetricNominal(string size)=>size.StartsWith('M')&&int.TryParse(size.AsSpan(1),NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:0;

    public bool IsPipe=>Kind==HoleKind.Pipe;
    /// <summary>Pipe threads are only drawn: their 55° and tapered forms are not modeled.</summary>
    public bool CanModelThread=>Kind==HoleKind.Tapped;
    public bool CanMakeSlot=>!UseThread;
    public bool ShowsSlot=>IsSlot&&CanMakeSlot;
    public bool CanChooseSeat=>HasHead&&seats.Count>1;
    public bool HasSeat=>HasHead&&SeatFastener is not null;
    public bool CanSetHeadSizes=>SeatFastener is null;
    /// <summary>The seat's size is the clearance hole's when there is one, else chosen.</summary>
    public bool CanChooseSeatSize=>HasSeat&&!UseStandard;
    public string SeatDescription=>HasSeat&&SeatRow() is {} seat?seat.Fastener+" "+seat.Size+" · ⌀"+Mm(seat.DiameterMm)+
        (seat.Head==HoleHead.Counterbore?" ↧"+Mm(seat.DepthMm):" "+Mm(seat.AngleDegrees)+"°"):"";
    private static string Mm(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);

    private ClearanceSize? ClearanceRow()=>ClearanceCatalogs.Of(Standard).FirstOrDefault(s=>s.Size==clearanceSize);
    private IEnumerable<ThreadSize> ThreadRows()=>Kind==HoleKind.Pipe?
        ThreadCatalogs.Of(HoleStandard.Pipe).Where(s=>s.Internal&&(Standard==HoleStandard.UnifiedInch)==(s.Series==ThreadSeries.Npt)):
        ThreadCatalogs.Of(Standard).Where(s=>s.Internal);
    private ThreadSize? ThreadRow()=>ThreadRows().FirstOrDefault(s=>s.Size==threadSize);
    private FastenerSeatSize? SeatRow()=>SeatFastener is {} fastener?FastenerSeats.Find(fastener,UseStandard?clearanceSize:seatSize):null;
    private string? StandardThreadDescription=>UseThread&&ThreadRow() is {} t?t.Size+" · P "+Mm(t.PitchMm)+" mm"+(t.PilotMm is {} pilot?" · ⌀"+Mm(pilot)+" mm":"")+
        (t.Tapered?" · 1:16":""):null;

    /// <summary>Fills the standard's fields from a hole being edited.</summary>
    private void LoadStandards(HoleRecipe r)
    {
        var thread=r.Thread is {} spec?MetricThreadHoles.Row(spec):null;
        var clearance=r.Standard is {} c?c.Catalog is null?ClearanceCatalogs.Find(ClearanceCatalogs.Metric,"M"+c.NominalMm.ToString(CultureInfo.InvariantCulture)):
            ClearanceCatalogs.Find(c.Catalog,c.Size??""):null;
        Kind=thread is {Standard:HoleStandard.Pipe}?HoleKind.Pipe:thread is not null?HoleKind.Tapped:clearance is not null?HoleKind.Clearance:HoleKind.Custom;
        Standard=thread is {Series:ThreadSeries.Npt}?HoleStandard.UnifiedInch:thread is {Standard:HoleStandard.Pipe}?HoleStandard.IsoMetric:
            thread?.Standard??clearance?.Standard??HoleStandard.IsoMetric;
        RefreshLists();
        if(clearance is not null)ClearanceSize=clearance.Size;
        if(thread is not null)ThreadSize=thread.Size;
        Fit=r.Standard?.Fit??ClearanceFit.Normal;
        SeatFastener=r.Seat?.Fastener;RefreshLists();if(r.Seat is {} seat)SeatSize=seat.Size;
        IsSlot=r.IsSlot;SlotLength=r.IsSlot?r.SlotLength:Math.Round(3*r.Diameter,3);SlotAngle=r.SlotAngle*180/Math.PI;
    }
    /// <summary>Follows a change of the standard's fields: the lists, the diameter a size gives and the head a seat gives.</summary>
    private void ApplyStandards(string? name)
    {
        if(name is nameof(Standard) or nameof(Kind) or nameof(Head) or nameof(SeatFastener))RefreshLists();
        if(name is nameof(Kind))foreach(string changed in new[]{nameof(UseStandard),nameof(UseThread),nameof(Nominal),nameof(ThreadNominal)})OnPropertyChanged(changed);
        if(name is nameof(ClearanceSize))OnPropertyChanged(nameof(Nominal));
        if(name is nameof(ThreadSize))OnPropertyChanged(nameof(ThreadNominal));
        if(name is nameof(SeatFastener))OnPropertyChanged(nameof(SeatChoice));
        if(loading)return;
        if(name is nameof(Kind) or nameof(Standard) or nameof(ClearanceSize) or nameof(Fit)&&UseStandard&&ClearanceRow() is {} clearance)
            Diameter=clearance.Diameter(Fit);
        if(name is nameof(Kind) or nameof(Standard) or nameof(ThreadSize)&&UseThread&&ThreadRow() is {PilotMm:{} pilot})Diameter=pilot;
        if(name is nameof(Kind)&&Kind==HoleKind.Pipe)ThreadRepresentation=ThreadHoleRepresentation.Symbolic;
        if(name is nameof(IsSlot)&&IsSlot&&SlotLength<=Diameter)SlotLength=Math.Round(3*Diameter,3);
        if(name is nameof(SeatFastener) or nameof(SeatSize) or nameof(ClearanceSize) or nameof(Standard) or nameof(Kind) or nameof(Head)&&SeatRow() is {} row)
        {
            HeadDiameter=row.DiameterMm;
            if(row.Head==HoleHead.Counterbore)HeadDepth=row.DepthMm;else HeadAngle=row.AngleDegrees;
        }
    }
    private static IReadOnlyList<T> Same<T>(IReadOnlyList<T> current,IReadOnlyList<T> next)=>current.SequenceEqual(next)?current:next;
    private void RefreshLists()
    {
        // A metric fastener's seat goes with a metric clearance hole, or with a hole of a size of one's own.
        IReadOnlyList<string> fasteners=!UseStandard||Standard==HoleStandard.IsoMetric?FastenerSeats.Fasteners(Head):[];
        bool dropSeat=seatFastener is {} fastener&&!fasteners.Contains(fastener);
        if(dropSeat)seatFastener=null;
        var clearance=Same(clearanceSizes,ClearanceCatalogs.Of(Standard).Select(s=>s.Size).ToArray());
        var thread=Same(threadSizes,ThreadRows().Select(s=>s.Size).ToArray());
        var seat=Same(seats,[new HoleSeatChoice("",Strings.HoleSeatNone),..fasteners.Select(f=>new HoleSeatChoice(f,f))]);
        var sizes=Same(seatSizes,seatFastener is {} chosen?FastenerSeats.All.Where(s=>s.Fastener==chosen).Select(s=>s.Size).ToArray():[]);
        bool newClearance=!ReferenceEquals(clearance,clearanceSizes),newThread=!ReferenceEquals(thread,threadSizes),newSeats=!ReferenceEquals(seat,seats),newSizes=!ReferenceEquals(sizes,seatSizes);
        if(newClearance){clearanceSizes=clearance;OnPropertyChanged(nameof(ClearanceSizes));}
        if(newThread){threadSizes=thread;OnPropertyChanged(nameof(ThreadSizes));}
        if(newSeats){seats=seat;OnPropertyChanged(nameof(Seats));}
        if(newSizes){seatSizes=sizes;OnPropertyChanged(nameof(SeatSizes));}
        if(dropSeat)OnPropertyChanged(nameof(SeatFastener));
        if(!clearanceSizes.Contains(clearanceSize))ClearanceSize=Preferred(clearanceSizes,"M6","1/4");else if(newClearance)OnPropertyChanged(nameof(ClearanceSize));
        if(!threadSizes.Contains(threadSize))ThreadSize=Preferred(threadSizes,"M6","1/4-20 UNC","G 1/4","1/4-18 NPT");else if(newThread)OnPropertyChanged(nameof(ThreadSize));
        if(seatSizes.Count>0&&!seatSizes.Contains(seatSize))SeatSize=Preferred(seatSizes,"M6");else if(newSizes)OnPropertyChanged(nameof(SeatSize));
        // A picker whose list was replaced shows its choice again (it lets go of it when its list changes).
        if(newSeats&&!dropSeat)OnPropertyChanged(nameof(SeatChoice));
    }
    private static string Preferred(IReadOnlyList<string> sizes,params string[] preferred)=>preferred.FirstOrDefault(sizes.Contains)??sizes.FirstOrDefault()??"";
    private static readonly string[] StandardProperties=[nameof(Standard),nameof(Kind),nameof(ClearanceSize),nameof(ThreadSize),nameof(SeatFastener),nameof(SeatSize),
        nameof(IsSlot),nameof(SlotLength),nameof(SlotAngle)];
    private static readonly string[] StandardStates=[nameof(IsPipe),nameof(CanModelThread),nameof(CanMakeSlot),nameof(ShowsSlot),nameof(CanChooseSeat),
        nameof(HasSeat),nameof(CanSetHeadSizes),nameof(CanChooseSeatSize),nameof(SeatDescription)];

    /// <summary>The clearance of the hole: the common form for the ISO sizes the files before 2026-12-09 know.</summary>
    private MetricClearanceSpec? ClearanceSpec()
    {
        if(!UseStandard)return null;
        var row=ClearanceRow()??throw CadMessage.Failure("Db.UnknownClearanceCatalogSize",$"The clearance size {clearanceSize} is not in the catalog {Standard}.",clearanceSize,Standard.ToString());
        int nominal=MetricNominal(row.Size);
        return row.Standard==HoleStandard.IsoMetric&&MetricClearanceHoles.Nominals.Contains(nominal)?new(nominal,Fit):new(0,Fit){Catalog=row.Catalog,Size=row.Size};
    }
    private MetricThreadSpec? ThreadSpec()
    {
        if(!UseThread)return null;
        var row=ThreadRow()??throw CadMessage.Failure("Db.UnknownThreadCatalogSize",$"The thread size {threadSize} is not in the catalog {Standard}.",threadSize,Standard.ToString());
        return MetricThreadHoles.Create(row,ThreadHand,Through,Through?0:ThreadDepth,Kind==HoleKind.Pipe?ThreadHoleRepresentation.Symbolic:ThreadRepresentation);
    }
    /// <summary>The hole of the form's values with its standard's diameter, seat and slot (the catalog values themselves, not as shown).</summary>
    private HoleRecipe WithStandards(HoleRecipe recipe)
    {
        var clearance=ClearanceSpec();var thread=ThreadSpec();
        double diameter=clearance is not null?ClearanceRow()!.Diameter(Fit):thread is not null?ThreadRow()!.PilotMm!.Value:recipe.Diameter;
        recipe=recipe with{Diameter=diameter,Standard=clearance,Thread=thread};
        if(HasSeat&&SeatRow() is {} seat)
        {
            var (head,headDiameter,headDepth,angle)=HoleSeatSpec.Dimensions(seat);
            recipe=recipe with{Head=head,HeadDiameter=headDiameter,HeadDepth=headDepth,HeadAngle=angle,Seat=new(FastenerSeats.Catalog,seat.Fastener,seat.Size)};
        }
        if(ShowsSlot)recipe=recipe with{SlotLength=SlotLength,SlotAngle=SlotAngle*Math.PI/180};
        return recipe;
    }
}
