using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.ViewModels;

/// <summary>
/// Convert to Sheet Metal of a document (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the tool keeps a state of its own while it
/// runs, as Plane, Axis and Point do, and reads its picks, its layout and a stale conversion through the kernel.
/// </summary>
public partial class CadDocumentViewModel
{
    private SheetMetalConversionToolViewModel? sheetMetalConversionTool;
    /// <summary>Convert to Sheet Metal: made when first asked for.</summary>
    public SheetMetalConversionToolViewModel SheetMetalConversionTool=>sheetMetalConversionTool??=new(this);
    /// <summary>Convert to Sheet Metal runs: the Properties panel shows its picks and values instead of the selection.</summary>
    public bool IsSheetMetalConversionActive=>sheetMetalConversionTool?.IsActive==true;
    internal void RaiseSheetMetalConversion()=>OnPropertyChanged(nameof(IsSheetMetalConversionActive));

    private ISheetMetalConversionKernel ConversionKernel=>kernel as ISheetMetalConversionKernel??
        throw CadMessage.Failure("Ui.SheetMetalConversionUnavailable","This kernel cannot convert solids to sheet metal.");
    /// <summary>A face or an edge picked in the main view, read exactly as the fixed face or a bend edge of a conversion.</summary>
    public async Task<SheetMetalConversionPick> ReadSheetMetalConversionPickAsync(ModelPick pick,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        var converter=ConversionKernel;
        using var capture=Session.Capture();var current=capture.Snapshot;
        var result=await converter.ReadConversionPickAsync(current,pick.Body,pick.Index,pick.Fingerprint,Session.Assets,token);
        token.ThrowIfCancellationRequested();
        if(IsDetached||Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
        return result;
    }
    /// <summary>The walls, bends and rips a conversion makes, or why it cannot be made.</summary>
    public Task<SheetMetalConversionLayout> LayOutSheetMetalConversionAsync(SheetMetalConversionRecipe recipe,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        return ConversionKernel.LayOutConversionAsync(recipe,Session.Assets,token);
    }
    /// <summary>The conversion <paramref name="id"/> on the current result of its source, its fixed face and bend edges found again; refused with the reason.</summary>
    public async Task<SheetMetalConversionRecipe> FollowSheetMetalConversionAsync(FeatureId id,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        var converter=ConversionKernel;
        using var capture=Session.Capture();var current=capture.Snapshot;
        var feature=current.Features[id];
        if(feature.Recipe is not SheetMetalConversionRecipe recipe||feature.Inputs.Length!=1)throw new ArgumentException("Not a conversion to sheet metal.",nameof(id));
        return await converter.FollowConversionAsync(recipe,current,feature.Inputs[0],Session.Assets,token);
    }
}
