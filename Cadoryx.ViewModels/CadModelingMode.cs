namespace Cadoryx.ViewModels;

/// <summary>What the Properties panel shows the values of in place of the selection (<see cref="CadDocumentViewModel.ModelingMode"/>).</summary>
public enum CadModelingMode
{
    /// <summary>Nothing: the panel shows what is selected.</summary>
    None,
    /// <summary>A body that is being made with a tool, or a feature whose values are being edited.</summary>
    Tool,
    /// <summary>A union, difference or intersection whose preview waits to be confirmed.</summary>
    Boolean
}
