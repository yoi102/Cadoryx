using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// Picking for the editors in the main view (2026-12-01): a face picked there brings back the clicked point on it, in the view's
/// coordinates and in the body's own, so a hole lands where it was clicked even on a moved instance.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task APickedFaceGivesTheClickedPointInTheViewAndInTheBody()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Pick"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            // The instance is moved 100 mm along X: the view and the body count from different origins.
            var scene=CadScene.FromDocument(session.Snapshot);var item=Assert.Single(scene.Items);
            viewport.SetScene(scene with{Items=[item with{WorldTransform=RigidTransform3d.Translate(100,0,0)}]});
            viewport.SetProjection(CadProjection.Top);viewport.FitAll();await HiddenDesktop.Settle(50);
            AssemblyDatumPick? pick=null;string? rejected=null;
            viewport.AssemblyDatumSelected+=(_,p)=>pick=p;viewport.AssemblyDatumPickRejected+=(_,m)=>rejected=m;
            viewport.SetAssemblyDatumSelection(TopologyKind.Face);await HiddenDesktop.Settle(50);

            // The top of the 40 × 30 × 20 block, at (10, 12) of the body.
            await ClickAt(host,new(110,12,20));
            Assert.True(pick is not null,rejected??"No pick.");
            Assert.Equal(TopologyKind.Face,pick!.Kind);
            var world=Assert.NotNull(pick.WorldPoint);var local=Assert.NotNull(pick.LocalPoint);
            Assert.Equal(20,local.Z,4);
            Assert.True(Math.Abs(local.X-10)<1&&Math.Abs(local.Y-12)<1,$"Clicked at {local}.");
            Assert.Equal(world.X-100,local.X,6);Assert.Equal(world.Y,local.Y,6);Assert.Equal(world.Z,local.Z,6);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>
    /// The hole editor's "pick on the model" takes a click in the main view while the editor stays open: the top of the block is the
    /// entry plane and the hole's U/V are where it was clicked.
    /// </summary>
    [ViewportFact]
    public Task AHolePositionIsPickedByClickingTheBlockInTheMainView()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);

        var editing=main.EditHolesCommand.ExecuteAsync(null);
        await Until(()=>EditorWindows.Current is {IsLoaded:true});var window2=Assert.IsType<HoleEditorWindow>(EditorWindows.Current);var editor=window2.Editor;
        // The box suggests the middle of its top.
        Assert.Equal((20.0,15.0,20.0),(editor.U,editor.V,editor.OriginZ));
        await Press(Find<Button>(window2,"PickPositionButton"));
        Assert.True(document.IsModelPickPending);Assert.Equal(Strings.HolePickHint,document.ToolStatus);Assert.Equal(Strings.HolePickHint,main.StatusText);

        await ClickAt(host,new(10,12,20));
        await Until(()=>editor.CanConfirm,()=>editor.Status+" / "+document.ToolStatus);
        Assert.False(document.IsModelPickPending);
        Assert.True(Math.Abs(editor.U-10)<1&&Math.Abs(editor.V-12)<1,$"U/V {editor.U}, {editor.V}.");Assert.Equal(20,editor.OriginZ);
        // The click was given: nothing asks for it any more (2026-12-16: the prompt stayed in the status bar).
        Assert.Equal(Strings.Ready,main.StatusText);
        // Esc in the view gives the next pick up, and its prompt goes too.
        await Press(Find<Button>(window2,"PickPositionButton"));Assert.Equal(Strings.HolePickHint,main.StatusText);
        document.CancelModelPick();await Until(()=>editor.PickPositionCommand.ExecutionTask is not {IsCompleted:false});Assert.Equal(Strings.Ready,main.StatusText);
        await Press(Find<Button>(window2,"CancelButton"));await Until(()=>editing.IsCompleted);
        Assert.Single(document.Session.Snapshot.Bodies);
    });
}
