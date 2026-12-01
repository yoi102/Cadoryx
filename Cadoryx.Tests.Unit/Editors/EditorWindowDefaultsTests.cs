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
}
