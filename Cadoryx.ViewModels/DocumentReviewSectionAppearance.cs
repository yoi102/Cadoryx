using Cadoryx.Rendering;
namespace Cadoryx.ViewModels;
public sealed record SectionHatchChoice(SectionHatch Value,string Label);
public partial class DocumentReviewViewModel
{
    public IReadOnlyList<SectionHatchChoice> SectionHatchChoices=>Enum.GetValues<SectionHatch>().Select(value=>new SectionHatchChoice(value,R("SectionHatch"+value))).ToArray();
}
