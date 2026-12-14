using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Cam;

/// <summary>
/// A refused machining value says which value it is, and the window says it in its own language: the model keeps the English text for logs
/// and the command line and carries the key of the translated one.
/// </summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class CamRefusalMessageTests
{
    private static readonly DocumentId Doc=DocumentId.New();
    private static readonly CamTool Mill=new(Guid.NewGuid(),"Mill",1,CamToolKind.EndMill,6,20,180,8000,600,200);
    private static CamFaceReference Face()=>new(new ExactTopologySelection(Doc,FeatureId.New(),GeometryRevisionId.New(),new(new string('a',64)),new string('b',64),1,HistoryShapeKind.Face,"data-only"));
    private static CamOperation Contour=>new(Guid.NewGuid(),"Contour",CamOperationKind.Contour,Mill.Id,[Face()],new(CamHeightKind.StockTop),new(CamHeightKind.StockBottom));
    private static CamSetup Setup(CamOperation op)=>new(Guid.NewGuid(),"Setup",BodyId.New(),RigidTransform3d.Identity,new(1,1,1,0),10,2,[op]);
    private static string KeyOf(Action refused)=>Assert.IsType<CadMessage>(Assert.Throws<CadValidationException>(refused).Data[CadMessage.DataKey]).Key;
    internal static T InCulture<T>(string culture,Func<T> run)
    {
        var previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(culture);
        try{return run();}finally{CultureInfo.CurrentUICulture=previous;}
    }

    public static TheoryData<string,CamTool> WrongTools=>new()
    {
        {"CamToolNameLength",Mill with{Name=" "}},{"CamToolNumberRange",Mill with{Number=0}},{"CamToolDiameterRange",Mill with{Diameter=0}},
        {"CamToolDiameterRange",Mill with{Diameter=double.NaN}},{"CamToolFluteLengthRange",Mill with{FluteLength=0}},{"CamToolSpindleRange",Mill with{SpindleRpm=300_000}},
        {"CamToolFeedRange",Mill with{Feed=-1}},{"CamToolPlungeFeedRange",Mill with{PlungeFeed=double.PositiveInfinity}},{"CamToolTipAngleRange",Mill with{TipAngleDegrees=118}},
    };
    [Theory][MemberData(nameof(WrongTools))]
    public void EachToolValueIsRefusedWithItsOwnMessage(string key,CamTool tool)=>Assert.Equal(key,KeyOf(tool.Validate));

    public static TheoryData<string,Func<CamOperation,CamOperation>> WrongOperations=>new()
    {
        {"CamRampAngleRange",o=>o with{RampAngleDegrees=60}},{"CamChordToleranceRange",o=>o with{ChordTolerance=2}},{"CamStepDownRange",o=>o with{StepDown=0}},
        {"CamStockToLeaveRange",o=>o with{StockSide=-1}},{"CamOperationGeometryRequired",o=>o with{Faces=[]}},{"CamHeightRange",o=>o with{Top=new(CamHeightKind.Value,200_000)}},
        {"CamHeightFaceRequired",o=>o with{Top=new(CamHeightKind.Face)}},{"CamOperationNoTool",o=>o with{ToolId=Guid.Empty}},
    };
    [Theory][MemberData(nameof(WrongOperations))]
    public void EachOperationValueIsRefusedWithItsOwnMessage(string key,Func<CamOperation,CamOperation> change)=>Assert.Equal(key,KeyOf(()=>change(Contour).Validate(Doc)));

    [Fact]
    public void SetupsAndTheBookAreRefusedWithTheirOwnMessages()
    {
        Assert.Equal("CamRetractRange",KeyOf(()=>(Setup(Contour) with{RetractHeight=20}).Validate(Doc)));
        Assert.Equal("CamSafeHeightRange",KeyOf(()=>(Setup(Contour) with{SafeHeight=20_000}).Validate(Doc)));
        Assert.Equal("CamRapidRateRange",KeyOf(()=>(Setup(Contour) with{RapidRate=0}).Validate(Doc)));
        Assert.Equal("CamProgramNumberRange",KeyOf(()=>(Setup(Contour) with{ProgramNumber=0}).Validate(Doc)));
        Assert.Equal("Db.InvalidMachiningSetupControl",KeyOf(()=>(Setup(Contour) with{PostProcessor=(CamPostProcessor)7}).Validate(Doc)));
        Assert.Equal("CamOperationToolMissing",KeyOf(()=>new CamBook([],[Setup(Contour)]).Validate(Doc)));
        Assert.Equal("CamToolKindMismatch",KeyOf(()=>new CamBook([Mill],[Setup(Contour with{Kind=CamOperationKind.Drill,StepDown=0})]).Validate(Doc)));
    }

    [Fact]
    public void TheWindowShowsTheRefusalInItsLanguageAndTheModelKeepsTheEnglishText()
    {
        var error=Assert.Throws<CadValidationException>(()=>(Contour with{RampAngleDegrees=60}).Validate(Doc));
        Assert.Equal("The ramp angle must be between 0.1 and 45 degrees.",error.Message);
        Assert.Equal("斜坡角必须在 0.1° 到 45° 之间。",InCulture("zh-CN",()=>CadMessageText.Of(error)));
        Assert.Equal(error.Message,InCulture("en-US",()=>CadMessageText.Of(error)));
        // A refusal without a key keeps its own text.
        Assert.Equal("plain",CadMessageText.Of(new CadValidationException("plain")));
    }

    [Fact]
    public void MessagesInsideAMessageAreTranslatedAndListed()
    {
        var missing=new CadMessage("StudyProblemMaterialMissingFormat","The material \"Steel\" has no Young's modulus, density.","Steel",
            new[]{new CadMessage("StudyMaterialYoungsModulus","Young's modulus"),new CadMessage("StudyMaterialDensity","density")});
        Assert.Equal("材料“Steel”缺少弹性模量、密度。",InCulture("zh-CN",()=>CadMessageText.Of(missing)));
        Assert.Equal(missing.Text,InCulture("en-US",()=>CadMessageText.Of(missing)));
        Assert.Equal("Young's modulus",InCulture("en-US",()=>Strings.StudyMaterialYoungsModulus));
    }
}
