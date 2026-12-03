using Cadoryx.ViewModels;
using Xunit;
using Operation=Cadoryx.Db.Features.LocalFeatureOperation;

namespace Cadoryx.Tests.Features;

public sealed partial class ContourLocalTests
{
    /// <summary>
    /// 2026-12-03 review: with no contour program the remove, clear, reselect and move buttons were enabled and did nothing.
    /// They follow the program list and the chosen row, and the move buttons stop at the ends.
    /// </summary>
    [Fact]public async Task TheProgramButtonsFollowTheListAndTheChosenRow()
    {
        await using var f=await Fixture.Create();
        await using var editor=new ContourLocalEditorViewModel(f.Document,f.Kernel,Operation.Fillet);
        editor.SelectedSource=Assert.Single(editor.Sources);
        bool Can(CommunityToolkit.Mvvm.Input.IRelayCommand command)=>command.CanExecute(null);
        Assert.Empty(editor.Programs);
        Assert.False(Can(editor.RemoveProgramCommand));Assert.False(Can(editor.ClearProgramsCommand));Assert.False(Can(editor.ReselectProgramCommand));
        Assert.False(Can(editor.MoveProgramUpCommand));Assert.False(Can(editor.MoveProgramDownCommand));

        int changes=0;editor.MoveProgramDownCommand.CanExecuteChanged+=(_,_)=>changes++;
        await editor.PickExactAsync(f.Select(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,b=>Math.Abs(b.Maximum.X)<1e-5&&Math.Abs(b.Maximum.Y)<1e-5&&b.SizeZ>14.99));
        await editor.PickExactAsync(f.Select(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,b=>b.Minimum.X>9.99&&b.Minimum.Y>11.99&&b.SizeZ>14.99));
        Assert.Equal(2,editor.Programs.Count);Assert.True(Can(editor.ClearProgramsCommand));

        editor.SelectedProgram=editor.Programs[0];Assert.True(changes>0,"Choosing a row must tell the buttons.");
        Assert.True(Can(editor.RemoveProgramCommand));Assert.True(Can(editor.ReselectProgramCommand));
        Assert.False(Can(editor.MoveProgramUpCommand));Assert.True(Can(editor.MoveProgramDownCommand));
        editor.MoveProgramDownCommand.Execute(null);
        Assert.Same(editor.Programs[1],editor.SelectedProgram);Assert.True(Can(editor.MoveProgramUpCommand));Assert.False(Can(editor.MoveProgramDownCommand));

        editor.SelectedProgram=null;
        Assert.False(Can(editor.RemoveProgramCommand));Assert.False(Can(editor.ReselectProgramCommand));Assert.False(Can(editor.MoveProgramUpCommand));
        editor.ClearProgramsCommand.Execute(null);Assert.Empty(editor.Programs);Assert.False(Can(editor.ClearProgramsCommand));
    }
}
