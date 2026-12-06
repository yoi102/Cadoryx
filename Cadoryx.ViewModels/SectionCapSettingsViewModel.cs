using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// The cutting plane options (2026-12-04): how the cut faces of every section plane are filled. The fill color is picked opaque and its
/// opacity set apart (Alpha, 0 to 255); the pattern is drawn over the fill, or alone, in its own color. A change applies at once (2026-12-06).
/// </summary>
public partial class SectionCapSettingsViewModel:ObservableObject
{
    private readonly DocumentReviewViewModel review;
    public SectionCapSettingsViewModel(DocumentReviewViewModel review)
    {
        this.review=review??throw new ArgumentNullException(nameof(review));
        var cap=review.SectionCap;
        FillEnabled=cap.Fill;FillColor=0xFF000000u|cap.FillArgb;Alpha=cap.FillAlpha;
        PatternEnabled=cap.Pattern;Pattern=cap.Hatch;PatternColor=cap.PatternArgb;
        loaded=true;
    }
    [ObservableProperty] private bool fillEnabled;
    /// <summary>The fill color, opaque (ARGB); its opacity is <see cref="Alpha"/>.</summary>
    [ObservableProperty] private uint fillColor;
    /// <summary>The fill's opacity, 0 (clear) to 255 (opaque).</summary>
    [ObservableProperty] private double alpha;
    [ObservableProperty] private bool patternEnabled;
    [ObservableProperty] private SectionHatch pattern;
    [ObservableProperty] private uint patternColor;
    public IReadOnlyList<SectionHatchChoice> PatternChoices=>review.SectionHatchChoices;
    public SectionCapAppearance Appearance=>new(FillEnabled,((uint)Math.Clamp(Math.Round(double.IsFinite(Alpha)?Alpha:255),0,255)<<24)|(FillColor&0xFFFFFFu),
        PatternEnabled,Pattern,0xFF000000u|PatternColor,review.SectionCap.PatternPeriodMm);
    /// <summary>Gives every section plane this fill.</summary>
    [RelayCommand] public void Apply()=>review.SectionCap=Appearance;
    // 2026-12-06: a change is seen at once, on every plane; the window has one Close where it had OK, Close and Apply.
    private bool loaded;
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(loaded&&e.PropertyName is nameof(FillEnabled) or nameof(FillColor) or nameof(Alpha) or nameof(PatternEnabled) or nameof(Pattern) or nameof(PatternColor)
           &&review.SectionCap!=Appearance)Apply();
    }
}
