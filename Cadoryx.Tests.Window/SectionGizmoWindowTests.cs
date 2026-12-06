using System.Windows;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.wpf.Controls;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04 (user: "剖面图的能不能添加xyz的破面的？选中后有可以旋转和平移的gizmo的，剖面可以设置的"): the chosen section plane carries a gizmo
/// whose arrow and ball move it along its normal and whose two arcs turn it; a press on another plane's sheet chooses that plane; the cut
/// faces are filled with one translucent color and an optional pattern in its own color. The mouse is window messages to the viewport.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static async Task Drag(OcctViewportHost host,(int X,int Y) from,(int X,int Y) to)
    {
        await Move(host,from.X,from.Y);SendMessageW(host.Handle,0x201,1,At(from.X,from.Y));await HiddenDesktop.Settle(20);
        for(int step=1;step<=5;step++)
        {int x=from.X+(to.X-from.X)*step/5,y=from.Y+(to.Y-from.Y)*step/5;SendMessageW(host.Handle,0x200,1,At(x,y));await HiddenDesktop.Settle(10);}
        SendMessageW(host.Handle,0x202,0,At(to.X,to.Y));await HiddenDesktop.Settle(50);
    }

    /// <summary>A screen point near the gizmo's center that grabs <paramref name="part"/>, preferring the point farthest out.</summary>
    private static (int X,int Y) SectionGizmoPoint(OcctViewport viewport,TransformGizmoPart part)
    {
        var center=viewport.WorldToScreen(viewport.SectionGizmoCenter!.Value);(int X,int Y)? best=null;double farthest=-1;
        for(int dx=-170;dx<=170;dx+=2)
            for(int dy=-170;dy<=170;dy+=2)
                if(viewport.HitSectionGizmo(center.X+dx,center.Y+dy)==part&&dx*dx+dy*dy>farthest&&
                    (part.IsFree||dx*dx+dy*dy<=120*120))
                {farthest=dx*dx+dy*dy;best=(center.X+dx,center.Y+dy);}
        Assert.True(best.HasValue,$"No point of the section gizmo grabs {part}.");
        return part.IsFree?center:best.Value;
    }

    [ViewportFact]
    public Task TheSectionGizmoMovesAndTurnsTheChosenPlaneAndAPressOnAnotherSheetChoosesIt()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Section gizmo"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=800,Height=600,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();await HiddenDesktop.Settle(50);
            var requests=new List<SectionPlaneRequest>();SectionAxis? picked=null;
            viewport.SectionPlaneRequested+=(_,request)=>requests.Add(request);viewport.SectionPlanePicked+=(_,axis)=>picked=axis;
            var z=new SectionView(true,SectionAxis.Z,10);var x=new SectionView(true,SectionAxis.X,20);
            viewport.SetSections([z,x],z,true);viewport.SetReviewInteraction(true,false);viewport.Redraw();await HiddenDesktop.Settle(80);
            Assert.Equal(2,viewport.SectionPlaneVisualCount);
            // The gizmo stands on the Z plane where it is nearest the block's center, with its arrow on the normal.
            var center=viewport.SectionGizmoCenter!.Value;Assert.True((center-new Vector3d(20,15,10)).Length<0.01,$"Gizmo at {center}.");
            Assert.True((viewport.SectionGizmoFrame!.Value.Z-Vector3d.UnitZ).Length<1e-9);

            // The arrow moves the plane up along its normal.
            var arrow=SectionGizmoPoint(viewport,new(ViewerManipulatorMode.Translation,2));var c=viewport.WorldToScreen(center);
            var up=viewport.WorldToScreen(center+Vector3d.UnitZ*10);double ux=up.X-c.X,uy=up.Y-c.Y,length=Math.Sqrt(ux*ux+uy*uy);
            await Drag(host,arrow,(arrow.X+(int)(40*ux/length),arrow.Y+(int)(40*uy/length)));
            var moved=requests[^1];Assert.Equal(SectionAxis.Z,moved.Axis);Assert.Equal(Vector3d.UnitZ,moved.Normal);
            Assert.True(moved.OffsetMm>11,$"The arrow moved the plane to {moved.OffsetMm}.");

            // The knob of the arc about the gizmo's X axis turns the plane about X: its normal leaves Z and stays square to X.
            requests.Clear();var knob=SectionGizmoPoint(viewport,new(ViewerManipulatorMode.Rotation,0));
            await Drag(host,knob,(knob.X+35,knob.Y+35));
            var turned=requests[^1];double angle=Math.Acos(Math.Clamp(turned.Normal.Dot(Vector3d.UnitZ),-1,1))*180/Math.PI;
            Assert.True(angle>3,$"The arc turned the plane by {angle:F2}°.");Assert.Equal(0,turned.Normal.X,9);
            // The plane keeps passing through the gizmo's center.
            Assert.Equal(turned.Normal.Dot(center),turned.OffsetMm,6);
            Assert.Null(picked);

            // A press on the X plane's sheet, away from the gizmo, chooses it.
            (int X,int Y)? onX=null;
            foreach(var dy in new[]{-14.0,14})foreach(var dz in new[]{-8.0,8})
            {
                var s=viewport.WorldToScreen(new Vector3d(20,15+dy,10+dz));
                if(onX is null&&viewport.HitSectionGizmo(s.X,s.Y) is null&&viewport.PickSectionSheet(s.X,s.Y)==SectionAxis.X)onX=(s.X,s.Y);
            }
            Assert.True(onX.HasValue,"No point of the X sheet is in front of the Z sheet and away from the gizmo.");
            await Click(host,onX.Value.X,onX.Value.Y);Assert.Equal(SectionAxis.X,picked);
            // A turned plane is drawn along its normal and its gizmo follows it.
            var tilted=z with{Normal=turned.Normal,OffsetMm=turned.OffsetMm};
            viewport.SetSections([tilted,x],tilted,true);viewport.Redraw();await HiddenDesktop.Settle(50);
            Assert.True((viewport.SectionGizmoFrame!.Value.Z-turned.Normal).Length<1e-9);
            if(Environment.GetEnvironmentVariable("CADORYX_SECTION_SCREENSHOTS") is {Length:>0} folder)
                viewport.SaveScreenshot(Path.Combine(folder,"section-gizmo-tilted.png"));
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>The ribbon's section group: add planes on X and Z (which starts the section mode), switch the fill, set the options, clear.</summary>
    [ViewportFact]
    public Task TheSectionGroupAddsPlanesSwitchesTheFillSetsTheOptionsAndClears()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;var review=document.Review;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        var ribbon=Tree(window).OfType<Cadoryx.wpf.Views.MainRibbonView>().Single();
        foreach(System.Windows.Controls.TabItem tab in ribbon.RibbonTabs.Items)
        {
            tab.IsSelected=true;await HiddenDesktop.Settle(50);
            if(Tree(ribbon).OfType<System.Windows.Controls.Primitives.ButtonBase>().Any(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="SectionAddXButton"))break;
        }
        var click=typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        System.Windows.Controls.Primitives.ButtonBase Control(DependencyObject root,string id)=>
            Tree(root).OfType<System.Windows.Controls.Primitives.ButtonBase>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)==id||(b as FrameworkElement)?.Name==id);
        async Task Press(DependencyObject root,string id){var control=Control(root,id);Assert.True(control.IsEnabled,id);click.Invoke(control,null);await HiddenDesktop.Settle(80);}

        await Press(ribbon,"SectionAddXButton");
        Assert.True(review.IsViewportSection);Assert.Equal(SectionAxis.X,review.ActiveSectionPlane!.Axis);
        Assert.True(((System.Windows.Controls.CheckBox)Control(ribbon,"ViewSectionButton")).IsChecked);
        await Until(()=>viewport.SectionPlaneVisualCount==1&&viewport.SectionGizmoCenter is not null,()=>"The X plane and its gizmo are not shown.");
        await Press(ribbon,"SectionAddZButton");Assert.Equal(2,review.SectionPlanes.Count);Assert.Equal(SectionAxis.Z,review.ActiveSectionPlane!.Axis);
        await Until(()=>viewport.SectionPlaneVisualCount==2,()=>"Both planes are not shown.");

        var fill=(System.Windows.Controls.CheckBox)Control(ribbon,"SectionFillToggle");Assert.True(fill.IsChecked);
        await Press(ribbon,"SectionFillToggle");Assert.False(review.SectionCap.Fill);Assert.All(review.SectionSnapshots,s=>Assert.False(s.Cap!.Fill));
        await Press(ribbon,"SectionFillToggle");Assert.True(review.SectionCap.Fill);

        // The options (shown modeless here so the test can reach them): a half-transparent fill and a checkerboard, seen at once
        // (2026-12-06: there is one Close, where OK, Close and Apply were).
        var options=new Cadoryx.wpf.Views.SectionSettingsWindow(new Cadoryx.ViewModels.SectionCapSettingsViewModel(review)){Owner=window,ShowActivated=false};
        options.Show();await HiddenDesktop.Settle(80);
        ((MahApps.Metro.Controls.NumericUpDown)options.FindName("FillAlphaInput")).Value=128;
        ((System.Windows.Controls.CheckBox)options.FindName("PatternEnabledCheck")).IsChecked=true;
        ((System.Windows.Controls.ComboBox)options.FindName("PatternStyleCombo")).SelectedValue=SectionHatch.Checkerboard;
        await HiddenDesktop.Settle(50);Assert.Equal(128,review.SectionCap.FillAlpha);
        Assert.Null(options.FindName("OkButton"));Assert.Null(options.FindName("ApplyButton"));
        await Press(options,"CloseButton");
        Assert.False(options.IsVisible);Assert.Equal(128,review.SectionCap.FillAlpha);Assert.True(review.SectionCap.Pattern);
        Assert.Equal(SectionHatch.Checkerboard,review.SectionCap.Hatch);Assert.All(review.SectionSnapshots,s=>Assert.Equal(review.SectionCap,s.Cap));

        await Press(ribbon,"SectionClearButton");
        Assert.Empty(review.SectionPlanes);Assert.False(review.IsViewportSection);
        await Until(()=>viewport.SectionPlaneVisualCount==0&&viewport.SectionGizmoCenter is null,()=>"The planes or the gizmo stayed.");
    });

    /// <summary>Pixels of a color within a tolerance per channel (ARGB as read from the picture).</summary>
    private static int Count(int[] pixels,uint rgb,int tolerance=40)=>pixels.Count(p=>
        Math.Abs(((p>>16)&0xFF)-(int)((rgb>>16)&0xFF))<=tolerance&&Math.Abs(((p>>8)&0xFF)-(int)((rgb>>8)&0xFF))<=tolerance&&Math.Abs((p&0xFF)-(int)(rgb&0xFF))<=tolerance);

    [ViewportFact]
    public Task ASectionCapIsFilledTranslucentOrWithAPatternInItsOwnColor()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Section caps"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));
            const uint Magenta=0xFF00FF,Green=0x00C000;
            async Task<int[]> Shot(SectionCapAppearance cap,CadProjection side)
            {
                var section=new SectionView(true,SectionAxis.X,20,Cap:cap);
                viewport.SetSections([section],section,false);viewport.SetProjection(side);viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(80);
                return Picture(host).Pixels;
            }
            // The cut face looks one way along X; find it with an opaque fill.
            var opaque=new SectionCapAppearance(true,0xFF000000|Magenta);
            var side=CadProjection.Right;int solid=-1;
            foreach(var candidate in new[]{CadProjection.Right,CadProjection.Left})
            {int shown=Count(await Shot(opaque,candidate),Magenta);if(shown>solid){solid=shown;side=candidate;}}
            Assert.True(solid>5000,$"The opaque fill shows on {solid} pixels.");
            // Translucent: the fill is blended with what lies behind the cut, so few pixels keep the pure color but many are tinted by it.
            var faint=await Shot(new SectionCapAppearance(true,0x60000000|Magenta),side);
            int pure=Count(faint,Magenta),tinted=faint.Count(p=>((p>>16)&0xFF)-((p>>8)&0xFF)>30&&(p&0xFF)-((p>>8)&0xFF)>30);
            Assert.True(pure<solid/4&&tinted>solid/2,$"Translucent fill: {pure} pure and {tinted} tinted pixels (opaque {solid}).");
            // Fill and pattern: both colors on the cut face, the pattern in its own color on fewer pixels than the fill.
            var both=await Shot(new SectionCapAppearance(true,0xFF000000|Magenta,true,SectionHatch.Grid,0xFF000000|Green),side);
            int fill=Count(both,Magenta),pattern=Count(both,Green);
            Assert.True(fill>solid/2&&pattern>200&&pattern<fill,$"Fill and pattern: {fill} fill and {pattern} pattern pixels.");
            // The pattern lies flat on the cut face: its stripes run straight across it. (2026-12-04: the tile was flipped by a texture
            // translation, which sheared the cap plane's projective texture coordinates into thin dense diagonals.)
            var stripes=await Shot(new SectionCapAppearance(true,0xFF000000|Magenta,true,SectionHatch.Horizontal,0xFF000000|Green,3),side);
            var (width,_,_)=Picture(host);bool IsGreen(int p)=>Count([p],Green)==1;bool OnCut(int p)=>IsGreen(p)||Count([p],Magenta)==1;
            var rows=stripes.Select((p,i)=>(p,i)).Where(x=>OnCut(x.p)).GroupBy(x=>x.i/width).Select(g=>g.Count(x=>IsGreen(x.p))/(double)g.Count()).ToArray();
            var columns=stripes.Select((p,i)=>(p,i)).Where(x=>OnCut(x.p)).GroupBy(x=>x.i%width).Select(g=>g.Count(x=>IsGreen(x.p))/(double)g.Count()).ToArray();
            int Clean(double[] lines)=>lines.Count(f=>f>=.9);int Mixed(double[] lines)=>lines.Count(f=>f is >.2 and <.8);
            var straight=Clean(rows)>=Clean(columns)?rows:columns;
            Assert.True(Clean(straight)>=10&&Mixed(straight)<straight.Length/10,
                $"Stripes: {Clean(rows)} clean and {Mixed(rows)} mixed rows, {Clean(columns)} clean and {Mixed(columns)} mixed columns.");
            // The pattern alone: its color and no fill.
            var alone=await Shot(new SectionCapAppearance(false,0xFF000000|Magenta,true,SectionHatch.Checkerboard,0xFF000000|Green),side);
            Assert.True(Count(alone,Green)>500&&Count(alone,Magenta)<50,$"Pattern alone: {Count(alone,Green)} pattern and {Count(alone,Magenta)} fill pixels.");
            // Nothing on the cut face.
            var none=await Shot(SectionCapAppearance.None,side);Assert.True(Count(none,Magenta)<50&&Count(none,Green)<50);
            if(Environment.GetEnvironmentVariable("CADORYX_SECTION_SCREENSHOTS") is {Length:>0} folder)
                foreach(var (name,cap) in new[]{("opaque",opaque),("both",new SectionCapAppearance(true,0xFF000000|Magenta,true,SectionHatch.Grid,0xFF000000|Green)),
                    ("grid3",new SectionCapAppearance(true,0xFF000000|Magenta,true,SectionHatch.Grid,0xFF000000|Green,3))})
                {await Shot(cap,side);viewport.SaveScreenshot(Path.Combine(folder,$"section-cap-{name}.png"));}
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });
}
