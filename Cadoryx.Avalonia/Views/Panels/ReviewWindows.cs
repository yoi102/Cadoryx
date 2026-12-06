using Avalonia.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.Panels;

/// <summary>The windows the review panel opens: the section plane options (Cadoryx.wpf/Views/SectionSettingsWindow), as the ribbon opens them.</summary>
public static class ReviewWindows
{
    /// <summary>Shows the section plane options of <paramref name="review"/> over the owner window, and completes when they are closed.</summary>
    public static Task ShowSectionSettingsAsync(DocumentReviewViewModel review,Window? owner)=>SectionSettingsWindow.Show(review,owner);
}
