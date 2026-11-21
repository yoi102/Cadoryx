using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Xunit;

namespace Cadoryx.Tests.Features;

public sealed class ThickenKernelTests
{
    [Theory][InlineData(1)][InlineData(-1)]
    public void ASingleFaceThickensIntoAPlate(double thickness)
    {
        _=NativeRuntime.Info;
        using var at=new global::OCCT.gp_Pnt(0,0,0);using var normal=new global::OCCT.gp_Dir(0,0,1);
        using var plane=new global::OCCT.gp_Pln(at,normal);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(plane,0,10,0,20);
        using var face=maker.Face();var sheet=new global::OCCT.TopoDS_Shape(face);
        using var plate=OcctWallEdits.Thicken(sheet,thickness);
        Assert.True(NativeBrep.IsValid(plate));
        using var properties=new global::OCCT.GProp_GProps();global::OCCT.BRepGProp.VolumeProperties(plate,properties);
        Assert.Equal(200,Math.Abs(properties.Mass()),6);
    }
}
