using System.Runtime.CompilerServices;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Ava.Views.Settings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The group of the dialogs, settings, delivery and vault: the views the dialog hosts find by their view model, and the hosts that open
/// the windows of the group (they replace the stand-ins of <see cref="Services.UnportedHosts"/>).
/// </summary>
internal static class DialogsRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        // The application settings are shown by the dialog service as their view model (Services/Dialogs/DialogService.cs).
        ViewRegistry.Add<ApplicationSettingsViewModel,ApplicationSettingsWindow>();
        ViewRegistry.Add<DocumentResourcesViewModel,DocumentResourcesDialog>();
        ViewRegistry.Add<RecoveryCenterViewModel,RecoveryDialog>();
        ServiceRegistry.Add(services=>services
            .AddSingleton<IDocumentSettingsHost,DocumentSettingsHost>()
            .AddSingleton<IDeliveryHost,DeliveryHost>()
            .AddSingleton<IRecoveryDialogService,RecoveryDialogService>()
            .AddSingleton<IDocumentResourcesDialogService,DocumentResourcesDialogService>()
            .AddSingleton<IMaterialTextureImportService,MaterialTextureImportService>()
            .AddSingleton<IPdmVaultHost,PdmVaultHost>());
    }
}
