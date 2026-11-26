using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Drawings;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;

namespace Cadoryx.Tests.Errors;

/// <summary>
/// Refusals of the document model keep their English text and carry a "Db." message, so the window shows them in its own language;
/// a refusal of another exception type keeps its type.
/// </summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class DbErrorTextTests
{
    private static (string English,string Chinese,string Key) Shown(Exception error)=>
        (InCulture("en-US",()=>CadMessageText.Of(error)),InCulture("zh-CN",()=>CadMessageText.Of(error)),Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key);

    [Fact]
    public void ANameThatIsTooLongIsRefusedInChinese()
    {
        var error=Assert.Throws<CadValidationException>(()=>CadGuard.Name(new string('x',513)));
        Assert.Equal("Name must contain 1–512 characters.",error.Message);
        Assert.Equal(("Name must contain 1–512 characters.","名称必须为 1–512 个字符。","Db.NameContain1512Characters"),Shown(error));
    }

    [Fact]
    public void NamesFromTheDocumentStayAsTheyAre()
    {
        var unknown=Assert.Throws<CadValidationException>(()=>ParameterExpressions.Evaluate("width*2"));
        Assert.Equal("Unknown parameter: width.",unknown.Message);
        Assert.Equal("未知的参数：width。",Shown(unknown).Chinese);
        var fit=Assert.Throws<CadValidationException>(()=>IsoFits.Validate("x",10));
        Assert.Equal("Unknown fit \"x\".",fit.Message);
        Assert.Equal("未知的配合“x”。",Shown(fit).Chinese);
        var size=Assert.Throws<CadValidationException>(()=>StandardParts.Fastener("M7"));
        string sizes=string.Join(", ",StandardParts.Fasteners.Select(f=>f.Name));
        Assert.Equal($"Unknown metric size 'M7'. Use one of {sizes}.",size.Message);
        Assert.Equal($"未知的公制规格“M7”。请使用以下之一：{sizes}。",Shown(size).Chinese);
    }

    [Fact]
    public void NumbersAreArgumentsOfTheTranslatedText()
    {
        var gap=Assert.Throws<CadValidationException>(()=>DrawingViewGap.Validate([new DrawingViewGap(false,0,1)],1));
        Assert.Equal("A gap must be longer than the 4 mm it is drawn with.",gap.Message);
        Assert.Equal(("A gap must be longer than the 4 mm it is drawn with.","断裂间隙必须大于其绘制宽度 4 mm。","Db.GapLongerMmDrawn"),Shown(gap));
        var document=DocumentSnapshot.Create("Studies");
        var studies=Enumerable.Range(0,StaticStudy.MaximumStudies+1).Select(_=>new StaticStudy(Guid.NewGuid(),"Study",BodyId.New(),[],[],5))
            .ToImmutableDictionary(s=>s.Id);
        var many=Assert.Throws<CadValidationException>(()=>StaticStudy.ValidateAll(studies,document.Id));
        Assert.Equal("A document holds at most 64 static studies.",many.Message);
        Assert.Equal("一个文档最多包含 64 个静态分析。",Shown(many).Chinese);
        Assert.Equal(64,Assert.Single(Assert.IsType<CadMessage>(many.Data[CadMessage.DataKey]).Arguments));
    }

    [Fact]
    public void RefusalsOfOtherTypesKeepTheirTypeAndAreTranslated()
    {
        var asset=Assert.Throws<ArgumentException>(()=>new AssetId("ABC").Validate());
        Assert.Equal(("Asset ID must be a lowercase SHA-256.","资源 ID 必须是小写的 SHA-256。","Db.AssetIdNotSha256"),Shown(asset));
        var stale=new DatumSourceUnavailableException();
        Assert.IsAssignableFrom<InvalidOperationException>(stale);
        Assert.Equal("Datum source changed or is suppressed. Reselect or detach explicitly.",stale.Message);
        Assert.Equal("基准来源已更改或已抑制。请重新选择或明确解除关联。",Shown(stale).Chinese);
    }
}
