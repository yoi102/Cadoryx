namespace Cadoryx.ViewModels;

/// <summary>The assembly commands of a document that keep a state of their own while they run (2026-12-09).</summary>
public partial class CadDocumentViewModel
{
    private ComponentInsertionViewModel? componentInsertion;
    /// <summary>Insert component (A1): made when it is first asked for.</summary>
    public ComponentInsertionViewModel ComponentInsertion=>componentInsertion??=new(this);
    /// <summary>Insert component is running: the Properties panel shows what to insert instead of the selection.</summary>
    public bool IsInsertingComponent=>componentInsertion?.IsActive==true;
    internal void RaiseInsertingComponent()=>OnPropertyChanged(nameof(IsInsertingComponent));
}
