using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Tests.Ava.Dialogs;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>
/// 2026-12-16 (seen while the review of 12-15 was worked off; WPF: Cadoryx.Tests.Window/EditorReachWindowTests.cs): every window of an editor,
/// and the vault, the properties and the delivery, show all they hold, or scroll to it, at each width they open with beside the 3D view and
/// as small as they can be made, in each language. The least width of six of them had been lowered to 640 without their content following,
/// and the datum editor's values were drawn over the line under them.
/// </summary>
public sealed class EditorReachTests
{
    [Fact]
    public Task EveryEditorShowsAllItHoldsInTheRealFonts()=>SkiaTestProcess.RunAsync(typeof(EditorReachFontTests),TimeSpan.FromMinutes(10));
}

/// <summary>Started by <see cref="EditorReachTests"/> in a process of its own: the texts are as wide there as on the screen.</summary>
public sealed class EditorReachFontTests
{
    private static readonly (string Command,object? Parameter)[] Editors=
    [
        ("EditParameters",null),("EditDatums",null),("EditRepetitions",null),("EditAssemblyRepetitions",null),("EditHoles",null),("ThreadFeature",null),("EditExtrusions",null),
        ("Sweep",null),("Loft",null),
        ("SurfaceEdit","Extend"),("SurfaceEdit","Trim"),("SurfaceEdit","Fill"),("SurfaceEdit","Sew"),("SurfaceEdit","Repair"),("SurfaceEdit","ReplaceFace"),("SurfaceEdit","Deform"),
        ("SurfaceEdit","Unfold"),("SurfaceEdit","Analyze"),
        ("SheetMetal",null),("Mechanism",null),("Cam",null),("StaticStudy",null),("StandardParts",null),
        ("Weldment","Member"),("Weldment","Pipe"),("Weldment","Sketch3D"),("Weldment","FilletWeld"),("ExplodedViews",null),("Configurations",null),
        ("Shell",null),("Draft",null),("SolidOffset",null),("PlanarPushPull",null),("Defeature",null),("OffsetFaces",null),("ContourFillet",null),("ContourChamfer",null),
        ("LocalFeature",null),("HistoryQuery",null),("NewSketch",null),("OpenVault",null)
    ];

    // The session is not disposed (see StatusBarFontTests).
    [Fact(Explicit=true)]
    public Task EveryEditorShowsAllItHolds()=>HeadlessUnitTestSession.StartNew(typeof(SkiaTestAppBuilder)).Dispatch(async ()=>
    {
        var found=new List<string>();
        await using var h=await EditorHarness.StartAsync((EditorHarness.Block,"Block"),(new CylinderRecipe(8,40,RigidTransform3d.Translate(80,0,0)),"Pin"));
        // Wide enough for every editor to open with the width it is drawn for: it covers half the main window.
        h.Window.Width=2800;h.Window.Height=1000;await EditorHarness.Settle();
        // The application gives the main view model the vault's host at start (App.axaml.cs).
        h.Main.VaultHost=h.Services.GetRequiredService<IPdmVaultHost>();
        foreach(int lcid in new[]{1033,2052,1041})
        {
            h.Main.ChangeCultureCommand.Execute(lcid.ToString(CultureInfo.InvariantCulture));await EditorHarness.Settle();
            void Look(Window window,string name)
            {
                foreach(var (width,height) in Sizes(window))
                {
                    if(height<window.MinHeight)window.MinHeight=height;
                    window.Width=width;window.Height=height;Ui.Settle(window);
                    foreach(var tab in window.GetVisualDescendants().OfType<TabControl>().Where(t=>t.IsEffectivelyVisible).SelectMany(t=>t.Items.OfType<TabItem>()).DefaultIfEmpty(null).ToArray())
                    {
                        if(tab is not null){tab.IsSelected=true;Ui.Settle(window);}
                        found.AddRange(EditorReach.Problems(window).Select(p=>$"{lcid} {name}{(tab is null?"":$", tab '{tab.Header}'")} at {width:0}x{height:0}: {p}"));
                    }
                }
            }
            foreach(var (name,parameter) in Editors)
            {
                var command=(ICommand)(typeof(MainWindowViewModel).GetProperty(name+"Command")?.GetValue(h.Main)??throw new InvalidOperationException("No command "+name));
                var window=await h.OpenAsync<Window>(command,parameter);await EditorHarness.Settle(150);
                Look(window,name+(parameter is null?"":" "+parameter));
                var closed=EditorHarness.Closed(window);_=EditorWindows.CloseAsync();
                await EditorHarness.Until(()=>closed.IsCompleted||DialogHosts.Root?.IsOpen==true,()=>name+" did not close");
                await EditorHarness.Until(()=>!h.Main.IsEditorOpen,()=>name+" is still open");
            }
            // Windows over the main window, which their hosts open and wait for.
            var snapshot=h.Document.Session.Snapshot;
            foreach(var window in new Window[]{new CustomPropertiesWindow(new CustomPropertiesViewModel(h.Document,snapshot.Features.Values.First().PartId)),new DeliveryWindow(new DeliveryViewModel(snapshot),"Part")})
            {
                window.Show(h.Window);await EditorHarness.Settle(150);
                Look(window,window.GetType().Name);
                window.Close();await EditorHarness.Until(()=>!window.IsVisible,()=>window.GetType().Name+" did not close");
            }
        }
        Assert.True(found.Count==0,string.Join(Environment.NewLine,found));
        return true;
    },CancellationToken.None);

    /// <summary>
    /// The sizes <paramref name="window"/> has beside the 3D view: as wide as it is drawn for; half of a main window 1920 and 1366 wide; as
    /// small as the user can make it; and lower still on a low screen (1080 lines at 175 %), where <see cref="WindowFit"/> lets it be.
    /// </summary>
    private static (double Width,double Height)[] Sizes(Window window)
    {
        double wide=window.Width,high=window.Height,least=window.MinWidth;
        return [.. new[]{(wide,high),(Math.Min(wide,Math.Max(least,960)),high),(Math.Min(wide,Math.Max(least,683)),high),(least,window.MinHeight),(least,Math.Min(window.MinHeight,537))}.Distinct()];
    }
}
