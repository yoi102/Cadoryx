using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, the second look at FreeCAD and Blender (their keys and commands were read from the installed programs): the keypad's 9
/// shows the opposite side and Ctrl with its 4, 6, 8, 2 moves the view (Blender), Shift+Left and Shift+Right turn the picture by a
/// quarter and Shift+End and End remember a view and go back to it (FreeCAD), and Ctrl+I inverts the selection (Blender).
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheViewIsSeenFromTheOppositeSideTurnedAQuarterMovedByStepsAndRemembered()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var pane=Tree(window).OfType<ViewportPane>().First();
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        async Task Key(int key){SendMessageW(host.Handle,0x100,key,0);SendMessageW(host.Handle,0x101,key,0);await Still();}
        // Keys with Shift or Ctrl go to the pane as the viewport hands them over (a window message cannot carry the modifier's state).
        async Task Chord(int key,int modifiers){Assert.True(OcctViewportHost.IsViewKey(key,modifiers)||modifiers==2);Assert.True(pane.RunViewKey(new(key,modifiers)));await Still();}
        static bool Same(Vector3d a,Vector3d b,double tolerance=1e-6)=>(a-b).Length<=tolerance*Math.Max(1,b.Length);
        main.SetViewCommand.Execute("Front");await Still();document.FitView();await Still();
        var front=viewport.CaptureCamera();var back=front.Eye-front.Target;
        Assert.True(Same(front.Up,new(0,0,1))&&back.Y<0,$"The front view looks from {back} with up {front.Up}.");

        // Keypad 9: the opposite side, half a turn about the vertical; again, the front.
        await Key(0x69);var opposite=viewport.CaptureCamera();
        Assert.True(Same(opposite.Eye-opposite.Target,new(-back.X,-back.Y,back.Z))&&Same(opposite.Up,front.Up)&&Same(opposite.Target,front.Target),
            $"The opposite side looks from {opposite.Eye-opposite.Target}.");
        Assert.Equal(front.Scale,opposite.Scale,6);
        await Key(0x69);Assert.True(Same(viewport.CaptureCamera().Eye,front.Eye));

        // Shift+Left: the picture turns a quarter counter-clockwise, so what was above the centre is at its left. Shift+Right turns it back.
        var above=front.Target+new Vector3d(0,0,10);
        var c=viewport.WorldToScreen(front.Target);var p=viewport.WorldToScreen(above);
        Assert.True(p.Y<c.Y-5&&Math.Abs(p.X-c.X)<=2,$"Before the turn the point above the centre is at {p}, the centre at {c}.");
        await Chord(0x25,1);
        c=viewport.WorldToScreen(front.Target);p=viewport.WorldToScreen(above);
        Assert.True(p.X<c.X-5&&Math.Abs(p.Y-c.Y)<=2,$"After Shift+Left the point that was above the centre is at {p}, the centre at {c}.");
        Assert.True(Same(viewport.CaptureCamera().Eye,front.Eye)&&Same(viewport.CaptureCamera().Up,new(1,0,0)));
        await Chord(0x27,1);Assert.True(Same(viewport.CaptureCamera().Up,front.Up));
        await Chord(0x27,1);Assert.True(Same(viewport.CaptureCamera().Up,new(-1,0,0)));
        await Chord(0x25,1);Assert.True(Same(viewport.CaptureCamera().Up,front.Up));

        // Ctrl+keypad 6: the camera goes right by an eighth of the height shown, so the model goes that far left in the picture.
        var (w,h)=Size(host);c=viewport.WorldToScreen(front.Target);
        await Chord(0x66,2);
        var moved=viewport.CaptureCamera();
        Assert.True(Same(moved.Target,front.Target+new Vector3d(front.Scale*ViewportPane.PanStep,0,0)),$"The target went to {moved.Target} from {front.Target}; the view shows {front.Scale:G6} mm.");
        p=viewport.WorldToScreen(front.Target);
        Assert.True(Math.Abs(c.X-p.X-h*ViewportPane.PanStep)<=3&&Math.Abs(p.Y-c.Y)<=1,$"The model went from {c} to {p} in a view {h} px high.");
        await Chord(0x64,2);Assert.True(Same(viewport.CaptureCamera().Target,front.Target));
        await Chord(0x68,2);Assert.True(Same(viewport.CaptureCamera().Target,front.Target+new Vector3d(0,0,front.Scale*ViewportPane.PanStep)));
        await Chord(0x62,2);Assert.True(Same(viewport.CaptureCamera().Target,front.Target));

        // End with nothing remembered says so. Shift+End remembers the view; from another view End comes back to it.
        await Key(0x23);Assert.Equal("还没有记住视图，按 Shift+End 记住当前视图。",main.StatusText);Assert.True(Same(viewport.CaptureCamera().Eye,front.Eye));
        await Chord(0x68,2);await Chord(0x25,1);var kept=viewport.CaptureCamera();
        await Chord(0x23,1);Assert.Equal("已记住当前视图，按 End 回到这里。",main.StatusText);Assert.True(document.HasWorkingView);
        main.SetViewCommand.Execute("Top");await Still();main.ZoomViewCommand.Execute("In");await Still();
        Assert.False(Same(viewport.CaptureCamera().Eye,kept.Eye));
        await Key(0x23);Assert.Equal("已回到记住的视图。",main.StatusText);
        var again=viewport.CaptureCamera();
        Assert.True(Same(again.Eye,kept.Eye)&&Same(again.Target,kept.Target)&&Same(again.Up,kept.Up),$"Back at {again.Eye} with up {again.Up}; remembered {kept.Eye} with up {kept.Up}.");
        Assert.Equal(kept.Scale,again.Scale,6);

        // The "more views" menu of the view tab has the same commands, with their keys.
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ViewTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var more=Tree(ribbon).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="AxonometricMenuButton");
        more.ContextMenu!.DataContext=main;await HiddenDesktop.Settle(30);
        var entries=more.ContextMenu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(new object[]{"对面视图","视图向左转 90°","视图向右转 90°","记住当前视图","回到记住的视图"},entries.Skip(4).Select(e=>e.Header));
        Assert.Equal(new[]{"Num 9","Shift+←","Shift+→","Shift+End","End"},entries.Skip(4).Select(e=>e.InputGestureText));
        Assert.All(entries,e=>Assert.True(e.Command.CanExecute(e.CommandParameter)));
        main.SetViewCommand.Execute("Front");await Still();
        entries[5].Command.Execute(entries[5].CommandParameter);await Still();Assert.True(Same(viewport.CaptureCamera().Up,new(1,0,0)));
        entries[6].Command.Execute(entries[6].CommandParameter);await Still();Assert.True(Same(viewport.CaptureCamera().Up,new(0,0,1)));

        // Ctrl+I is the window's key for "Invert": with a second body, nothing selected selects both, one selected leaves the other.
        var binding=ViewportPane.MatchingBinding(window.InputBindings,System.Windows.Input.Key.I,ModifierKeys.Control);
        Assert.Same(main.InvertSelectionCommand,binding?.Command);
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(80,0,0)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);
        var second=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Second").Id;
        document.Selection.Replace([]);await HiddenDesktop.Settle(80);
        binding!.Command.Execute(null);await HiddenDesktop.Settle(120);
        Assert.True(document.Selection.Items.Select(i=>i.BodyId).ToHashSet().SetEquals([item.BodyId,second]),"Both bodies are not selected.");
        binding.Command.Execute(null);await HiddenDesktop.Settle(120);Assert.Empty(document.Selection.Items);
        document.Selection.Replace(document.Scene.Items.Where(i=>i.BodyId==second).Select(i=>new Cadoryx.Editor.SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)));await HiddenDesktop.Settle(80);
        binding.Command.Execute(null);await HiddenDesktop.Settle(120);
        Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);
    });
}
