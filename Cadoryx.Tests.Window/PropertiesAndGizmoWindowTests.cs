using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AvalonDock;
using AvalonDock.Layout;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, from the user's look at the panels: the modeling values show in the Properties panel and only while a tool is
/// at work; with nothing selected and no tool the panel is empty; a union, difference or intersection is asked for from the
/// 3D view's menu with several bodies selected and confirmed in the Properties panel; a body that had no move gizmo gets one;
/// the status bar switches the gizmo and the hover highlight; and with the hover highlight off nothing lights up when a
/// button is pressed or released over a body.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static SelectionTarget Pick(CadDocumentViewModel document,BodyId body)=>
        document.Scene.Items.Where(i=>i.BodyId==body).Select(i=>new SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)).Single();

    [ViewportFact]
    public Task TheModelingValuesShowInThePropertiesPanelOnlyWhileAToolIsAtWork()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,provider)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var document=main.ActiveDocument!;
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var pane=Tree(window).OfType<ViewportPane>().First();
        FrameworkElement Part(string name)=>(FrameworkElement)properties.FindName(name);
        var modeling=(ModelingToolboxView)Part("ModelingParameters");
        string[] Shown()=>[..Tree(properties).OfType<TextBlock>().Where(t=>t.IsVisible&&t.Text.Length>0).Select(t=>t.Text)];

        // Nothing selected and no tool: the panel is empty, and no panel of modeling values is anywhere in the window.
        Assert.Equal(CadModelingMode.None,document.ModelingMode);
        Assert.False(modeling.IsVisible);Assert.Null(properties.FindName("BooleanPending"));Assert.False(Part("SelectionProperties").IsVisible);
        Assert.Empty(Shown());
        Assert.Single(Tree(window).OfType<ModelingToolboxView>());
        Assert.DoesNotContain(((ToggleDockingManager)window.FindName("dockManager")).Layout.Descendents().OfType<LayoutAnchorable>(),a=>a.ContentId=="toolbox.modeling");

        // A tool from the ribbon: its values take the panel, under the tool's name. The tool is chosen on the ribbon, so the
        // form has no list of tools, no button to draw again, and no union, difference or intersection.
        await main.StartToolCommand.ExecuteAsync("Box");await HiddenDesktop.Settle(200);
        Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.True(document.IsViewportConstructing);
        Assert.True(modeling.IsVisible);Assert.False(Part("SelectionProperties").IsVisible);
        Assert.Equal("长方体",modeling.ModelingTitleText.Text);
        Assert.Null(modeling.FindName("ModelingToolInput"));Assert.Null(modeling.FindName("ModelingDrawButton"));
        Assert.DoesNotContain("布尔运算",Tree(modeling).OfType<Expander>().Select(e=>e.Header as string));
        Assert.Contains("宽度 X（mm）",Shown());Assert.Contains("深度 Y（mm）",Shown());Assert.Contains("高度 Z（mm）",Shown());

        // Esc in the view ends the tool: the panel is empty again.
        pane.Shortcut(new(27,0));await HiddenDesktop.Settle(150);
        Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(document.IsViewportConstructing);Assert.False(modeling.IsVisible);Assert.Empty(Shown());

        // The values typed in, previewed and confirmed: the tool is over and the panel empty, until the body is selected.
        await main.StartToolCommand.ExecuteAsync("Box");document.CancelViewportConstruction();await HiddenDesktop.Settle(100);
        Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.True(modeling.IsVisible);
        document.PositionX=0;document.PositionY=0;document.PositionZ=0;document.SizeX=40;document.SizeY=30;document.SizeZ=20;
        await document.PreviewCommand.ExecuteAsync(null);Assert.True(document.HasPreview);Assert.True(modeling.IsVisible);
        await document.ConfirmCommand.ExecuteAsync(null);await Until(()=>!document.IsWorking,()=>document.ToolStatus);await HiddenDesktop.Settle(300);
        Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(modeling.IsVisible);
        var item=Assert.Single(document.Scene.Items);var viewport=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible).Viewport!;
        main.FitViewCommand.Execute(null);await HiddenDesktop.Settle(400);
        document.Selection.Replace([Pick(document,item.BodyId)]);await HiddenDesktop.Settle(300);
        Assert.True(Part("SelectionProperties").IsVisible);Assert.False(modeling.IsVisible);Assert.NotNull(viewport.OccurrenceGizmoState);

        // The body's feature opened for editing, as a double click on the body does: its values take the panel under
        // "Edit: Box", and the move gizmo makes way for the size handles.
        document.EditFeature(document.SelectedBodyFeature!.Value);await HiddenDesktop.Settle(300);
        Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.NotNull(document.EditingFeature);
        Assert.True(modeling.IsVisible);Assert.False(Part("SelectionProperties").IsVisible);Assert.Equal("编辑：长方体",modeling.ModelingTitleText.Text);
        Assert.Null(viewport.OccurrenceGizmoState);
        // Esc closes the feature (2026-12-05: in the form, which has no Cancel button any more; the Cancel command as before). Before
        // 2026-12-04 Cancel ended the drawing only: the feature stayed open until another tool was started,
        // and no body could be moved with the gizmo or deleted meanwhile.
        Assert.Null(modeling.FindName("ModelingCancelButton"));
        modeling.ModelingSizeXInput.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(modeling)!,0,System.Windows.Input.Key.Escape){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
        await HiddenDesktop.Settle(300);
        Assert.Null(document.EditingFeature);Assert.Equal(CadModelingMode.None,document.ModelingMode);
        Assert.True(Part("SelectionProperties").IsVisible);Assert.NotNull(viewport.OccurrenceGizmoState);Assert.True(document.CanDeleteSelection);

        // A feature that was opened and left alone closes when another body is selected.
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(80,0,0)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);
        var second=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Second").Id;
        document.Selection.Replace([Pick(document,item.BodyId)]);await HiddenDesktop.Settle(200);
        document.EditFeature(document.SelectedBodyFeature!.Value);await HiddenDesktop.Settle(200);Assert.NotNull(document.EditingFeature);
        document.Selection.Replace([Pick(document,second)]);await HiddenDesktop.Settle(300);
        Assert.Null(document.EditingFeature);Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.True(Part("SelectionProperties").IsVisible);
        Assert.NotNull(viewport.OccurrenceGizmoState);
    });

    [ViewportFact]
    public Task SeveralSelectedBodiesAreUnitedFromTheViewsMenuAtOnceAndUndoTakesItBack()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,provider)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var pane=Tree(window).OfType<ViewportPane>().First();var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,20,RigidTransform3d.Translate(30,10,5)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);await HiddenDesktop.Settle(200);
        var second=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Second").Id;
        static string? Id(DependencyObject element)=>System.Windows.Automation.AutomationProperties.GetAutomationId(element);
        async Task<MenuItem> Menu()
        {
            var (w,h)=Size(host);pane.ReviewMenu.IsOpen=false;await HiddenDesktop.Settle(50);
            pane.OpenReviewMenu(host.PointToScreen(new Point(w-20,h-20)));await HiddenDesktop.Settle(150);
            return pane.ReviewMenu.Items.OfType<MenuItem>().Single(m=>Id(m)=="ViewportBoolean");
        }

        // The hover highlight is not in this menu any more; it is on the status bar.
        var boolean=await Menu();
        Assert.DoesNotContain(pane.ReviewMenu.Items.OfType<MenuItem>(),m=>Id(m)=="ViewportHighlightWhileHover");
        Assert.Equal("布尔运算",boolean.Header);
        Assert.Equal(new object[]{"并集","差集","交集"},boolean.Items.OfType<MenuItem>().Select(m=>m.Header));
        // One body, or none, is not enough: the row is not in the menu then (2026-12-06; before, it stood there greyed out).
        Assert.Equal(Visibility.Collapsed,boolean.Visibility);
        document.Selection.Replace([Pick(document,item.BodyId)]);await HiddenDesktop.Settle(100);
        Assert.Equal(Visibility.Collapsed,(await Menu()).Visibility);

        // Two bodies: the union is done at once (2026-12-05, user: "布尔运算的、也不需要这个确认吧"; before, its preview waited in the
        // Properties panel for Confirm or Cancel). One body of both volumes less what they share (the second box lies
        // 10 × 20 × 15 inside the first); nothing waits, and the panel has no part for it.
        document.Selection.Replace([Pick(document,item.BodyId),Pick(document,second)]);await HiddenDesktop.Settle(150);
        boolean=await Menu();Assert.Equal(Visibility.Visible,boolean.Visibility);Assert.True(boolean.IsEnabled);
        var union=boolean.Items.OfType<MenuItem>().Single(m=>Id(m)=="ViewportBooleanUnion");
        var twoBodies=document.Session.Snapshot;
        pane.ReviewMenu.IsOpen=false;union.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(()=>document.Session.Snapshot.Bodies.Count==1&&!document.IsWorking,()=>document.ToolStatus);await HiddenDesktop.Settle(200);
        Assert.False(document.HasPreview);Assert.Equal(CadModelingMode.None,document.ModelingMode);
        foreach(var name in new[]{"BooleanPending","BooleanPendingTitle","BooleanConfirmButton","BooleanCancelButton"})Assert.Null(properties.FindName(name));
        Assert.False(((FrameworkElement)properties.FindName("ModelingParameters")).IsVisible);
        Assert.DoesNotContain(Tree(properties).OfType<Button>().Where(b=>b.IsVisible),b=>b.Content as string is "确认" or "取消");
        var mass=await document.MeasureMassAsync(document.Session.Snapshot.Bodies.Values.Single());
        Assert.Equal(40*30*20+20*20*20-10*20*15,mass!.VolumeMm3,3);
        // The status bar says it is done, and no Enter or Esc is asked for.
        Assert.Equal(Cadoryx.Lang.Strings.Strings.CommittedStatus,main.StatusText);Assert.DoesNotContain(main.InputHints,hint=>hint.Keys=="Enter");
        // Undo takes it back in one step: the two bodies as they were.
        Assert.True(main.UndoCommand.CanExecute(null));main.UndoCommand.Execute(null);
        await Until(()=>document.Session.Snapshot.Bodies.Count==2,()=>"Undo did not bring the two bodies back.");
        Assert.True(twoBodies.Bodies.Keys.ToHashSet().SetEquals(document.Session.Snapshot.Bodies.Keys));
    });

    [ViewportFact]
    public Task ABodyThatIsNotAPlainPrimitiveGetsTheMoveGizmoAndTheStatusBarSwitchesIt()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,provider)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var pane=Tree(window).OfType<ViewportPane>().First();
        await document.SetGridAsync(document.GridVisible,document.GridSpacingMm,false);
        // Three boxes in one part; two of them united: the part has the union and a box.
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,20,RigidTransform3d.Translate(30,10,5)),"Second"));
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(0,60,0)),"Third"));
        await Until(()=>viewport.VisibleBodyCount==3);
        var second=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Second").Id;
        await document.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Fuse,[item.BodyId,second]));
        await Until(()=>viewport.VisibleBodyCount==2);await HiddenDesktop.Settle(300);main.FitViewCommand.Execute(null);await HiddenDesktop.Settle(500);
        var snapshot=document.Session.Snapshot;var third=snapshot.Bodies.Values.Single(b=>b.Name=="Third");
        var united=snapshot.Bodies.Values.Single(b=>b.Id!=third.Id);
        Assert.IsType<BooleanRecipe>(snapshot.Features[united.Producer!.Value].Recipe);
        Assert.Equal(2,((PartDefinition)snapshot.Definitions[united.PartId]).Bodies.Length);

        // The union selected: it has the gizmo. It had none, being neither a plain primitive nor the only body of its part.
        document.Selection.Replace([Pick(document,united.Id)]);await HiddenDesktop.Settle(300);
        Assert.NotNull(viewport.OccurrenceGizmoState);
        int features=snapshot.Features.Count;double before=united.Geometry.Bounds.Min.X;var state=snapshot.StateId;
        var end=PressAndDragXArrow(viewport,60);viewport.PointerReleased(0,end.X,end.Y,0);
        await Until(()=>document.Session.Snapshot.StateId!=state&&!document.IsWorking,()=>main.StatusText);await HiddenDesktop.Settle(400);
        // The drag made a "Move body" feature; the moved body is selected and has the gizmo; the box beside it stayed.
        snapshot=document.Session.Snapshot;
        Assert.Equal(features+1,snapshot.Features.Count);Assert.Equal(2,snapshot.Bodies.Count);
        var moved=snapshot.Bodies[Assert.Single(document.Selection.Items).BodyId];
        var move=Assert.IsType<TransformRecipe>(snapshot.Features[moved.Producer!.Value].Recipe);
        Assert.True(move.Transform.Translation.X>1&&Math.Abs(move.Transform.Translation.Y)<1e-6&&Math.Abs(move.Transform.Translation.Z)<1e-6,$"The body moved by {move.Transform.Translation}.");
        Assert.Equal(before+move.Transform.Translation.X,moved.Geometry.Bounds.Min.X,4);
        Assert.Equal(third.Geometry.Revision,snapshot.Bodies[third.Id].Geometry.Revision);
        Assert.NotNull(viewport.OccurrenceGizmoState);
        // Another drag moves it on with the same feature: the history does not grow by one feature a drag.
        state=snapshot.StateId;double first=move.Transform.Translation.X;
        end=PressAndDragXArrow(viewport,40);viewport.PointerReleased(0,end.X,end.Y,0);
        await Until(()=>document.Session.Snapshot.StateId!=state&&!document.IsWorking,()=>main.StatusText);await HiddenDesktop.Settle(400);
        snapshot=document.Session.Snapshot;
        Assert.Equal(features+1,snapshot.Features.Count);
        var again=snapshot.Bodies[Assert.Single(document.Selection.Items).BodyId];Assert.Equal(moved.Id,again.Id);
        Assert.True(((TransformRecipe)snapshot.Features[again.Producer!.Value].Recipe).Transform.Translation.X>first+1);
        Assert.NotNull(viewport.OccurrenceGizmoState);
        // One undo for each drag.
        await document.Session.UndoAsync();await document.Session.UndoAsync();await HiddenDesktop.Settle(300);
        Assert.Equal(features,document.Session.Snapshot.Features.Count);

        // Several bodies selected: no gizmo, and a move asked for with G says why.
        document.Selection.Replace([Pick(document,united.Id),Pick(document,third.Id)]);await HiddenDesktop.Settle(300);
        Assert.Null(viewport.OccurrenceGizmoState);
        Assert.False(pane.StartKeyedTransform(KeyedTransformKind.Move));
        Assert.Equal("没有移动手柄：选中了多个实体，手柄一次只移动一个实体或一个实例。",main.StatusText);

        // The status bar's switch: off, a selected body has no gizmo; G brings it for that selection; on again, it is back.
        var bar=Tree(window).OfType<MainStatusBarView>().Single();
        var toggle=(ToggleButton)bar.FindName("MoveGizmoInput");
        Assert.True(toggle.IsVisible);Assert.Equal("选中后显示移动手柄",toggle.ToolTip);Assert.True(toggle.IsChecked);Assert.True(main.ShowMoveGizmo);
        document.Selection.Replace([Pick(document,third.Id)]);await HiddenDesktop.Settle(300);Assert.NotNull(viewport.OccurrenceGizmoState);
        toggle.Command.Execute(null);await HiddenDesktop.Settle(300);
        Assert.False(main.ShowMoveGizmo);Assert.False(toggle.IsChecked);Assert.Null(viewport.OccurrenceGizmoState);
        var store=(IApplicationSettingsStore)provider.GetService(typeof(IApplicationSettingsStore))!;Assert.False(store.Load().Interaction.ShowMoveGizmo);
        Assert.Equal("选中后不再显示移动手柄；仍可按 G 移动、按 R 转动。",main.StatusText);
        document.Selection.Replace([]);await HiddenDesktop.Settle(100);document.Selection.Replace([Pick(document,third.Id)]);await HiddenDesktop.Settle(300);
        Assert.Null(viewport.OccurrenceGizmoState);
        Assert.True(pane.StartKeyedTransform(KeyedTransformKind.Move));Assert.NotNull(viewport.OccurrenceGizmoState);
        pane.Shortcut(new(27,0));await HiddenDesktop.Settle(200);
        toggle.Command.Execute(null);await HiddenDesktop.Settle(300);
        Assert.True(main.ShowMoveGizmo);Assert.True(toggle.IsChecked);Assert.True(store.Load().Interaction.ShowMoveGizmo);
        document.Selection.Replace([Pick(document,third.Id)]);await HiddenDesktop.Settle(300);Assert.NotNull(viewport.OccurrenceGizmoState);
    });

    [ViewportFact]
    public Task WithTheHoverHighlightOffNothingLightsUpWhenAButtonIsPressedOrReleasedOverABody()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,provider)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var (w,h)=Size(host);
        var on=viewport.WorldToScreen(new Vector3d(20,15,20));
        var bar=Tree(window).OfType<MainStatusBarView>().Single();var toggle=(ToggleButton)bar.FindName("HoverHighlightInput");
        Assert.True(toggle.IsVisible);Assert.Equal("悬停高亮",toggle.ToolTip);Assert.True(toggle.IsChecked);Assert.True(main.HoverHighlight);

        // On: the body under the mouse lights up.
        int lit=viewport.HoverHighlightCount;
        viewport.PointerMoved(3,3,0,0);viewport.PointerMoved(on.X,on.Y,0,0);await HiddenDesktop.Settle(100);
        Assert.True(viewport.HoverHighlightCount>lit,"The body under the mouse did not light up with the hover highlight on.");
        viewport.PointerMoved(3,3,0,0);await HiddenDesktop.Settle(100);

        // Off, from the status bar: a setting of the application, said in the status bar.
        toggle.Command.Execute(null);await HiddenDesktop.Settle(200);
        Assert.False(main.HoverHighlight);Assert.False(toggle.IsChecked);Assert.False(viewport.HighlightWhileHover);Assert.False(document.Review.HighlightWhileHover);
        Assert.Equal("悬停高亮已关闭。",main.StatusText);
        var store=(IApplicationSettingsStore)provider.GetService(typeof(IApplicationSettingsStore))!;Assert.False(store.Load().Interaction.EnablePreselection);
        // Moving, turning the view with the right button and letting go over the body, the wheel, a click that selects, a
        // click on nothing: the body is found each time, and never drawn lit. Before, the release found the body with its
        // highlight and took the pointer away again, and the body was drawn lit in between.
        lit=viewport.HoverHighlightCount;
        var plain=Picture(host);
        viewport.PointerMoved(on.X,on.Y,0,0);
        viewport.PointerPressed(2,on.X-40,on.Y-30,0);viewport.PointerMoved(on.X-20,on.Y-15,4,0);viewport.PointerMoved(on.X-40,on.Y-30,4,0);viewport.PointerReleased(2,on.X-40,on.Y-30,0);
        viewport.PointerMoved(on.X,on.Y,0,0);
        viewport.MouseWheel(120,on.X,on.Y,0);viewport.MouseWheel(-120,on.X,on.Y,0);
        await HiddenDesktop.Settle(150);
        Assert.Equal(lit,viewport.HoverHighlightCount);
        viewport.PointerPressed(0,on.X,on.Y,0);viewport.PointerReleased(0,on.X,on.Y,0);await HiddenDesktop.Settle(200);
        Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);
        viewport.PointerPressed(0,5,h-5,0);viewport.PointerReleased(0,5,h-5,0);await HiddenDesktop.Settle(200);
        Assert.Empty(document.Selection.Items);
        Assert.Equal(lit,viewport.HoverHighlightCount);

        // On again: the body lights up again.
        toggle.Command.Execute(null);await HiddenDesktop.Settle(200);
        Assert.True(main.HoverHighlight);Assert.True(viewport.HighlightWhileHover);Assert.Equal("悬停高亮已打开。",main.StatusText);
        viewport.PointerMoved(3,3,0,0);viewport.PointerMoved(on.X,on.Y,0,0);await HiddenDesktop.Settle(100);
        Assert.True(viewport.HoverHighlightCount>lit);
    });
}
