using System.ComponentModel;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// What a tool asks for goes with it (2026-12-16, finding of the review of 12-15: "click where the hole goes" and the prompts of the pattern
/// and of the datum tool stayed in the status bar after the tool had ended, as if the next click were still theirs). A text told while
/// something waits for the user is its prompt, and is taken back when nothing waits any more. A result, or the error that ended a tool, is
/// told after the end (the tools close first) and stays until something else is said.
/// </summary>
public partial class CadDocumentViewModel
{
    private string? toolPrompt,pickPrompt;
    private int promptHolds;

    /// <summary>Whether something waits for the user's clicks, values or keys: a tool, a drawing or a sketch in the view, a pick or a mate.</summary>
    public bool IsToolWaiting=>ModelingMode!=CadModelingMode.None||IsViewportConstructing||IsModelPickPending||IsSketchFacePickPending||IsDrawingDatumPickPending||
        AssemblyConstraints is {IsMating:true} or {IsPickPending:true}||HasActivePanelTool||promptHolds>0;
    /// <summary>
    /// What is asked for now: <see cref="ToolStatus"/> as long as it stands (while what told it waits; the note about a rolled back history
    /// while it is rolled back). Null for a result, for the error that ended a tool and for the idle text.
    /// </summary>
    public string? ToolPrompt=>ToolStatus is {Length:>0} told&&told!=Strings.ToolStatusHint&&
        (IsToolWaiting&&told==toolPrompt||Session.IsRolledBack&&told==Strings.HistoryCursorHint)?told:null;

    /// <summary>Keeps the prompt standing between the picks of one who asks for several in a row; disposed of, it can go.</summary>
    internal IDisposable HoldToolPrompt(){promptHolds++;return new PromptHold(this);}
    private sealed class PromptHold(CadDocumentViewModel document) : IDisposable
    {
        private bool released;
        public void Dispose(){if(released)return;released=true;document.promptHolds--;document.EndToolPrompt();}
    }

    partial void OnToolStatusChanged(string value)=>toolPrompt=IsToolWaiting?value:null;
    /// <summary>What the tool just started said before it counted as waiting (the helix's hint, a history that is rolled back) is its prompt too.</summary>
    private void AdoptToolPrompt()
    {
        if(!IsToolWaiting)return;
        toolPrompt=ToolStatus;OnPropertyChanged(nameof(ToolPrompt));
    }
    /// <summary>Takes the prompt back when nothing waits any more, unless something else was said meanwhile.</summary>
    private void EndToolPrompt()
    {
        if(toolPrompt is not {} prompt||IsToolWaiting)return;
        toolPrompt=null;
        if(ToolStatus==prompt)ToolStatus=Strings.ToolStatusHint;
    }
    /// <summary>"Click the face to stop at" is over with its click, or with Esc, but the extrusion is not: it says again how it goes on.</summary>
    private void EndPickPrompt()
    {
        bool shown=pickPrompt is {} asked&&asked==ToolStatus;pickPrompt=null;
        if(shown&&ModelingMode==CadModelingMode.Tool)ToolStatus=ModelingHint;
    }
    private void OnAssemblyPropertyChanged(object? sender,PropertyChangedEventArgs e)
    {if(e.PropertyName==nameof(AssemblyConstraintsViewModel.IsMating))EndToolPrompt();}
}
