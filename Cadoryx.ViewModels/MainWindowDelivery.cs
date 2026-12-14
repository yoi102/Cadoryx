using Cadoryx.Kernel.Abstractions;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel
{
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private async Task DeliveryAsync()
    {
        if(ActiveDocument is not {} document)return;
        await RunAsync(async()=>
        {
            using var capture=document.Session.Capture();
            var request=await deliveryHost.ShowAsync(capture.Snapshot);if(request is null)return;
            await _dialogService.RunWithProgressAsync(async token=>
            {
                // 2026-12-14: out-of-date drawings asked for in the package are brought up to date first (one undo step); a sheet that still
                // is not is left out of the drawing files and named in the status bar and the messages, in the interface language.
                using var refreshed=await DeliveryDrawings.RefreshAsync(document,capture.Snapshot,request.Options,token)?document.Session.Capture():null;
                var delivered=refreshed?.Snapshot??capture.Snapshot;
                var progress=new Progress<DeliveryProgress>(p=>StatusText=$"{Strings.EngineeringDelivery} · {p.Completed}/{p.Total}");
                var result=await delivery.WriteAsync(delivered,assets,request.Path,request.Options,true,progress,token);
                foreach(var diagnostic in result.Diagnostics.Where(d=>d.Code!=DeliveryDiagnostics.StaleDrawings))log.Add(diagnostic.Message,CadMessageLevel.Information,diagnostic.Code);
                StatusText=DeliveryDrawings.Completed(result.Path,delivered,request.Options);
                if(result.Diagnostics.Any(d=>d.Code==DeliveryDiagnostics.StaleDrawings))log.Add(StatusText,CadMessageLevel.Warning,DeliveryDiagnostics.StaleDrawings);
            },true,Strings.DeliveryWorking);
        });
    }
}
