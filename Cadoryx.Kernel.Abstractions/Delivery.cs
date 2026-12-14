using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

public enum DeliveryOutput { Package=0, BomCsv=1, ReviewHtml=2, ExchangeAudit=3 }
public sealed record DeliveryOptions(DeliveryOutput Output=DeliveryOutput.Package,bool VisibleOnly=true,
    bool IncludeStep=true,bool IncludeIges=false,bool IncludeStl=false,double LinearDeflectionMm=.1,double AngularDeflectionRad=.5,
    bool IncludeDrawingPdf=false,bool IncludeDrawingDxf=false)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Output))throw CadMessage.Failure("Kernel.UnknownDeliveryOutput","Unknown delivery output.");
        if(Output==DeliveryOutput.ExchangeAudit&&!IncludeStep&&!IncludeIges&&!IncludeStl)
            throw CadMessage.Failure("Kernel.DeliveryNeedsExchangeFormat","Select at least one exchange format for measurement.");
        new CadExportOptions(LinearDeflectionMm,AngularDeflectionRad).Validate();
    }
}
public sealed record DeliveryProgress(string Stage,int Completed,int Total);
/// <summary>Codes of delivery diagnostics the interface shows in its own words.</summary>
public static class DeliveryDiagnostics
{
    /// <summary>2026-12-14: out-of-date drawing sheets were left out of the package's drawing files (the rest was written).</summary>
    public const string StaleDrawings="DELIVERY.DRAWINGS.STALE";
}
public sealed record DeliveryResult(string Path,DocumentId DocumentId,DocumentStateId StateId,int PartInstances,
    ImmutableArray<CadDiagnostic> Diagnostics);
public interface IDocumentDeliveryService
{
    Task<DeliveryResult> WriteAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,DeliveryOptions options,
        bool overwrite=false,IProgress<DeliveryProgress>? progress=null,CancellationToken token=default);
}
