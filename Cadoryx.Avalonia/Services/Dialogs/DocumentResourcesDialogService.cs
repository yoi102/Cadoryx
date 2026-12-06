using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Services.Dialogs;

/// <summary>Shows the document's resources in the main window's dialog host until they are closed (Cadoryx.wpf/Services/Dialogs/DocumentResourcesDialogService.cs).</summary>
public sealed class DocumentResourcesDialogService(DialogService dialogs) : IDocumentResourcesDialogService
{
    public async Task ShowAsync(DocumentResourcesViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        await dialogs.ShowDialogAsync(new DocumentResourcesDialog{DataContext=model});
    }
}
