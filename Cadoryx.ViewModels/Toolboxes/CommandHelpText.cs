using Cadoryx.CommandLine;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>
/// A command's HELP line in the language of the interface: its syntax (command names and JSON fields are keywords and stay as they are)
/// and its description from the texts (CommandHelp + name), or the English one when a command has none.
/// </summary>
public static class CommandHelpText
{
    public static string Description(CadCommandDescriptor command)=>Strings.ResourceManager.GetString("CommandHelp"+command.Name,Strings.Culture)??command.Description;
    public static string Line(CadCommandDescriptor command)=>command.Syntax+" — "+Description(command);
}
