using Cadoryx.Db;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06: "Edit sketch" on the ribbon answered "Select a sketch in the model tree first" even when the document had one
/// sketch only. The only sketch needs no choosing; with several, the chosen one is edited and none is guessed.
/// </summary>
public sealed class SketchToEditTests
{
    [Fact]
    public void TheOnlySketchNeedsNoChoosingAndOneOfSeveralIsNotGuessed()
    {
        var a=SketchId.New();var b=SketchId.New();
        Assert.Null(MainWindowViewModel.SketchToEdit(null,[]));
        Assert.Equal(a,MainWindowViewModel.SketchToEdit(null,[a]));
        Assert.Null(MainWindowViewModel.SketchToEdit(null,[a,b]));
        // The chosen one, whatever else there is.
        Assert.Equal(b,MainWindowViewModel.SketchToEdit(b,[a,b]));
        Assert.Equal(b,MainWindowViewModel.SketchToEdit(b,[a]));
    }
}
