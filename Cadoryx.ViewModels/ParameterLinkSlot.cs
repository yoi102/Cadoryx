using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>
/// What the box of one driving value was given (P12 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09): nothing yet, a formula that names
/// a parameter (the field is to stay linked to it), or a value without one (a link the field had is to go). The number box tells it the
/// formula after it has put the formula's value in place; any other change of the value (a number typed, a handle dragged) takes the
/// formula away. <c>given</c> runs after a formula was told, whose value may be the one the field had already. <see cref="Tip"/> says
/// what drives the field: the formula typed, or the parameter it is bound to in the document.
/// </summary>
public sealed partial class ParameterLinkSlot(Action? given=null):ObservableObject
{
    [ObservableProperty] private string? tip;
    /// <summary>Whether the box was given something since the tool or the feature was loaded.</summary>
    public bool Changed {get;private set;}
    /// <summary>The formula to link, while <see cref="Changed"/>; null takes the field's link away.</summary>
    public string? Formula {get;private set;}
    /// <summary>The number box committed <paramref name="formula"/>: a parameter expression, or null for a value without parameters.</summary>
    public void Typed(string? formula){Changed=true;Formula=formula;Tip=formula is null?null:"= "+formula;given?.Invoke();}
    /// <summary>The value changed some other way than by a formula.</summary>
    public void ValueChanged(){Changed=true;Formula=null;Tip=null;}
    /// <summary>A tool or a feature was loaded: nothing to change, and <paramref name="drivenBy"/> is what drives the field now.</summary>
    public void Reset(string? drivenBy=null){Changed=false;Formula=null;Tip=drivenBy is null?null:"= "+drivenBy;}
}
