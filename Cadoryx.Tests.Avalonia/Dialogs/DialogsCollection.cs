using Xunit;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>
/// The dialog tests run one at a time and alone: each points the process's user folder (CADORYX_USER_DATA) at a folder of its own and makes
/// a main window, whose dialog host is the application's one (DialogHosts.Root); a test running beside them would take both away.
/// </summary>
[CollectionDefinition(Name,DisableParallelization=true)]
public sealed class DialogsCollection
{
    public const string Name="Dialogs";
}
