namespace Cadoryx.ViewModels;

/// <summary>What the Properties panel shows the values of in place of the selection (<see cref="CadDocumentViewModel.ModelingMode"/>).</summary>
public enum CadModelingMode
{
    /// <summary>Nothing: the panel shows what is selected.</summary>
    None,
    /// <summary>A body that is being made with a tool, or a feature whose values are being edited.</summary>
    Tool
    // Until 2026-12-05 there was a third, for a union, difference or intersection whose preview waited to be confirmed: it is done at once now.
}
