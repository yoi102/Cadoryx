using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Editors;

/// <summary>Defaults and texts of the editor windows reviewed on 2026-12-01.</summary>
[Collection("Interface language")]
public sealed class EditorWindowDefaultsTests
{
    /// <summary>The mesh accuracy starts at 30°, as the export dialog does (it was 0.5 rad shown as 28.65°), and applies only where a mesh is made.</summary>
    [Fact]
    public void TheDeliveryMeshAccuracyStartsAt30DegreesAndAppliesOnlyToMeshes()
    {
        var delivery=new DeliveryViewModel(DocumentSnapshot.Create("Delivery"));
        Assert.Equal(30,delivery.AngularDeflectionDegrees);Assert.False(delivery.UsesMesh);
        delivery.IncludeStl=true;Assert.True(delivery.UsesMesh);
        delivery.IncludeStl=false;delivery.OutputIndex=3;Assert.True(delivery.UsesMesh);
    }

    /// <summary>A 3D sketch constraint reads in the window language with points and segments counted from 1, as the lists show them.</summary>
    [Fact]
    public void A3DSketchConstraintIsDescribedInChinese()
    {
        var culture=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            Assert.Equal("段长度: 段 1 = 120 mm",WeldmentEditorViewModel.Describe(new(Sketch3DConstraintKind.Length,0,-1,120)));
            Assert.Equal("两点重合: 点 1, 点 3",WeldmentEditorViewModel.Describe(new(Sketch3DConstraintKind.Coincident,0,2)));
            Assert.Equal("两段夹角: 段 1, 段 2 = 90°",WeldmentEditorViewModel.Describe(new(Sketch3DConstraintKind.Angle,0,1,90)));
        }
        finally{CultureInfo.CurrentUICulture=culture;}
    }

    /// <summary>A conflict of 3D sketch constraints names them as the editor lists them, not by their English kinds (2026-12-01); the English text stays.</summary>
    [Fact]
    public void A3DSketchConflictNamesItsConstraintsInChinese()
    {
        ImmutableArray<Vector3d> points=[new(0,0,0),new(100,0,0),new(100,100,0)];
        var conflict=Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Solve(points,false,[new(Sketch3DConstraintKind.Length,0,-1,100),new(Sketch3DConstraintKind.Length,0,-1,200)]));
        var missing=Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Solve(points,false,[new(Sketch3DConstraintKind.Length,5,-1,100)]));
        Assert.EndsWith("Length 1 100; Length 1 200",conflict.Message);
        var culture=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            var text=CadMessageText.Of(conflict);
            Assert.EndsWith("：段长度: 段 1 = 100 mm；段长度: 段 1 = 200 mm",text);Assert.DoesNotContain("Length",text);
            Assert.Equal("3D 草图约束 段长度 引用了不存在的段。",CadMessageText.Of(missing));
        }
        finally{CultureInfo.CurrentUICulture=culture;}
    }
}
