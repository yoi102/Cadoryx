using System.Windows;
using System.Windows.Controls;
using Cadoryx.wpf.Views;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Controls;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, fifth batch (after Blender's viewport shading and the lights of ODA Viewer): the key light of the 3D view comes
/// with the eye or from a fixed side, a fixed light casts shadows, and a ground under the model takes them.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static double Brightness((int Width,int Height,int[] Pixels) picture,(int X,int Y) at,int reach=3)=>
        Around(picture,at,reach).Average(pixel=>{var (r,g,b)=Rgb(pixel);return (r+g+b)/3.0;});

    [ViewportFact]
    public Task AFixedLightCastsTheModelsShadowOnTheGroundUnderIt()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Effects"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;var (w,h)=Size(host);
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            Assert.Equal(default,viewport.VisualEffects);Assert.Null(viewport.GroundShown);Assert.False(viewport.CastsShadows);
            var fitted=viewport.CaptureCamera();

            // The ground: a rectangle just under the 40×30×20 block, centred under it, wide enough for its shadows.
            viewport.SetVisualEffects(new(CadLighting.Headlight,false,true));
            var ground=viewport.GroundShown!.Value;
            Assert.Equal(20,ground.Center.X,6);Assert.Equal(15,ground.Center.Y,6);Assert.InRange(ground.Center.Z,-0.5,-0.005);
            Assert.Equal(50,ground.HalfX,6);Assert.Equal(45,ground.HalfY,6);
            // Fitting all fits the model, not the ground; the ground is there again afterwards.
            viewport.FitAll();await HiddenDesktop.Settle(30);
            Assert.Equal(fitted.Scale,viewport.CaptureCamera().Scale,6);Assert.Equal(ground,viewport.GroundShown);

            // Farther away, so that the ground beside the block is in the picture. S lies in the block's shadow when the light
            // comes from the left front (it shines towards +X, +Y and down); L lies in the light.
            viewport.RestoreCamera(fitted with{Scale=fitted.Scale*2.2});
            var s=viewport.WorldToScreen(new(46,18,ground.Center.Z));var l=viewport.WorldToScreen(new(46,-12,ground.Center.Z));
            Assert.True(s.X>8&&s.X<w-8&&s.Y>8&&s.Y<h-8&&l.X>8&&l.X<w-8&&l.Y>8&&l.Y<h-8,$"The ground points are at {s} and {l} of {w}×{h}.");
            viewport.PointerMoved(3,3,0,0);
            // Neither point is the block, and the ground is never picked.
            Assert.Empty(viewport.BodiesAt(s.X,s.Y));Assert.Empty(viewport.BodiesAt(l.X,l.Y));
            int selections=0;viewport.SelectionChanged+=(_,items)=>selections+=items.Count;
            viewport.PointerPressed(0,l.X,l.Y,0);viewport.PointerReleased(0,l.X,l.Y,0);Assert.Equal(0,selections);
            viewport.PointerMoved(3,3,0,0);

            viewport.SetVisualEffects(default);await HiddenDesktop.Settle(30);
            Assert.Null(viewport.GroundShown);var plain=Picture(host);
            viewport.SetVisualEffects(new(CadLighting.Headlight,false,true));await HiddenDesktop.Settle(30);
            var floor=Picture(host);
            // The ground is in the picture where the background was.
            Assert.True(Math.Abs(Brightness(floor,s)-Brightness(plain,s))>8&&Math.Abs(Brightness(floor,l)-Brightness(plain,l))>8,
                $"The ground at S is {Brightness(floor,s):0.#} (without it {Brightness(plain,s):0.#}), at L {Brightness(floor,l):0.#} (without it {Brightness(plain,l):0.#}).");

            // A light from the left front without shadows: both points are lit alike.
            viewport.SetVisualEffects(new(CadLighting.SunLeft,false,true));await HiddenDesktop.Settle(30);
            Assert.False(viewport.CastsShadows);
            var sunny=Picture(host);
            Assert.True(Math.Abs(Brightness(sunny,s)-Brightness(sunny,l))<10,$"Without shadows S is {Brightness(sunny,s):0.#} and L {Brightness(sunny,l):0.#}.");
            // With shadows: S is darker than L, and L is as it was.
            viewport.SetVisualEffects(new(CadLighting.SunLeft,true,true));await HiddenDesktop.Settle(30);
            Assert.True(viewport.CastsShadows);
            var shadowed=Picture(host);
            Assert.True(Brightness(shadowed,l)-Brightness(shadowed,s)>12,$"With shadows S is {Brightness(shadowed,s):0.#} and L {Brightness(shadowed,l):0.#}.");
            Assert.True(Math.Abs(Brightness(shadowed,l)-Brightness(sunny,l))<6,$"L is {Brightness(shadowed,l):0.#} with shadows and {Brightness(sunny,l):0.#} without.");
            // From the right front the shadow falls to the other side: S is in the light.
            viewport.SetVisualEffects(new(CadLighting.SunRight,true,true));await HiddenDesktop.Settle(30);
            var other=Picture(host);
            Assert.True(Brightness(other,s)-Brightness(shadowed,s)>12,$"S is {Brightness(other,s):0.#} with the light from the right and {Brightness(shadowed,s):0.#} in the shadow.");
            // A light that comes with the eye casts none, whatever is asked.
            viewport.SetVisualEffects(new(CadLighting.Headlight,true,true));await HiddenDesktop.Settle(30);
            Assert.False(viewport.CastsShadows);
            var headlight=Picture(host);
            Assert.True(Math.Abs(Brightness(headlight,s)-Brightness(headlight,l))<10,$"With the headlight S is {Brightness(headlight,s):0.#} and L {Brightness(headlight,l):0.#}.");
            Assert.Equal(0,Different(floor.Pixels,headlight.Pixels));

            // The ground belongs to the shaded display, and to what is shown.
            viewport.SetVisualEffects(new(CadLighting.SunLeft,true,true));
            foreach(var mode in new[]{CadDisplayMode.Wireframe,CadDisplayMode.HiddenLine,CadDisplayMode.XRay})
            {viewport.SetDisplayMode(mode);Assert.Null(viewport.GroundShown);}
            viewport.SetDisplayMode(CadDisplayMode.Shaded);Assert.Equal(ground,viewport.GroundShown);
            viewport.SetScene(scene with{Items=[]});Assert.Null(viewport.GroundShown);
            viewport.SetScene(scene);Assert.Equal(ground,viewport.GroundShown);
            Assert.Throws<ArgumentOutOfRangeException>(()=>viewport.SetVisualEffects(new((CadLighting)9,false,false)));

            // Everything off again: the picture is the plain one.
            viewport.SetVisualEffects(default);viewport.RestoreCamera(fitted with{Scale=fitted.Scale*2.2});viewport.PointerMoved(3,3,0,0);await HiddenDesktop.Settle(30);
            Assert.Equal(0,Different(plain.Pixels,Picture(host).Pixels));
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>In the main window: the saved effects are those of the view from the start, the ribbon's menu changes them in every view, and each change is saved.</summary>
    [ViewportFact]
    public Task TheEffectsMenuOfTheRibbonChangesEveryViewAndIsSaved()=>InMainWindow(settings=>
    {settings.General.CultureLcid=2052;settings.Viewport.Lighting=CadoryxLighting.SunRight;settings.Viewport.ShowShadows=true;settings.Viewport.ShowGround=true;},
    async (window,main,provider)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var store=(IApplicationSettingsStore)provider.GetService(typeof(IApplicationSettingsStore))!;
        // What was saved is what the view shows; the ground lies under the box the tool made.
        Assert.Equal(new CadVisualEffects(CadLighting.SunRight,true,true),viewport.VisualEffects);Assert.True(viewport.CastsShadows);
        var bounds=SceneEnvelope.Measure(document.Scene.Items)!.Value;var ground=viewport.GroundShown!.Value;
        Assert.Equal((bounds.Min.X+bounds.Max.X)/2,ground.Center.X,6);Assert.Equal((bounds.Min.Y+bounds.Max.Y)/2,ground.Center.Y,6);
        Assert.True(ground.Center.Z<bounds.Min.Z&&ground.Center.Z>bounds.Min.Z-0.5&&ground.HalfX>(bounds.Max.X-bounds.Min.X)/2+15);

        // The menu of the display group shows the state.
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ViewTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var button=Tree(ribbon).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="VisualEffectsMenuButton");
        Assert.True(button.IsEnabled);
        var menu=button.ContextMenu!;menu.DataContext=main;await HiddenDesktop.Settle(30);
        var entries=menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(new object[]{"阴影","地面","光随视线","左前上方的光","右前上方的光","正上方的光","选择的包围盒"},entries.Select(e=>e.Header));
        bool[] Checked()=>entries.Take(6).Select(e=>e.IsChecked).ToArray();
        Assert.Equal(new[]{true,true,false,false,true,false},Checked());
        async Task Choose(int index){Assert.True(entries[index].Command.CanExecute(entries[index].CommandParameter));entries[index].Command.Execute(entries[index].CommandParameter);await HiddenDesktop.Settle(120);}

        // The light with the view: the shadows go off, in the view, in the menu and in the saved settings.
        await Choose(2);
        Assert.Equal(new CadVisualEffects(CadLighting.Headlight,false,true),viewport.VisualEffects);Assert.False(viewport.CastsShadows);
        Assert.Equal(new[]{false,true,true,false,false,false},Checked());
        Assert.Equal("光照：光随视线；阴影已关闭（这种光照不出可见的阴影）。",main.StatusText);
        var saved=store.Load();
        Assert.Equal(CadoryxLighting.Headlight,saved.Viewport.Lighting);Assert.False(saved.Viewport.ShowShadows);Assert.True(saved.Viewport.ShowGround);
        // Shadows on again: the light moves to the left front.
        await Choose(0);
        Assert.Equal(new CadVisualEffects(CadLighting.SunLeft,true,true),viewport.VisualEffects);Assert.True(viewport.CastsShadows);
        Assert.Equal(new[]{true,true,false,true,false,false},Checked());
        Assert.Equal("已打开阴影；光照改为左前上方（随视线的光照不出可见的阴影）。",main.StatusText);
        // The choice clicked again stays the choice.
        await Choose(3);Assert.Equal(new[]{true,true,false,true,false,false},Checked());

        // The second view of a split view shows the same, also after a change.
        document.Review.SplitView=true;
        await Until(()=>Tree(window).OfType<OcctViewportHost>().Count(h=>h.Viewport is not null)==2,()=>"The second view did not come.");await HiddenDesktop.Settle(300);
        var views=Tree(window).OfType<OcctViewportHost>().Select(h=>h.Viewport!).ToList();
        Assert.All(views,v=>{Assert.Equal(new CadVisualEffects(CadLighting.SunLeft,true,true),v.VisualEffects);Assert.NotNull(v.GroundShown);});
        await Choose(5);
        Assert.All(views,v=>Assert.Equal(new CadVisualEffects(CadLighting.SunTop,true,true),v.VisualEffects));
        document.Review.SplitView=false;await HiddenDesktop.Settle(300);
        viewport=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible&&h.Viewport is not null).Viewport!;

        // The ground belongs to the shaded display, and comes back with it.
        main.SetDisplayCommand.Execute("HiddenLine");await HiddenDesktop.Settle(120);Assert.Null(viewport.GroundShown);
        main.SetDisplayCommand.Execute("Shaded");await HiddenDesktop.Settle(120);Assert.NotNull(viewport.GroundShown);
        // The ground off, the shadows off.
        await Choose(1);Assert.Null(viewport.GroundShown);Assert.Equal("已隐藏地面。",main.StatusText);
        await Choose(0);Assert.Equal(new CadVisualEffects(CadLighting.SunTop,false,false),viewport.VisualEffects);Assert.Equal("已关闭阴影。",main.StatusText);
        Assert.Equal(new[]{false,false,false,false,false,true},Checked());
        saved=store.Load();
        Assert.Equal(CadoryxLighting.SunTop,saved.Viewport.Lighting);Assert.False(saved.Viewport.ShowShadows);Assert.False(saved.Viewport.ShowGround);
    });
}
