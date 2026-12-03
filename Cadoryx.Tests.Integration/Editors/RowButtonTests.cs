using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using CommunityToolkit.Mvvm.Input;
using Xunit;

namespace Cadoryx.Tests.Editors;

/// <summary>
/// 2026-12-03 review: buttons that act on the chosen row of an editor's list or table were enabled with no row chosen, an empty list or
/// a row already at the end, and did nothing when pressed. They are off in those states and are told when a row is chosen.
/// </summary>
public sealed class RowButtonTests
{
    private static readonly BoxRecipe Block=new(40,30,20,RigidTransform3d.Identity);
    private sealed class Scene:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}
        public Scene(DocumentSnapshot? initial=null){Session=new(initial??DocumentSnapshot.Create("Rows"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        public Task Run(ICadDocumentCommand command)=>Session.ExecuteAsync(command);
        public async ValueTask DisposeAsync(){Document.Detach();await Session.DisposeAsync();}
    }
    private static bool Can(IRelayCommand command)=>command.CanExecute(null);
    private static Func<int> Changes(IRelayCommand command){int count=0;command.CanExecuteChanged+=(_,_)=>count++;return ()=>count;}

    [Fact]
    public async Task TheParameterButtonsWaitForAParameterAndABinding()
    {
        await using var s=new Scene();await s.Run(new AddBodyCommand(new CylinderRecipe(5,10,RigidTransform3d.Identity),"Pin"));
        await using var editor=new ParameterEditorViewModel(s.Document,s.Kernel);
        Assert.Null(editor.SelectedParameter);Assert.False(Can(editor.DeleteParameterCommand));Assert.False(Can(editor.DetachBindingCommand));
        var told=Changes(editor.DeleteParameterCommand);
        editor.NewParameterCommand.Execute(null);editor.ParameterName="width";editor.Expression="20 mm";editor.ApplyParameterCommand.Execute(null);
        Assert.NotNull(editor.SelectedParameter);Assert.True(Can(editor.DeleteParameterCommand));Assert.True(told()>0,"Choosing a row must tell the button.");
        Assert.False(Can(editor.DetachBindingCommand));
        editor.SelectedParameter=null;Assert.False(Can(editor.DeleteParameterCommand));
    }

    [Fact]
    public async Task TheDatumPlaneButtonsWaitForAPlane()
    {
        var (initial,part)=TestDocuments.SinglePart();await using var s=new Scene(initial);await s.Run(new AddBodyCommand(Block,"Block",part));
        await using var editor=new DatumEditorViewModel(s.Document,s.Kernel);
        Assert.Null(editor.SelectedPlane);Assert.False(Can(editor.DeletePlaneCommand));Assert.False(Can(editor.DetachPlaneCommand));
        editor.NewPlaneCommand.Execute(null);editor.ApplyPlaneCommand.Execute(null);
        Assert.NotNull(editor.SelectedPlane);Assert.True(Can(editor.DeletePlaneCommand));Assert.True(Can(editor.DetachPlaneCommand));
        editor.DeletePlaneCommand.Execute(null);
        Assert.Null(editor.SelectedPlane);Assert.False(Can(editor.DeletePlaneCommand));Assert.False(Can(editor.DetachPlaneCommand));
    }

    [Fact]
    public async Task TheOutlinePointButtonsStopAtTheEndsAndKeepThreePoints()
    {
        await using var s=new Scene();
        await using var editor=new SheetMetalEditorViewModel(s.Document,s.Kernel);
        var points=editor.OutlinePoints;Assert.True(points.Count>3);
        editor.SelectedOutlinePoint=null;
        Assert.False(Can(editor.RemoveOutlinePointCommand));Assert.False(Can(editor.MoveOutlinePointUpCommand));Assert.False(Can(editor.MoveOutlinePointDownCommand));
        var told=Changes(editor.MoveOutlinePointUpCommand);
        editor.SelectedOutlinePoint=points[0];
        Assert.True(Can(editor.RemoveOutlinePointCommand));Assert.False(Can(editor.MoveOutlinePointUpCommand));Assert.True(Can(editor.MoveOutlinePointDownCommand));
        var first=points[0];editor.MoveOutlinePointDownCommand.Execute(null);
        Assert.Equal(1,points.IndexOf(editor.SelectedOutlinePoint!));Assert.Same(first,editor.SelectedOutlinePoint);
        Assert.True(Can(editor.MoveOutlinePointUpCommand));Assert.True(told()>0,"Moving the row must tell the button.");
        editor.SelectedOutlinePoint=points[^1];Assert.False(Can(editor.MoveOutlinePointDownCommand));Assert.True(Can(editor.MoveOutlinePointUpCommand));
        while(points.Count>3)editor.RemoveOutlinePointCommand.Execute(null);
        Assert.NotNull(editor.SelectedOutlinePoint);Assert.False(Can(editor.RemoveOutlinePointCommand));
    }
}
