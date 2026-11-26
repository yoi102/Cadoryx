using System.ComponentModel;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;

namespace Cadoryx.Tests;

/// <summary>What the static study window shows is in the language of the window, and a load only takes the values its kind uses.</summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class StaticStudyTextTests
{
    [Fact]
    public void FaceKindsAreNamedInTheWindowLanguage()
    {
        Assert.Equal("B 样条曲面",InCulture("zh-CN",()=>StaticStudyFaceViewModel.SurfaceName("BSplineSurface")));
        Assert.Equal("平面",InCulture("zh-CN",()=>StaticStudyFaceViewModel.SurfaceName("Plane")));
        Assert.Equal("Cylinder",InCulture("en-US",()=>StaticStudyFaceViewModel.SurfaceName("Cylinder")));
        Assert.Equal("Unheard",StaticStudyFaceViewModel.SurfaceName("Unheard"));
    }

    [Fact]
    public void ProblemsKeepTheirEnglishTextAndCarryTheirKey()
    {
        var document=DocumentSnapshot.Create("Study");
        var study=new StaticStudy(Guid.NewGuid(),"Study",BodyId.New(),[],[],5);
        var problem=Assert.Single(study.ProblemMessages(document));
        Assert.Equal("StudyProblemBodyMissing",problem.Key);Assert.Equal([problem.Text],study.Problems(document));
        Assert.Equal("分析所用的实体已不存在。",InCulture("zh-CN",()=>CadMessageText.Of(problem)));
        var refused=Assert.Throws<CadValidationException>(()=>(study with{Name=" "}).Validate(document.Id));
        Assert.Equal("分析名称须为 1 到 512 个字符。",InCulture("zh-CN",()=>CadMessageText.Of(refused)));
    }

    [Fact]
    public void ALoadSaysWhichOfItsValuesItUses()
    {
        var load=new StaticLoadViewModel(Guid.NewGuid(),[]){Kind=StudyLoadKind.Force};var changed=new List<string?>();
        ((INotifyPropertyChanged)load).PropertyChanged+=(_,e)=>changed.Add(e.PropertyName);
        Assert.True(load.HasVector);Assert.False(load.HasPressure);
        load.Kind=StudyLoadKind.Pressure;
        Assert.False(load.HasVector);Assert.True(load.HasPressure);Assert.Contains(nameof(load.HasVector),changed);Assert.Contains(nameof(load.HasPressure),changed);
        load.Kind=StudyLoadKind.Gravity;Assert.True(load.HasVector);Assert.False(load.HasPressure);
    }
}
