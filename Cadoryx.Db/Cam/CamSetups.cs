using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Cam;

public enum CamToolKind { EndMill=0, Drill=1 }
/// <summary>A flat end mill or a drill; lengths in mm, feeds in mm/min. The shank above the flutes is taken to have the same diameter.</summary>
public sealed record CamTool(Guid Id,string Name,int Number,CamToolKind Kind,double Diameter,double FluteLength,double TipAngleDegrees,
    double SpindleRpm,double Feed,double PlungeFeed)
{
    [JsonIgnore] public double Radius=>Diameter/2;
    /// <summary>Height of the conical drill tip below the full diameter.</summary>
    [JsonIgnore] public double TipLength=>Kind==CamToolKind.Drill?Radius/Math.Tan(TipAngleDegrees*Math.PI/360):0;
    public void Validate()
    {
        if(Id==Guid.Empty||!Enum.IsDefined(Kind))throw CadMessage.Failure("Db.ToolNeedsIdentityKind","A tool needs an identity and a kind.");
        // One value per refusal, so that the window can say which one is wrong.
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>80)throw CadMessage.Failure("CamToolNameLength","A tool name has 1 to 80 characters.");
        if(Number is <1 or >999)throw CadMessage.Failure("CamToolNumberRange","A tool number must be between 1 and 999.");
        if(!(Diameter is >=0.05 and <=200))throw CadMessage.Failure("CamToolDiameterRange","The diameter must be between 0.05 and 200 mm.");
        if(!(FluteLength is >0 and <=1000))throw CadMessage.Failure("CamToolFluteLengthRange","The flute length must be more than 0 and at most 1000 mm.");
        if(!(SpindleRpm is >0 and <=200_000))throw CadMessage.Failure("CamToolSpindleRange","The spindle speed must be more than 0 and at most 200000 rpm.");
        if(!(Feed is >0 and <=100_000))throw CadMessage.Failure("CamToolFeedRange","The feed must be more than 0 and at most 100000 mm/min.");
        if(!(PlungeFeed is >0 and <=100_000))throw CadMessage.Failure("CamToolPlungeFeedRange","The plunge feed must be more than 0 and at most 100000 mm/min.");
        if(Kind==CamToolKind.EndMill?TipAngleDegrees!=180:!double.IsFinite(TipAngleDegrees)||TipAngleDegrees is <60 or >170)
            throw CadMessage.Failure("CamToolTipAngleRange","A flat end mill has a tip angle of 180 degrees; a drill between 60 and 170 degrees.");
    }
}

/// <summary>A face of the machined body: the exact picked face and, when it is known, its semantic origin on a box feature.</summary>
public sealed record CamFaceReference(ExactTopologySelection Face,[property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] TopologyReference? Origin=null)
{
    public void Validate(DocumentId document)
    {
        if(Face is null)throw CadMessage.Failure("Db.MachiningFaceReferenceNeedsPicked","A machining face reference needs its picked face.");
        Face.Validate();Origin?.Validate();
        if(Face.Kind!=HistoryShapeKind.Face||Face.DocumentId!=document||Origin is not null&&(Origin.DocumentId!=document||Origin.Kind!=TopologyKind.Face||Origin.Policy!=TopologyRebindPolicy.Semantic))
            throw CadMessage.Failure("Db.MachiningReferenceFaceDocument","A machining reference must be a face of this document.");
    }
    public bool IsCurrent(CadBody body)=>body.Producer==Face.FeatureId&&body.Geometry.Revision==Face.Revision&&body.Geometry.AssetId==Face.Asset;
}

public enum CamChainKind { Polygon=0, Mixed=1, Circle=2 }
/// <summary>One closed chain of a sketch at an exact sketch revision.</summary>
public sealed record CamSketchChain(SketchId Sketch,Guid Revision,CamChainKind Kind,ImmutableArray<SketchEntityId> Curves)
{
    public void Validate()
    {
        CadGuard.Id(Sketch);
        if(Revision==Guid.Empty||!Enum.IsDefined(Kind)||Curves.IsDefaultOrEmpty||Curves.Length>2000||Curves.Distinct().Count()!=Curves.Length||Curves.Any(c=>c.Value==Guid.Empty)||
            Kind==CamChainKind.Circle&&Curves.Length!=1)throw CadMessage.Failure("Db.InvalidMachiningSketchChain","Invalid machining sketch chain.");
    }
    public bool Equals(CamSketchChain? other)=>other is not null&&Sketch==other.Sketch&&Revision==other.Revision&&Kind==other.Kind&&Curves.SequenceEqual(other.Curves);
    public override int GetHashCode()=>HashCode.Combine(Sketch,Revision,Kind,Curves.Length);
}

