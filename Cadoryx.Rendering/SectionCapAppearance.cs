using Cadoryx.Db;
namespace Cadoryx.Rendering;
public enum SectionFill { None, Solid, Hatch }
public enum SectionHatch { Diagonal45, Diagonal135, CrossDiagonal, Grid, Horizontal, Vertical }
public sealed record SectionCapAppearance(SectionFill Fill=SectionFill.Solid,uint Argb=0xFFFFC76B,SectionHatch Hatch=SectionHatch.Diagonal45)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Fill)||!Enum.IsDefined(Hatch)||(Argb&0xFF000000u)!=0xFF000000u)
            throw CadMessage.Failure("Ui.InvalidSectionCapColors","Invalid section fill, hatch or opaque color.");
    }
}
