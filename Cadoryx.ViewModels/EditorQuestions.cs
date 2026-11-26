using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.ViewModels;

/// <summary>
/// An editor that keeps its changes to itself until it saves them, and so asks about them before its window closes:
/// the Close button, Esc, the title bar and closing the main window all go through <see cref="ConfirmCloseAsync"/>.
/// </summary>
public interface IUnsavedChangesEditor
{
    /// <summary>The dialog host of the editor's own window; the questions are asked there, above the editor.</summary>
    string DialogIdentifier {get;set;}
    /// <summary>Whether closing now would lose changes and there is someone to ask.</summary>
    bool NeedsCloseQuestion {get;}
    /// <summary>Asks Save / Don't save / Cancel when there are changes; saves on Save. True when the window may close.</summary>
    Task<bool> ConfirmCloseAsync();
}

/// <summary>The questions an editor asks through the application's dialog service; without one (tests, automation) nothing is asked.</summary>
public static class EditorQuestions
{
    /// <summary>Asks whether to save <paramref name="name"/>; <paramref name="save"/> runs on Save and says whether everything was saved.</summary>
    public static async Task<bool> ConfirmCloseAsync(IDialogService? dialogs,string identifier,string name,Func<Task<bool>> save)
    {
        if(dialogs is null)return true;
        return await dialogs.ConfirmSaveChangesAsync(string.Format(Strings.Culture,Strings.EditorUnsavedChangesFormat,name),identifier) switch
        {
            SaveDecision.Discard=>true,
            SaveDecision.Save=>await save(),
            _=>false
        };
    }
    /// <summary>Asks before a step that cannot be undone; true without a dialog service.</summary>
    public static Task<bool> ConfirmAsync(IDialogService? dialogs,string identifier,string message,string accept)=>
        dialogs is null?Task.FromResult(true):dialogs.ConfirmAsync(message,accept,identifier);
}
