namespace Cadoryx.ViewModels;

/// <summary>
/// The sketched bend tool of a document (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): it keeps a state of its own while it
/// runs, as the datum tool does, and its values take the Properties panel meanwhile.
/// </summary>
public partial class CadDocumentViewModel
{
    private SketchedBendToolViewModel? sketchedBend;
    /// <summary>Sketched bend: made when first asked for.</summary>
    public SketchedBendToolViewModel SketchedBend=>sketchedBend??=new(this);
    /// <summary>The sketched bend tool runs: the Properties panel shows its values instead of the selection.</summary>
    public bool IsSketchedBendActive=>sketchedBend?.IsActive==true;
    internal void RaiseSketchedBend()=>OnPropertyChanged(nameof(IsSketchedBendActive));
}