/// <summary>Geometry is the height of the operation's own face (pocket floor, contour face, upper or lower end of a hole).</summary>
public enum CamHeightKind { StockTop=0, StockBottom=1, Geometry=2, Face=3, Value=4 }
/// <summary>A height in setup coordinates: a reference plus an offset (for Value, the offset itself is the height).</summary>
public sealed record CamHeight(CamHeightKind Kind,double Offset=0,[property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] CamFaceReference? Face=null)
{
    public void Validate(DocumentId document)
    {
        CadGuard.Finite(Offset);
        if(!Enum.IsDefined(Kind)||Kind!=CamHeightKind.Face&&Face is not null)throw CadMessage.Failure("Db.InvalidMachiningHeight","Invalid machining height.");
        if(Math.Abs(Offset)>100_000)throw CadMessage.Failure("CamHeightRange","A height offset must stay within ±100000 mm.");
        if(Kind==CamHeightKind.Face&&Face is null)throw CadMessage.Failure("CamHeightFaceRequired","Choose the face the height is taken from.");
        Face?.Validate(document);
    }
}

public enum CamOperationKind { Contour=0, Pocket=1, Drill=2 }
public enum CamSide { Outside=0, Inside=1 }
public enum CamEntry { Ramp=0, Plunge=1 }
/// <summary>What the last accepted generation was made from; any difference makes the operation stale.</summary>
public sealed record CamGenerated(string InputSha256,double CutLengthMm,double Seconds,int Moves)
{
    public void Validate()
    {
        CadGuard.Finite(CutLengthMm,Seconds);
        if(InputSha256 is not {Length:64}||!InputSha256.All(Uri.IsHexDigit)||CutLengthMm<0||Seconds<0||Moves<1)throw CadMessage.Failure("Db.InvalidRecordGeneratedToolPath","Invalid record of a generated tool path.");
    }
}

public sealed record CamOperation(Guid Id,string Name,CamOperationKind Kind,Guid ToolId,ImmutableArray<CamFaceReference> Faces,CamHeight Top,CamHeight Bottom)
{
    public const int MaxFaces=500;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CamSketchChain? Chain {get;init;}
    public CamSide Side {get;init;}
    /// <summary>Contour of the inner boundaries (holes) of the face instead of the outer one.</summary>
    public bool InnerBoundaries {get;init;}
    /// <summary>Depth per pass; for a drill the peck depth, 0 for one stroke.</summary>
    public double StepDown {get;init;}=2;
    /// <summary>Distance between the offset paths of a pocket; at most the tool radius, so that nothing is left between them.</summary>
    public double StepOver {get;init;}=2;
    public bool Climb {get;init;}=true;
    public double StockSide {get;init;}
    public double StockFloor {get;init;}
    public CamEntry Entry {get;init;}
    public double RampAngleDegrees {get;init;}=3;
    /// <summary>Chord tolerance for boundary curves that are neither lines nor arcs.</summary>
    public double ChordTolerance {get;init;}=0.01;
    /// <summary>Drills: the bottom is the height of the tip instead of the full diameter.</summary>
    public bool TipAtBottom {get;init;}
    public bool IsEnabled {get;init;}=true;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CamGenerated? Generated {get;init;}

    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty)throw CadMessage.Failure("Db.MachiningOperationNeedsIdentity","A machining operation needs an identity.");
        if(ToolId==Guid.Empty)throw CadMessage.Failure("CamOperationNoTool","The operation needs a tool.");
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>80)throw CadMessage.Failure("CamOperationNameLength","An operation name has 1 to 80 characters.");
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Side)||!Enum.IsDefined(Entry)||Faces.IsDefault||Faces.Length>MaxFaces||Faces.Any(f=>f is null)||Faces.Distinct().Count()!=Faces.Length)
            throw CadMessage.Failure("Db.InvalidMachiningOperation","Invalid machining operation.");
        foreach(var face in Faces)face.Validate(document);
        Chain?.Validate();
        if(Chain is not null&&(Kind!=CamOperationKind.Contour||!Faces.IsEmpty))throw CadMessage.Failure("Db.ContourTakesSketchChainThen","Only a contour takes a sketch chain, and then no face.");
        if(Chain is null&&Faces.IsEmpty||Kind!=CamOperationKind.Drill&&Faces.Length>1)
            throw CadMessage.Failure("CamOperationGeometryRequired","A contour or pocket works on one face (or a sketch chain); drilling on at least one hole.");
        (Top??throw CadMessage.Failure("Db.MissingMachiningHeight","Missing machining height.")).Validate(document);(Bottom??throw CadMessage.Failure("Db.MissingMachiningHeight","Missing machining height.")).Validate(document);
        CadGuard.Finite(StepDown,StepOver,StockSide,StockFloor,RampAngleDegrees,ChordTolerance);
        if(Kind==CamOperationKind.Drill?StepDown is <0 or >1000:StepDown is <0.001 or >1000)
            throw CadMessage.Failure("CamStepDownRange","The step down must be between 0.001 and 1000 mm (0 for a drill without pecking).");
        if(Kind==CamOperationKind.Drill&&StepDown is >0 and <0.01)throw CadMessage.Failure("CamPeckDepthMinimum","The peck depth must be at least 0.01 mm.");
        if(Kind==CamOperationKind.Pocket&&StepOver is <0.001 or >1000)throw CadMessage.Failure("CamStepOverRange","The step over must be between 0.001 and 1000 mm.");
        if(StockSide is <0 or >100||StockFloor is <0 or >100)throw CadMessage.Failure("CamStockToLeaveRange","The stock to leave must be between 0 and 100 mm.");
        if(RampAngleDegrees is <0.1 or >45)throw CadMessage.Failure("CamRampAngleRange","The ramp angle must be between 0.1 and 45 degrees.");
        if(ChordTolerance is <0.0005 or >1)throw CadMessage.Failure("CamChordToleranceRange","The chord tolerance must be between 0.0005 and 1 mm.");
        Generated?.Validate();
    }
    /// <summary>All face references of the operation, for the freshness check.</summary>
    [JsonIgnore] public IEnumerable<CamFaceReference> References=>Faces.Concat(new[]{Top.Face,Bottom.Face}.OfType<CamFaceReference>());
    public bool Equals(CamOperation? other)=>other is not null&&Id==other.Id&&Name==other.Name&&Kind==other.Kind&&ToolId==other.ToolId&&Faces.SequenceEqual(other.Faces)&&Top==other.Top&&Bottom==other.Bottom&&
        Equals(Chain,other.Chain)&&Side==other.Side&&InnerBoundaries==other.InnerBoundaries&&StepDown==other.StepDown&&StepOver==other.StepOver&&Climb==other.Climb&&StockSide==other.StockSide&&StockFloor==other.StockFloor&&
        Entry==other.Entry&&RampAngleDegrees==other.RampAngleDegrees&&ChordTolerance==other.ChordTolerance&&TipAtBottom==other.TipAtBottom&&IsEnabled==other.IsEnabled&&Generated==other.Generated;
    public override int GetHashCode()=>HashCode.Combine(Id,Name,Kind,ToolId);
}

