using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Diagnostics;

internal static partial class SelfCheck
{
    /// <summary>
    /// The main window's 3D view under the mouse and the keys (2026-12-08): window messages sent to the native view's own window, as the WPF
    /// interface's window tests send them (Cadoryx.Tests.Window: ViewportWindowTests, NavigationWindowTests, ViewMenuWindowTests,
    /// KeyedTransformWindowTests), and what they did, read from the document's view model and from the view's pictures (input/*.bmp). The
    /// main window is the application's, made from its services, with a 40×30×20 box made with the Box tool as the user makes one. Each step
    /// starts from nothing selected and everything fitted, and is reported on its own.
    /// </summary>
    private static async Task ViewportInputAsync(SelfCheckReport report,string output)
    {
        ViewInput? input=null;
        await Step(report,"input-main-window",async ()=>{input=await ViewInput.OpenAsync(Path.Combine(output,"input"));return input.Describe();});
        Task Run(string name,Func<ViewInput,Task<string>> step)=>
            Step(report,name,()=>input is {} open?step(open):throw new InvalidOperationException("The main window of the input steps was not made."));
        try
        {
            await Run("input-click-selects",i=>i.ClickSelectsAsync());
            await Run("input-click-beside-clears",i=>i.ClickBesideClearsAsync());
            await Run("input-right-drag-orbits",i=>i.RightDragOrbitsAsync());
            await Run("input-middle-drag-pans",i=>i.MiddleDragPansAsync());
            await Run("input-wheel-zooms",i=>i.WheelZoomsAsync());
            await Run("input-double-click-edits",i=>i.DoubleClickEditsAsync());
            await Run("input-right-click-menu",i=>i.RightClickMenuAsync());
            await Run("input-menu-takes-the-click",i=>i.MenuTakesTheClickAsync());
            await Run("input-keys-fit",i=>i.FitKeysAsync());
            await Run("input-keys-hide-show",i=>i.HideShowKeysAsync());
            await Run("input-keys-delete",i=>i.DeleteKeyAsync());
            await Run("input-keyed-move",i=>i.KeyedMoveAsync());
            await Run("input-fillet-window-alone",i=>i.FilletWindowAloneAsync());
            await Run("input-dialog-over-the-view",i=>i.DialogOverTheViewAsync());
        }
        finally{if(input is not null)await input.DisposeAsync();}
    }
}

/// <summary>
/// The main window of the input steps, and the messages they send to its 3D view: the mouse's and the keys' window messages, sent to the
/// native view's window (OcctViewportHost) on the self-check's own desktop. Coordinates are the view's client pixels.
/// </summary>
internal sealed partial class ViewInput : IAsyncDisposable
{
    private readonly ServiceProvider services;
    private readonly MainWindow window;
    private readonly MainWindowViewModel main;
    private readonly CadDocumentViewModel document;
    private readonly ViewportPane pane;
    private readonly string folder;
    private readonly Window? previousMain;
    // How many times Enter was pressed to keep the box.
    private int enters;
    private ViewInput(ServiceProvider services,MainWindow window,MainWindowViewModel main,CadDocumentViewModel document,ViewportPane pane,string folder,Window? previousMain)
    {this.services=services;this.window=window;this.main=main;this.document=document;this.pane=pane;this.folder=folder;this.previousMain=previousMain;}

    private const int LeftButton=1,MiddleButton=0x10,RightButton=2;
    private nint Handle=>pane.Host?.WindowHandle is {} handle&&handle!=0?handle:throw new InvalidOperationException("The 3D view has no native window.");
    private OcctViewport Viewport=>pane.Viewport??throw new InvalidOperationException("The 3D view is not made.");
    private CadBody Body=>document.Session.Snapshot.Bodies.Values.Single();

