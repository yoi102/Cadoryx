using System.Windows;
using Cadoryx.Commands;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.wpf.Controls;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// The section plane is a translucent sheet drawn with the model (2026-12-01): it shows around the cut, the section's own clipping does not
/// cut it away, and the part of the model in front of it is not tinted. It used to be an outline only: filled on top of everything it
/// tinted the whole model, and drawn with the model it was clipped away on the plane it lies on.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheSectionPlaneShowsAroundTheCutWithoutTintingTheModelInFront()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Section"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var background=Picture(host);
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();await HiddenDesktop.Settle(50);
            var results=new List<(int Outside,int Inside,int Model)>();
            foreach(bool reverse in new[]{false,true})
            {
                var section=new SectionView(true,SectionAxis.X,20,reverse);
                viewport.SetSections([section],section,false);viewport.Redraw();await HiddenDesktop.Settle(80);
                var cut=Picture(host);
                viewport.SetSections([section],section,true);viewport.Redraw();await HiddenDesktop.Settle(80);
                Assert.Equal(1,viewport.SectionPlaneVisualCount);
                var planed=Picture(host);
                int outside=0,inside=0,model=0;
                for(int i=0;i<cut.Pixels.Length;i++)
                {
                    bool isModel=cut.Pixels[i]!=background.Pixels[i];if(isModel)model++;
                    if(planed.Pixels[i]!=cut.Pixels[i]){if(isModel)inside++;else outside++;}
                }
                results.Add((outside,inside,model));
            }
            // Visible around the cut on both sides of it.
            Assert.All(results,r=>Assert.True(r.Outside>2000,$"The plane shows on {r.Outside} pixels around the cut."));
            // Behind the remaining half the model keeps its colours (drawn on top, the plane changed nearly every model pixel).
            var behind=results.MinBy(r=>(double)r.Inside/r.Model);
            Assert.True(behind.Inside<behind.Model*0.15,$"The plane changed {behind.Inside} of {behind.Model} model pixels where it is behind the model.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });
}