/// <summary>Margins of the stock around the bounding box of the body, in setup directions.</summary>
public sealed record CamStock(double SideX,double SideY,double Top,double Bottom)
{
    public void Validate()
    {
        CadGuard.Finite(SideX,SideY,Top,Bottom);
        if(new[]{SideX,SideY,Top,Bottom}.Any(m=>m is <0 or >10_000))throw CadMessage.Failure("CamStockMarginRange","Stock margins must be between 0 and 10000 mm.");
    }
}

/// <summary>The control a program is written for: the dialect of its G-code.</summary>
public enum CamPostProcessor { GenericIso=0, Grbl=1, Fanuc=2, Haas=3, LinuxCnc=4 }

/// <summary>One clamping of one body. The frame places the setup coordinates (Z is the tool axis) in the part; heights are measured above the top of the stock.</summary>
public sealed record CamSetup(Guid Id,string Name,BodyId Body,RigidTransform3d Frame,CamStock Stock,double SafeHeight,double RetractHeight,ImmutableArray<CamOperation> Operations)
{
    public const int MaxProgramNumber=9999;
    /// <summary>Assumed speed of rapid moves (mm/min), only for the time estimate.</summary>
    public double RapidRate {get;init;}=5000;
    /// <summary>
    /// The control the setup's program is written for, kept with the setup so that the next export writes for the same control (2026-12-14).
    /// The generic one is not written, so a file without a chosen control stays as it was.
    /// </summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public CamPostProcessor PostProcessor {get;init;}
    /// <summary>The program number (O word) of a Fanuc or Haas program, 1 to 9999; null for the first one, 1, which is then not written.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? ProgramNumber {get;init;}
    /// <summary>The program number the program is written with.</summary>
    [JsonIgnore] public int Program=>ProgramNumber??1;
    /// <summary>Whether the setup keeps a control or a program number, which a reader of version 1 of the machining partition does not know.</summary>
    [JsonIgnore] public bool HasProgramOptions=>PostProcessor!=CamPostProcessor.GenericIso||ProgramNumber is not null;
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty)throw CadMessage.Failure("Db.MachiningSetupNeedsIdentity","A machining setup needs an identity.");
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>80)throw CadMessage.Failure("CamSetupNameLength","A setup name has 1 to 80 characters.");
        CadGuard.Id(Body);Frame.Validate();(Stock??throw CadMessage.Failure("Db.MissingStock","Missing stock.")).Validate();
        var t=Frame.Translation;
        if(Math.Abs(t.X)>1_000_000||Math.Abs(t.Y)>1_000_000||Math.Abs(t.Z)>1_000_000)throw CadMessage.Failure("CamOriginRange","The work origin must stay within ±1,000,000 mm.");
        if(!(RetractHeight>=0.1&&SafeHeight>=RetractHeight))
            throw CadMessage.Failure("CamRetractRange","The retract height must be at least 0.1 mm above the stock and not above the safe height.");
        if(!(SafeHeight<=10_000))throw CadMessage.Failure("CamSafeHeightRange","The safe height must be at most 10000 mm above the stock.");
        if(!(RapidRate is >0 and <=1_000_000))throw CadMessage.Failure("CamRapidRateRange","The rapid rate must be more than 0 and at most 1000000 mm/min.");
        if(!Enum.IsDefined(PostProcessor))throw CadMessage.Failure("Db.InvalidMachiningSetupControl","Unknown control for the machining program.");
        if(ProgramNumber is <1 or >MaxProgramNumber)throw CadMessage.Failure("CamProgramNumberRange","The program number must be between 1 and 9999.");
        if(Operations.IsDefault||Operations.Length>200||Operations.Any(o=>o is null)||Operations.Select(o=>o.Id).Distinct().Count()!=Operations.Length)throw CadMessage.Failure("Db.InvalidMachiningOperations","Invalid machining operations.");
        foreach(var o in Operations)o.Validate(document);
    }
    public bool Equals(CamSetup? other)=>other is not null&&Id==other.Id&&Name==other.Name&&Body==other.Body&&Frame==other.Frame&&Stock==other.Stock&&SafeHeight==other.SafeHeight&&RetractHeight==other.RetractHeight&&
        RapidRate==other.RapidRate&&PostProcessor==other.PostProcessor&&ProgramNumber==other.ProgramNumber&&Operations.SequenceEqual(other.Operations);
    public override int GetHashCode()=>HashCode.Combine(Id,Name,Body);
}

