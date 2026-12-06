using Avalonia.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.Panels;

/// <summary>
/// The windows the review panel opens that belong to another group of views: the section plane options (Cadoryx.wpf/Views/SectionSettingsWindow,
/// "Section plane options" under the section view). The group that ports that window sets <see cref="SectionSettings"/> from its module
/// initializer, as the drawing group sets <see cref="DrawingWindows.Create"/>; until then the button says the window is not there yet.
/// </summary>
public static class ReviewWindows
{
    /// <summary>Shows the section plane options of <c>review</c> over the owner window, and completes when they are closed.</summary>
    public static Func<DocumentReviewViewModel,Window?,Task>? SectionSettings {get;set;}

    public static Task ShowSectionSettingsAsync(DocumentReviewViewModel review,Window? owner)
    {
        if(SectionSettings is {} show)return show(review,owner);
        return DialogHosts.Require().Show(new Dialogs.MessageDialog("Cadoryx","Section plane options: not available in the Avalonia interface yet."));
    }
}
