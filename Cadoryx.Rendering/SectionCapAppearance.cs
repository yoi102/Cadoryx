using Cadoryx.Db;
namespace Cadoryx.Rendering;
public enum SectionHatch { Diagonal45, Diagonal135, CrossDiagonal, Grid, Horizontal, Vertical, Checkerboard }
/// <summary>
/// How the cut faces of the section planes are filled (2026-12-04: one setting for all planes, as in a "cutting plane options" dialog).
/// The fill is a color whose alpha is its opacity; the pattern is drawn over it, or alone, in its own opaque color. The pattern repeats
/// every <see cref="PatternPeriodMm"/> along the plane; 0 lets the viewport choose from the size of the model.
/// </summary>
public sealed record SectionCapAppearance(bool Fill=true,uint FillArgb=0xFFFFC76B,bool Pattern=false,SectionHatch Hatch=SectionHatch.Diagonal45,
    uint PatternArgb=0xFF3C3C3C,double PatternPeriodMm=0)
{
    /// <summary>Nothing is drawn on the cut faces.</summary>
    public static SectionCapAppearance None=>new(false,Pattern:false);
    public bool Visible=>Fill||Pattern;
    public byte FillAlpha=>(byte)(FillArgb>>24);
    public void Validate()
    {
        if(!Enum.IsDefined(Hatch)||(PatternArgb&0xFF000000u)!=0xFF000000u||!double.IsFinite(PatternPeriodMm)||PatternPeriodMm is <0 or >1e9)
            throw CadMessage.Failure("Ui.InvalidSectionCapColors","Invalid section fill, pattern or pattern color.");
    }
}