/// <summary>Machining setups and the shared tool table. A setup whose body was deleted stays and is reported when it is used.</summary>
public sealed record CamBook(ImmutableArray<CamTool> Tools,ImmutableArray<CamSetup> Setups)
{
    public static CamBook Empty {get;}=new([],[]);
    [JsonIgnore] public bool IsEmpty=>Tools.IsEmpty&&Setups.IsEmpty;
    public CamTool? Tool(Guid id)=>Tools.FirstOrDefault(t=>t.Id==id);
    public CamSetup? Setup(Guid id)=>Setups.FirstOrDefault(s=>s.Id==id);
    public void Validate(DocumentId document)
    {
        if(Tools.IsDefault||Setups.IsDefault||Tools.Length>500||Setups.Length>64||Tools.Any(t=>t is null)||Setups.Any(s=>s is null))throw CadMessage.Failure("Db.InvalidMachiningData","Invalid machining data.");
        foreach(var t in Tools)t.Validate();
        if(Tools.Select(t=>t.Id).Distinct().Count()!=Tools.Length||Tools.Select(t=>t.Number).Distinct().Count()!=Tools.Length)throw CadMessage.Failure("CamToolNumbersUnique","Tool numbers must be unique.");
        if(Setups.Select(s=>s.Id).Distinct().Count()!=Setups.Length)throw CadMessage.Failure("Db.DuplicateMachiningSetup","Duplicate machining setup.");
        foreach(var s in Setups)
        {
            s.Validate(document);
            foreach(var o in s.Operations)
            {
                if(Tool(o.ToolId) is not {} tool)throw CadMessage.Failure("CamOperationToolMissing","A machining operation uses a tool that is not in the table.");
                if((tool.Kind==CamToolKind.Drill)!=(o.Kind==CamOperationKind.Drill))throw CadMessage.Failure("CamToolKindMismatch","Drilling needs a drill; contours and pockets need an end mill.");
            }
        }
    }
    public bool Equals(CamBook? other)=>other is not null&&Tools.SequenceEqual(other.Tools)&&Setups.SequenceEqual(other.Setups);
    public override int GetHashCode()=>HashCode.Combine(Tools.Length,Setups.Length);
}
