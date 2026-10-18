using Cadoryx.Rendering;
namespace Cadoryx.ViewModels;
public sealed record SectionFillChoice(SectionFill Value,string Label);
public sealed record SectionHatchChoice(SectionHatch Value,string Label);
public partial class DocumentReviewViewModel
{
    public IReadOnlyList<SectionFillChoice> SectionFillChoices=>Enum.GetValues<SectionFill>().Select(value=>new SectionFillChoice(value,R("SectionFill"+value))).ToArray();
    public IReadOnlyList<SectionHatchChoice> SectionHatchChoices=>Enum.GetValues<SectionHatch>().Select(value=>new SectionHatchChoice(value,R("SectionHatch"+value))).ToArray();
}