    /// <summary>
    /// The application's main window with a new document and the box in its 3D view. While the steps run it is the application's main window,
    /// as it is for the user: editors and menus take it as their owner.
    /// </summary>
    public static async Task<ViewInput> OpenAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        var collection=new ServiceCollection();
        Services.AppComposition.ConfigureServices(collection);
        var services=collection.BuildServiceProvider();
        var window=services.GetRequiredService<MainWindow>();
        var main=(MainWindowViewModel)window.DataContext!;
        var lifetime=Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var previousMain=lifetime?.MainWindow;
        try
        {
            window.OpensWithDocument=true;window.ShowActivated=false;window.Width=1366;window.Height=768;
            if(lifetime is not null)lifetime.MainWindow=window;
            window.Show();
            await Until(()=>main.ActiveDocument is not null,()=>"The main window made no document.");
            var document=main.ActiveDocument!;
            // The box made with the tool, as the user makes one (the WPF window tests' ToolBox): a primitive, which the gizmo moves. The
            // tool's form is let come up in the Properties panel first, and the values rest, as they do for the user, before Enter keeps
            // what they make (the form's own preview of changed values may come between; Enter is pressed again then).
            document.StartTool("Box");document.CancelViewportConstruction();
            await Task.Delay(500);
            document.PositionX=0;document.PositionY=0;document.PositionZ=0;document.SizeX=40;document.SizeY=30;document.SizeZ=20;
            await Task.Delay(300);
            var trace=new List<string>();
            string State(string when)=>$"{when}: working {document.IsWorking}, preview {document.HasPreview}, wanted {document.IsPreviewWanted}, mode {document.ModelingMode}, \"{document.ToolStatus}\"";
            for(int enter=1;enter<=3&&document.Session.Snapshot.Bodies.Count==0;enter++)
            {
                await Until(()=>!document.IsWorking,()=>"The tool's preview did not end: "+State("now"));
                await document.ApplyToolCommand.ExecuteAsync(null);trace.Add(State("Enter "+enter));
                await Task.Delay(300);
            }
            await Until(()=>!document.IsWorking&&document.Session.Snapshot.Bodies.Count==1,()=>"The box was not made: "+string.Join("; ",trace)+"; "+State("now"));

            ViewportPane? pane=null;
            await Until(()=>(pane=window.GetVisualDescendants().OfType<ViewportPane>().FirstOrDefault(p=>!p.IsSecondary&&ReferenceEquals(p.DataContext,document)))
                is {Viewport.VisibleBodyCount:1,IsSceneLoading:false},()=>"The 3D view does not show the box.");
            var input=new ViewInput(services,window,main,document,pane!,folder,previousMain){enters=trace.Count};
            await input.ResetAsync();
            return input;
        }
        catch
        {
            if(lifetime is not null)lifetime.MainWindow=previousMain;
            window.CloseAfterSmoke();await Task.Delay(200);await services.DisposeAsync();
            throw;
        }
    }
    public string Describe()
    {
        var (w,h)=Size();
        return $"main window {window.Bounds.Width:0}x{window.Bounds.Height:0}, 3D view {w}x{h} px, box {Body.Name} made with the Box tool (Enter pressed {enters}x), navigation {Viewport.NavigationStyle}";
    }
    public async ValueTask DisposeAsync()
    {
        try{if(pane.ReviewMenuCreated)pane.ReviewMenu.Close();}
        finally
        {
            if(Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime&&ReferenceEquals(lifetime.MainWindow,window))
                lifetime.MainWindow=previousMain;
            window.CloseAfterSmoke();
            // The views let go of their native windows after the window has gone.
            await Task.Delay(200);
            await services.DisposeAsync();
        }
    }

    // ---- What every step starts from, and the means of the steps ----

    /// <summary>No menu, no keyed move, no feature opened, nothing hidden, nothing selected, everything fitted.</summary>
    private async Task ResetAsync()
    {
        if(pane.ReviewMenuCreated)pane.ReviewMenu.Close();
        if(pane.KeyedTransform is not null)await KeyAsync(0x1B);
        if(document.EditingFeature is not null||document.ModelingMode!=CadModelingMode.None)document.CancelModeling();
        if(document.Review.ShowAllCommand.CanExecute(null))document.Review.ShowAllCommand.Execute(null);
        document.Selection.Replace([]);
        await Settle(100);
        document.FitView();await StillAsync();
    }
    private static async Task Until(Func<bool> done,Func<string> state,int milliseconds=15000)
    {
        var clock=Stopwatch.StartNew();
        while(!done())
        {
            if(clock.ElapsedMilliseconds>milliseconds)throw new InvalidOperationException("Not in time: "+state());
            await Task.Delay(20);
        }
    }
    private static Task Settle(int milliseconds=80)=>Task.Delay(milliseconds);
    /// <summary>Waits until the camera's eased move has ended.</summary>
    private async Task StillAsync(){await Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await Settle(60);}
    private (int Width,int Height) Size()=>Native.GetClientRect(Handle,out var r)?(r.Right,r.Bottom):throw new InvalidOperationException("The 3D view's size is not known.");
    /// <summary>
    /// Sends the view a message while no key is down. The view asks the thread's key state for Shift, Ctrl and Alt, and a thread starts with the
    /// keys that are down on the keyboard: one the user held on their own desktop just then stayed down on this one, which gets no input
    /// (2026-12-16: with a Shift, the click beside the model cleared nothing, the right click opened no menu and F walked).
    /// </summary>
    private void Send(uint message,nint w,nint l){ReleaseKeys();Native.SendMessageW(Handle,message,w,l);}
    private static void ReleaseKeys()
    {
        var state=Native.KeyboardState();
        if(Array.TrueForAll(state,key=>(key&0x80)==0))return;
        for(int key=0;key<state.Length;key++)state[key]&=0x7F;
        Native.SetKeyboardState(state);
    }
    private static nint At(int x,int y)=>((y&0xFFFF)<<16)|(x&0xFFFF);
    private static nint At((int X,int Y) p)=>At(p.X,p.Y);
    private nint ScreenAt((int X,int Y) p)
    {
        var point=new Native.Point{X=p.X,Y=p.Y};
        if(!Native.ClientToScreen(Handle,ref point))throw new InvalidOperationException("The 3D view's place on the screen is not known.");
        return At(point.X,point.Y);
    }
    private async Task MoveAsync((int X,int Y) p,int buttons=0){Send(0x200,buttons,At(p));await Settle(20);}
    private async Task ClickAsync((int X,int Y) p){await MoveAsync(p);Send(0x201,LeftButton,At(p));Send(0x202,0,At(p));await Settle(100);}
    private async Task RightClickAsync((int X,int Y) p){await MoveAsync(p);Send(0x204,RightButton,At(p));Send(0x205,0,At(p));await Settle(100);}
    /// <summary>A drag with one button: pressed at <paramref name="from"/>, four moves, released at <paramref name="from"/> plus (dx, dy).</summary>
    private async Task DragAsync(uint down,uint up,int held,(int X,int Y) from,int dx,int dy)
    {
        await MoveAsync(from);
        Send(down,held,At(from));
        for(int step=1;step<=4;step++)Send(0x200,held,At(from.X+dx*step/4,from.Y+dy*step/4));
        Send(up,0,At(from.X+dx,from.Y+dy));
        await Settle(200);
    }
    private async Task KeyAsync(int key){Send(0x100,key,1);Send(0x101,key,unchecked((nint)0xC0000001L));await Settle(100);}
    /// <summary>
    /// A key with Alt held, as Windows sends it to the view: a system key, while the thread's key state says Alt is down (the view reads the
    /// modifiers from the key state). The state is the self-check thread's own and is put back at once; no input reaches any desktop.
    /// </summary>
    private async Task AltKeyAsync(int key)
    {
        ReleaseKeys();
        var released=Native.KeyboardState();
        var held=(byte[])released.Clone();held[0x12]|=0x80;held[0xA4]|=0x80;
        Native.SetKeyboardState(held);
        try{Native.SendMessageW(Handle,0x104,key,0x20000001);Native.SendMessageW(Handle,0x105,key,unchecked((nint)0xE0000001L));}
        finally{Native.SetKeyboardState(released);}
        await Settle(100);
    }
    private bool MenuOpen=>pane.IsReviewMenuOpen();
    private int[] Shot(string name)
    {
        var path=Path.Combine(folder,name+".bmp");
        Viewport.SaveScreenshot(path);
        return SelfCheckPicture.ReadBmp(path).Pixels;
    }
    private static int Different(int[] a,int[] b)=>a.Length!=b.Length?Math.Max(a.Length,b.Length):a.Zip(b).Count(p=>p.First!=p.Second);
    private static Vector3d LineOfSight(CadCamera camera)=>(camera.Eye-camera.Target).Normalized();
    private string Selected=>string.Join(", ",document.Selection.Items.Select(i=>document.Session.Snapshot.Bodies.TryGetValue(i.BodyId,out var b)?b.Name:i.BodyId.ToString()));
    private async Task SelectBoxAsync()
    {
        await ClickAsync(OnBox(false));
        await Until(()=>document.Selection.Items.Length==1&&document.Selection.Items[0].BodyId==Body.Id,()=>"A click on the box did not select it: "+Selected);
        await Settle(150);
    }
    /// <summary>
    /// A point of the view on the box, near the middle of its picture, with the box under it and around it; clear of the move gizmo when
    /// asked (a press there would grab the gizmo).
    /// </summary>
    private (int X,int Y) OnBox(bool clearOfGizmo)
    {
        var viewport=Viewport;var body=Body.Id;var (w,h)=Size();
        var bounds=SceneEnvelope.Measure(document.Scene.Items)??throw new InvalidOperationException("The scene has no bounds.");
        var middle=viewport.WorldToScreen((bounds.Min+bounds.Max)*0.5);
        bool On(int x,int y)=>x>8&&y>8&&x<w-8&&y<h-8&&viewport.BodiesAt(x,y).Any(i=>i.BodyId==body)&&(!clearOfGizmo||viewport.HitTransformGizmo(x,y) is null);
        for(int radius=0;radius<=240;radius+=4)
            for(int angle=0;angle<360;angle+=radius==0?360:12)
            {
                int x=middle.X+(int)Math.Round(radius*Math.Cos(angle*Math.PI/180)),y=middle.Y+(int)Math.Round(radius*Math.Sin(angle*Math.PI/180));
                if(On(x,y)&&On(x-4,y)&&On(x+4,y)&&On(x,y-4)&&On(x,y+4))return (x,y);
            }
        throw new InvalidOperationException("No point of the view shows the box"+(clearOfGizmo?" clear of the gizmo.":"."));
    }
    /// <summary>A point of the view beside the model: no body and no gizmo under it.</summary>
    private (int X,int Y) Beside()
    {
        var viewport=Viewport;var (w,h)=Size();
        foreach(var p in new[]{(12,h/2),(w/2,12),(12,12),(w/2,h-12),(12,h-12)})
            if(viewport.BodiesAt(p.Item1,p.Item2).Count==0&&viewport.HitTransformGizmo(p.Item1,p.Item2) is null)return p;
        throw new InvalidOperationException("No point beside the model was found.");
    }
    private (int X,int Y) Middle(){var (w,h)=Size();return (w/2,h/2);}

    // ---- The steps ----

    /// <summary>A click on the box selects it, the gizmo comes with it and the picture changes (ViewportWindowTests).</summary>
    public async Task<string> ClickSelectsAsync()
    {
        await ResetAsync();
        var at=OnBox(false);var before=Shot("select-before");
        await ClickAsync(at);
        await Until(()=>document.Selection.Items.Length==1,()=>"Nothing was selected.");
        if(document.Selection.Items[0].BodyId!=Body.Id)throw new InvalidOperationException("Something else was selected: "+Selected);
        await Settle(150);
        if(Viewport.OccurrenceGizmoState is null)throw new InvalidOperationException("The selected box has no move gizmo.");
        int changed=Different(before,Shot("select-after"));
        if(changed<100)throw new InvalidOperationException($"The selection changed {changed} pixels of the picture.");
        return $"click at {at.X},{at.Y} selected {Selected}; the move gizmo shows; {changed} pixels changed";
    }
    /// <summary>A click beside the model clears the selection and the gizmo goes.</summary>
    public async Task<string> ClickBesideClearsAsync()
    {
        await ResetAsync();await SelectBoxAsync();
        var before=Shot("clear-before");var beside=Beside();
        await ClickAsync(beside);
        await Until(()=>document.Selection.Items.IsEmpty,()=>"The click beside the model left selected: "+Selected);
        await Settle(150);
        if(Viewport.OccurrenceGizmoState is not null)throw new InvalidOperationException("The gizmo stayed without a selection.");
        int changed=Different(before,Shot("clear-after"));
        if(changed<100)throw new InvalidOperationException($"Clearing the selection changed {changed} pixels.");
        return $"click at {beside.X},{beside.Y} cleared the selection; the gizmo went; {changed} pixels changed";
    }
    /// <summary>A drag of the right button turns the view (the program's own navigation style), and opens no menu (NavigationWindowTests).</summary>
    public async Task<string> RightDragOrbitsAsync()
    {
        await ResetAsync();
        var camera=Viewport.CaptureCamera();var before=Shot("orbit-before");
        await DragAsync(0x204,0x205,RightButton,Middle(),60,-40);
        await Settle(200);
        var after=Viewport.CaptureCamera();double turned=(LineOfSight(after)-LineOfSight(camera)).Length;
        if(turned<1e-3)throw new InvalidOperationException($"The right drag did not turn the view ({turned:G3}).");
        if(MenuOpen)throw new InvalidOperationException("A drag of the right button opened the menu.");
        if(!document.Selection.Items.IsEmpty)throw new InvalidOperationException("The drag selected "+Selected);
        var picture=Shot("orbit-after");int changed=Different(before,picture);
        if(changed<picture.Length/100)throw new InvalidOperationException($"Turning changed {changed} of {picture.Length} pixels.");
        return $"line of sight turned by {turned:0.###}; no menu; {changed} pixels changed";
    }
    /// <summary>A drag of the middle button moves the view without turning it.</summary>
    public async Task<string> MiddleDragPansAsync()
    {
        await ResetAsync();
        var camera=Viewport.CaptureCamera();var before=Shot("pan-before");
        await DragAsync(0x207,0x208,MiddleButton,Middle(),60,30);
        var after=Viewport.CaptureCamera();
        double moved=(after.Target-camera.Target).Length,turned=(LineOfSight(after)-LineOfSight(camera)).Length;
        if(moved<1e-6)throw new InvalidOperationException("The middle drag did not move the view.");
        if(turned>1e-6)throw new InvalidOperationException($"The middle drag turned the view ({turned:G3}).");
        var picture=Shot("pan-after");int changed=Different(before,picture);
        if(changed<picture.Length/100)throw new InvalidOperationException($"Panning changed {changed} of {picture.Length} pixels.");
        return $"target moved {moved:0.###} mm, line of sight kept; {changed} pixels changed";
    }
    /// <summary>The wheel zooms about the pointer.</summary>
    public async Task<string> WheelZoomsAsync()
    {
        await ResetAsync();
        double scale=Viewport.CaptureCamera().Scale;var before=Shot("zoom-before");
        Send(0x20A,120<<16,ScreenAt(Middle()));await StillAsync();
        double zoomed=Viewport.CaptureCamera().Scale;
        if(Math.Abs(zoomed-scale)<scale*0.01)throw new InvalidOperationException($"The wheel did not zoom ({scale:G6} to {zoomed:G6}).");
        var picture=Shot("zoom-after");int changed=Different(before,picture);
        if(changed<picture.Length/100)throw new InvalidOperationException($"Zooming changed {changed} of {picture.Length} pixels.");
        return $"one notch: scale {scale:G4} to {zoomed:G4}; {changed} pixels changed";
    }
    /// <summary>
    /// A double click on the box opens the feature that made it: the document edits it and the view shows its size handles; Esc closes it
    /// and clears the selection.
    /// </summary>
    public async Task<string> DoubleClickEditsAsync()
    {
        await ResetAsync();await SelectBoxAsync();
        var feature=Body.Producer??throw new InvalidOperationException("The box has no feature.");
        // On the box, clear of the gizmo the selection brought: a press on the gizmo would drag it.
        var at=OnBox(true);var before=Shot("edit-before");
        await MoveAsync(at);
        Send(0x201,LeftButton,At(at));Send(0x202,0,At(at));Send(0x203,LeftButton,At(at));Send(0x202,0,At(at));
        await Until(()=>document.EditingFeature==feature,()=>$"The double click did not open the box's feature (editing {document.EditingFeature}, mode {document.ModelingMode}, status {document.ToolStatus}).");
        await Settle(250);
        int handles=Viewport.SolidHandleScreenRadii.Count;
        if(handles==0)throw new InvalidOperationException("The opened feature shows no size handles in the view.");
        int changed=Different(before,Shot("edit-after"));
        var mode=document.ModelingMode;
        await KeyAsync(0x1B);
        await Until(()=>document.EditingFeature is null&&document.Selection.Items.IsEmpty,()=>$"Esc left the feature open ({document.EditingFeature}) or the selection ({Selected}).");
        return $"double click at {at.X},{at.Y} opened {document.Session.Snapshot.Features[feature].Name} ({mode}), {handles} size handles, {changed} pixels changed; Esc closed it";
    }
    /// <summary>The rows of the view's menu that are shown, top to bottom, by their tags; "-" for a separator.</summary>
    private string[] Rows()=>[..pane.ReviewMenu.Items.OfType<Control>().Where(c=>c.IsVisible).Select(c=>c is MenuItem {Tag:string tag}?tag:"-")];
    /// <summary>
    /// The right button on a body that is not selected selects it and opens the menu with the rows of one selected body (ViewMenuWindowTests).
    /// </summary>
    public async Task<string> RightClickMenuAsync()
    {
        await ResetAsync();
        var at=OnBox(false);
        await RightClickAsync(at);
        await Until(()=>MenuOpen,()=>"The right click did not open the menu.");
        await Settle(200);
        if(document.Selection.Items.Length!=1||document.Selection.Items[0].BodyId!=Body.Id)throw new InvalidOperationException("The right click on the box did not select it: "+Selected);
        var rows=Rows();
        string shown=string.Join(" ",rows);
        void Expect(bool condition,string what){if(!condition)throw new InvalidOperationException(what+" Rows: "+shown);}
        Expect(rows.Take(6).SequenceEqual(["EditFeature","-","Selected:Hide","Selected:Isolate","Selected:SeeThrough","-"]),"The menu does not start with the feature and the selection's rows.");
        foreach(var row in new[]{"KeyedMove","KeyedTurn","DuplicateBodies","BodyEdit","DeleteSelection","Fit","AlignView"})Expect(rows.Contains(row),$"{row} is not shown for one selected body.");
        foreach(var row in new[]{"Boolean","SelectOther","Scene:HideAll","Scene:ShowAll","Scene:Invert","Scene:ClearSeeThrough"})Expect(!rows.Contains(row),$"{row} is shown for one selected body.");
        Expect(rows.SkipWhile(r=>r!="Fit").Take(2).SequenceEqual(["Fit","AlignView"]),"Fit and Look at a face are not together.");
        Expect(rows[0]!="-"&&rows[^1]!="-"&&!rows.Zip(rows.Skip(1)).Any(p=>p.First=="-"&&p.Second=="-"),"A separator stands at an end or after another.");
        int expected=Viewport.CanScaleOccurrence?12:11;
        Expect(rows.Count(r=>r is not ("-" or "SelectionBack" or "SelectionForward"))==expected,$"Not {expected} rows.");
        var tools=pane.ReviewMenu.Items.OfType<MenuItem>().Single(m=>m.Tag is "BodyEdit");
        Expect(tools.Items.OfType<MenuItem>().Count()==6,"The body tools are not six.");
        pane.ReviewMenu.Close();
        return $"right click at {at.X},{at.Y} selected {Selected} and opened: {shown}";
    }
    /// <summary>
    /// While the view's menu is open a button pressed in the view only closes it, as in the WPF interface, where the menu holds the mouse
    /// (2026-12-08): the left click neither selects nor clears, the right press opens no menu again, a middle drag does not pan. Then the view
    /// has the mouse again.
    /// </summary>
    public async Task<string> MenuTakesTheClickAsync()
    {
        await ResetAsync();
        var beside=Beside();var on=OnBox(false);
        async Task OpenMenu()
        {
            await RightClickAsync(beside);
            await Until(()=>MenuOpen,()=>"The right click beside the model did not open the menu.");
            await Settle(150);
        }
        // Nothing selected, the menu open beside the model: a click on the box only closes the menu.
        await OpenMenu();
        if(!document.Selection.Items.IsEmpty)throw new InvalidOperationException("The right click beside the model selected "+Selected);
        await ClickAsync(on);await Settle(150);
        if(MenuOpen)throw new InvalidOperationException("The click in the view did not close the menu.");
        if(!document.Selection.Items.IsEmpty)throw new InvalidOperationException("The click that closed the menu reached the view and selected "+Selected);
        if(Viewport.HasPointerCapture)throw new InvalidOperationException("The view holds a button of the click that closed the menu.");
        // The menu closed, the same click selects.
        await ClickAsync(on);
        await Until(()=>document.Selection.Items.Length==1,()=>"The click after the menu had closed did not select the box.");
        await Settle(150);
        // The box selected, the menu open again: the right button pressed in the view closes it and opens no other; the selection stays.
        await OpenMenu();
        await RightClickAsync(beside);await Settle(300);
        if(MenuOpen)throw new InvalidOperationException("The right click that closed the menu opened it again.");
        if(document.Selection.Items.Length!=1)throw new InvalidOperationException("The right click that closed the menu changed the selection: "+Selected);
        // A middle drag begun while the menu is open: the press closes it, the drag is not the view's.
        await OpenMenu();
        var camera=Viewport.CaptureCamera();
        await DragAsync(0x207,0x208,MiddleButton,Middle(),60,30);
        if(MenuOpen)throw new InvalidOperationException("The middle press did not close the menu.");
        if((Viewport.CaptureCamera().Target-camera.Target).Length>1e-9)throw new InvalidOperationException("The middle drag that closed the menu moved the view.");
        // The view has the mouse again: a click beside the model clears the selection.
        await ClickAsync(beside);
        await Until(()=>document.Selection.Items.IsEmpty,()=>"After the menu a click beside the model did not clear the selection.");
        return "left click: menu closed, nothing selected; next click selected; right press: menu closed, not reopened, selection kept; middle drag: menu closed, view not moved; then a click cleared the selection";
    }
    /// <summary>F fits everything after a zoom, and so does a double click of the middle button (NavigationWindowTests).</summary>
    public async Task<string> FitKeysAsync()
    {
        await ResetAsync();
        double fitted=Viewport.CaptureCamera().Scale;var middle=Middle();
        async Task<double> ZoomInAsync()
        {
            Send(0x20A,240<<16,ScreenAt(middle));await StillAsync();
            double zoomed=Viewport.CaptureCamera().Scale;
            if(Math.Abs(zoomed-fitted)<fitted*0.05)throw new InvalidOperationException("The wheel did not zoom in.");
            return zoomed;
        }
        double zoomed=await ZoomInAsync();var before=Shot("fit-zoomed");
        await KeyAsync(0x46);await StillAsync();
        double afterKey=Viewport.CaptureCamera().Scale;
        if(Math.Abs(afterKey-fitted)>fitted*1e-3)throw new InvalidOperationException($"F did not fit: scale {afterKey:G6}, fitted {fitted:G6}.");
        int changed=Different(before,Shot("fit-after"));
        await ZoomInAsync();
        Send(0x207,MiddleButton,At(middle));Send(0x208,0,At(middle));Send(0x209,MiddleButton,At(middle));Send(0x208,0,At(middle));
        await StillAsync();
        double afterDouble=Viewport.CaptureCamera().Scale;
        if(Math.Abs(afterDouble-fitted)>fitted*1e-3)throw new InvalidOperationException($"The middle double click did not fit: scale {afterDouble:G6}, fitted {fitted:G6}.");
        return $"zoomed to scale {zoomed:G4}; F fitted back to {afterKey:G4} ({changed} pixels changed); the middle double click fitted back to {afterDouble:G4}";
    }
    /// <summary>H hides the selected box, Alt+H shows everything again (NavigationWindowTests).</summary>
    public async Task<string> HideShowKeysAsync()
    {
        await ResetAsync();await SelectBoxAsync();
        var before=Shot("hide-before");
        await KeyAsync(0x48);
        await Until(()=>Viewport.VisibleBodyCount==0,()=>"H did not hide the selected box.");
        await Settle(150);
        int changed=Different(before,Shot("hide-after"));
        if(changed<100)throw new InvalidOperationException($"Hiding the box changed {changed} pixels.");
        await AltKeyAsync(0x48);
        await Until(()=>Viewport.VisibleBodyCount==1,()=>"Alt+H did not show the box again.");
        return $"H hid the box ({changed} pixels changed); Alt+H showed it again";
    }
    /// <summary>
    /// Delete is refused while something names a face of the box, and the document stays as it was; with nothing naming it the box goes.
    /// Undo brings it back.
    /// </summary>
    public async Task<string> DeleteKeyAsync()
    {
        await ResetAsync();
        var feature=Body.Producer??throw new InvalidOperationException("The box has no feature.");
        var face=TopologyReference.Box(document.Session.Snapshot,feature,BoxBoundary.ZMax);
        await document.Session.ExecuteAsync(new EditDocumentCommand("Reference",s=>s with{TopologyReferences=s.TopologyReferences.Add(face.Id,face)}));
        await Settle(200);
        await SelectBoxAsync();
        var before=document.Session.Snapshot;var status=document.ToolStatus;
        await KeyAsync(0x2E);
        await Until(()=>!document.IsWorking&&document.ToolStatus!=status,()=>"Delete of the referenced box said nothing.");
        await Settle(200);
        if(!ReferenceEquals(before,document.Session.Snapshot))throw new InvalidOperationException("The refused deletion changed the document.");
        if(Viewport.VisibleBodyCount!=1)throw new InvalidOperationException("The refused deletion took the box out of the view.");
        string refusal=document.ToolStatus;
        await document.Session.ExecuteAsync(new EditDocumentCommand("Reference",s=>s with{TopologyReferences=s.TopologyReferences.Remove(face.Id)}));
        await Settle(200);
        if(document.Selection.Items.IsEmpty)await SelectBoxAsync();
        await KeyAsync(0x2E);
        await Until(()=>document.Session.Snapshot.Bodies.Count==0&&Viewport.VisibleBodyCount==0,()=>"Delete did not take the box away: "+document.ToolStatus);
        await document.Session.UndoAsync();
        await Until(()=>document.Session.Snapshot.Bodies.Count==1&&Viewport.VisibleBodyCount==1,()=>"Undo did not bring the box back.");
        return $"refused while referenced: \"{refusal}\"; deleted when nothing named it; back with Undo";
    }
    private RigidTransform3d Placement()
    {
        var snapshot=document.Session.Snapshot;
        return PrimitiveRecipes.Placement(snapshot.Features[snapshot.Bodies[Body.Id].Producer!.Value].Recipe);
    }
    /// <summary>G, X, 12.5 and Enter move the selected box 12.5 mm along X; it stays selected (KeyedTransformWindowTests).</summary>
    public async Task<string> KeyedMoveAsync()
    {
        await ResetAsync();await SelectBoxAsync();
        await Until(()=>Viewport.CanKeyTransform,()=>"The selected box has no gizmo to move it with the keys.");
        var item=document.Scene.Items.Single();
        var start=Placement();var shown=Viewport.DisplayedPlacement(item.Path,item.BodyId)??throw new InvalidOperationException("The box's placement is not shown.");
        var state=document.Session.Snapshot.StateId;var before=Shot("keyed-before");
        await KeyAsync(0x47);
        if(pane.KeyedTransform?.Kind!=KeyedTransformKind.Move||!document.IsKeyedTransform||!Viewport.IsKeyedTransform)throw new InvalidOperationException("G did not start a keyed move: "+main.StatusText);
        foreach(var key in new[]{0x58,0x31,0x32,0xBE,0x35})await KeyAsync(key);
        if(Viewport.KeyedTransformAxis!=0||Math.Abs(Viewport.KeyedTransformValue-12.5)>1e-9)
            throw new InvalidOperationException($"X 12.5 gave axis {Viewport.KeyedTransformAxis}, amount {Viewport.KeyedTransformValue:G9}: {main.StatusText}");
        var moving=Viewport.DisplayedPlacement(item.Path,item.BodyId)!;
        if(Math.Abs(moving[3]-(shown[3]+12.5))>1e-6)throw new InvalidOperationException($"The box is not shown 12.5 mm along X ({moving[3]-shown[3]:G6}).");
        string typed=main.StatusText;
        await KeyAsync(0x0D);
        await Until(()=>document.Session.Snapshot.StateId!=state&&!document.IsWorking,()=>"The document did not take the move: "+main.StatusText);
        await Settle(300);
        if(pane.KeyedTransform is not null||document.IsKeyedTransform||Viewport.IsKeyedTransform)throw new InvalidOperationException("The keyed move did not end with Enter.");
        var moved=Placement();
        var delta=moved.Translation-start.Translation;
        if(Math.Abs(delta.X-12.5)>1e-9||Math.Abs(delta.Y)>1e-9||Math.Abs(delta.Z)>1e-9)throw new InvalidOperationException($"The box moved by {delta}, not 12.5 mm along X.");
        if(document.Selection.Items.Length!=1||document.Selection.Items[0].BodyId!=Body.Id)throw new InvalidOperationException("The moved box is not selected any more: "+Selected);
        if(Viewport.OccurrenceGizmoState is null)throw new InvalidOperationException("The moved box has no gizmo.");
        int changed=Different(before,Shot("keyed-after"));
        return $"G X 1 2 . 5 Enter: \"{typed}\"; the box moved {delta.X:0.###} mm along X, stays selected with its gizmo; {changed} pixels changed";
    }

    private static partial class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct Rect {public int Left,Top,Right,Bottom;}
        [StructLayout(LayoutKind.Sequential)] public struct Point {public int X,Y;}
        [LibraryImport("user32.dll")] public static partial nint SendMessageW(nint window,uint message,nint w,nint l);
        [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)] public static partial bool GetClientRect(nint window,out Rect rect);
        [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)] public static partial bool ClientToScreen(nint window,ref Point point);
        [LibraryImport("user32.dll",EntryPoint="GetKeyboardState")][return:MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool GetKeyboardStateCore(byte* state);
        [LibraryImport("user32.dll",EntryPoint="SetKeyboardState")][return:MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool SetKeyboardStateCore(byte* state);
        /// <summary>The key state of the calling thread.</summary>
        public static unsafe byte[] KeyboardState()
        {
            var state=new byte[256];
            fixed(byte* p=state)if(!GetKeyboardStateCore(p))throw new InvalidOperationException("The thread's key state could not be read.");
            return state;
        }
        public static unsafe void SetKeyboardState(byte[] state)
        {
            fixed(byte* p=state)if(!SetKeyboardStateCore(p))throw new InvalidOperationException("The thread's key state could not be set.");
        }
    }
}

/// <summary>The pictures the self-check reads back: the native viewer's 24- or 32-bit BMP, as RGB values row by row from the top.</summary>
internal static class SelfCheckPicture
{
    public static (int Width,int Height,int[] Pixels) ReadBmp(string path)
    {
        var data=File.ReadAllBytes(path);
        int offset=BitConverter.ToInt32(data,10),width=BitConverter.ToInt32(data,18),height=BitConverter.ToInt32(data,22),bits=BitConverter.ToInt16(data,28);
        bool bottomUp=height>0;height=Math.Abs(height);int bytes=bits/8,stride=(width*bytes+3)&~3;
        var pixels=new int[width*height];
        for(int y=0;y<height;y++)
        {
            int row=offset+(bottomUp?height-1-y:y)*stride;
            for(int x=0;x<width;x++){int p=row+x*bytes;pixels[y*width+x]=data[p+2]<<16|data[p+1]<<8|data[p];}
        }
        return (width,height,pixels);
    }
}
