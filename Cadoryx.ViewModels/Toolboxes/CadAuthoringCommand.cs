using Cadoryx.Commands;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>
/// What the assistant or the command line asks for with arguments, done by one of the program's own commands. Its step in the undo
/// list and the command log has the name of that command, in the user's language (2026-12-16: it was "Drawing create" or "Model edit"
/// in every language). The session asks for the name after the command was prepared.
/// </summary>
internal abstract class CadAuthoringCommand : ICadDocumentCommand
{
    private ICadDocumentCommand? done;
    public string Name=>done?.Name??Strings.CommandTerminal;
    public abstract Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken);
    /// <summary>Prepares the command the arguments ask for; its name is this one's.</summary>
    protected Task<PreparedDocumentEdit> DoAsync(ICadDocumentCommand command,DocumentCommandContext context,CancellationToken token)
    {
        done=command;return command.PrepareAsync(context,token);
    }
}
