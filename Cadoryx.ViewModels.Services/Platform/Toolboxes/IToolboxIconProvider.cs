namespace Cadoryx.ViewModels.Services.Platform;

public interface IToolboxIconProvider
{
    object ModelTree { get; }
    object Properties { get; }
    object Modeling { get; }
    object Messages { get; }
    object CommandLine => Messages;
    object Assistant => Messages;
    object Review => Properties;
    /// <summary>The bill of materials panel (2026-12-09).</summary>
    object Bom => Properties;
}
