using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Editors;

/// <summary>What the modeling editors show as text: field names, units, defaults and messages in the interface language, and coordinate lists typed with an input method.</summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class EditorTextTests
{
    private static T InChinese<T>(Func<T> read)
    {
        var culture=CultureInfo.CurrentUICulture;var format=CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        try{return read();}
        finally{CultureInfo.CurrentUICulture=culture;CultureInfo.CurrentCulture=format;}
    }

    [Fact]
    public void AnglesAreShownInDegreesAndLengthsInMillimetres()
    {
        var culture=CultureInfo.CurrentCulture;CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("90°",ParameterFieldLabels.Value(Math.PI/2,ParameterDimension.Angle));
            Assert.Equal("12.5 mm",ParameterFieldLabels.Value(12.5,ParameterDimension.Length));
            Assert.Equal("3",ParameterFieldLabels.Value(3,ParameterDimension.Scalar));
        }
        finally{CultureInfo.CurrentCulture=culture;}
    }

    [Fact]
    public void DriveTargetFieldsAreNamedInTheInterfaceLanguage()
    {
        var doc=DocumentSnapshot.Create("Fields");var feature=FeatureId.New();
        string Label(string property)=>ParameterFieldLabels.Label(doc,ParameterTarget.Feature(feature,property));
        var (radius,inset,constraint,seed,unknown)=InChinese(()=>(Label("Radius"),Label("Flange1.StartInset"),Label("Constraint2.Value"),Label("SeedB"),Label("Mystery")));
        Assert.Equal("半径",radius);Assert.Equal("法兰 2 · 起点让位",inset);Assert.Equal("约束 3",constraint);Assert.Equal("初值 B",seed);
        Assert.Equal("Mystery",unknown);
        foreach(var field in new[]{"Radius","Height","Distance","Spacing","Count","Thickness","HeadAngle","BendRadius","KFactor","OuterDiameter","Leg","Size"})
            Assert.NotEqual(field,InChinese(()=>Label(field)));
    }

    [Fact]
    public void FullWidthPunctuationFromAChineseInputMethodIsReadAsAscii()
    {
        Assert.Equal("0,0; 10.5,-2|1:2 3",CoordinateText.Normalize("０，０；　10．5，－2｜1：2　3"));
        Assert.Equal(new Point2d[]{new(0,0),new(10,0),new(10.5,5)},SheetMetalEditorViewModel.ParseOutline("0，0；10，0；10．5，5"));
        var shape=SheetMetalEditorViewModel.ParseShape("0，0；10，0，0．5；10，10");Assert.Equal(3,shape.Points.Length);Assert.Equal(0.5,shape.Bulges[1]);
        Assert.Single(SheetMetalEditorViewModel.ParseCutouts("5，5，2").Circles);
        Assert.Equal(new Vector3d[]{new(0,0,0),new(100,0,-5)},WeldmentEditorViewModel.ParsePath("0，0，0；100，0，－5"));
        Assert.Equal(2,WeldmentEditorViewModel.ParseConstraints("fix　0；length 0 100").Length);
        var cam=MechanismRelationViewModel.ParseCam("0：0；90：10．5");Assert.Equal(2,cam.Length);Assert.Equal(10.5,cam[1].Lift);
    }

    [Fact]
    public void NewMechanismItemsAreNamedAndLabelledInTheInterfaceLanguage()
    {
        var path=new OccurrencePath(DocumentId.New(),[]);
        var (joint,label,relation,loop,unit)=InChinese(()=>
        {
            var j=new MechanismJointViewModel{Path=path};
            return (j.Name,j.Label,new MechanismRelationViewModel().Name,new MechanismLoopViewModel().Name,j.Coordinates[0].Unit);
        });
        Assert.Equal("关节",joint);Assert.DoesNotContain("Revolute",label);Assert.Equal("关系",relation);Assert.DoesNotContain("Loop",loop);Assert.Equal("°",unit);
        var slider=new MechanismJointViewModel{Path=path,Kind=MechanismJointKind.Slider};Assert.Equal("mm",slider.Coordinates[0].Unit);
    }

    [Fact]
    public void EnumNamesAreNotShownToTheUser()
    {
        var (min,max,picked,face,error)=InChinese(()=>(DatumEditorViewModel.BoxFaceLabel(Cadoryx.Db.History.BoxBoundary.XMin),DatumEditorViewModel.BoxFaceLabel(Cadoryx.Db.History.BoxBoundary.ZMax),
            DatumEditorViewModel.SourceKindLabel(DatumSourceKind.ExactFace),GuidedEditorViewModel.SurfaceKindLabel("BSplineSurface"),LocalFeatureViewModel.ErrorText(new InvalidOperationException("BRep failure"))));
        Assert.Equal("X 最小面",min);Assert.Equal("Z 最大面",max);Assert.Equal("拾取的面",picked);Assert.Equal("B 样条曲面",face);
        Assert.StartsWith("局部特征失败",error);Assert.Contains("BRep failure",error);
        Assert.Equal("SomethingNew",GuidedEditorViewModel.SurfaceKindLabel("SomethingNew"));
    }

    [Fact]
    public void TheLocalFeatureHintNoLongerDeniesMultiEdgeAndChainedFeatures()
    {
        string hint=InChinese(()=>Strings.LocalFeatureScope);
        Assert.DoesNotContain("每个特征处理一条边",hint);Assert.DoesNotContain("暂不支持",hint);Assert.Contains("多条边",hint);
        Assert.DoesNotContain("not yet supported",Strings.ResourceManager.GetString("LocalFeatureScope",CultureInfo.InvariantCulture));
    }
}
