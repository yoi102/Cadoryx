using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>
/// The 3D view in the application as it is shipped (CADORYX_AVALONIA_APP), on a desktop of its own with Mesa's software OpenGL: the
/// self-check's steps of the native view — the box drawn in a bare view, and in the main window made from the application's services, in
/// the 3D view of its new document (ViewportView, ViewportPane) — and, since 2026-12-08, the mouse and the keys in that view: window
/// messages sent to the native view's own window, as the WPF interface's window tests send them (Cadoryx.Tests.Window ViewportWindowTests,
/// NavigationWindowTests, ViewMenuWindowTests, KeyedTransformWindowTests), with what they did read from the document's view model and the
/// view's pictures. The whole self-check is <see cref="PublishedApplicationTests"/>; this test looks at the 3D view's steps whatever the
/// others say.
/// </summary>
public sealed class PublishedViewportTests
{
    /// <summary>The input steps of the self-check, in their order (Cadoryx.Avalonia/Diagnostics/SelfCheck.ViewportInput.cs).</summary>
    internal static readonly string[] InputSteps=
    [
        "input-main-window",
        // A click on the box selects it (with its move gizmo); a click beside the model clears the selection.
        "input-click-selects","input-click-beside-clears",
        // The right drag turns the view and opens no menu, the middle drag moves it without turning, the wheel zooms.
        "input-right-drag-orbits","input-middle-drag-pans","input-wheel-zooms",
        // A double click opens the box's feature, Esc closes it.
        "input-double-click-edits",
        // The right button on the box selects it and opens the menu with the rows of one selected body.
        "input-right-click-menu",
        // A press in the view while its menu is open only closes the menu, as in the WPF interface.
        "input-menu-takes-the-click",
        // F and the middle double click fit; H hides, Alt+H shows all; Delete is refused while a face is referenced, accepted otherwise.
        "input-keys-fit","input-keys-hide-show","input-keys-delete",
        // G, X, 12.5, Enter moves the box 12.5 mm along X.
        "input-keyed-move",
        // A new fillet of edges is cancelled, and no other editor follows (2026-12-16: the full-round editor opened after every new fillet).
        "input-fillet-window-alone",
        // A dialog of the main window over the view: no native window is left on screen over it (2026-12-16: the holder window Avalonia
        // keeps the view in stayed there with the last picture and covered the dialog), and the view is back when it has closed.
        "input-dialog-over-the-view"
    ];

    [Fact]
    public void TheMainWindowsThreeDViewDrawsTheBoxOfANewDocumentAndTakesTheMouseAndTheKeys()
    {
        var folder=PublishedApplicationTests.ApplicationFolder;var mesa=PublishedApplicationTests.MesaFolder;
        Assert.SkipWhen(folder is null,"CADORYX_AVALONIA_APP does not name a folder with Cadoryx.Avalonia.exe.");
        Assert.SkipWhen(mesa is null,"Software OpenGL (Mesa) is not on this machine.");
        var output=Path.Combine(Path.GetTempPath(),"cadoryx-avalonia-viewport-check-"+Guid.NewGuid().ToString("N"));
        try
        {
            var code=HiddenDesktopProcess.Run(Path.Combine(folder!,"Cadoryx.Avalonia.exe"),["--self-check",output],TimeSpan.FromMinutes(10),
                new Dictionary<string,string>{["CADORYX_MESA"]=mesa!,["CADORYX_USER_DATA"]=Path.Combine(output,"user")});
            var reportPath=Path.Combine(output,"self-check.json");
            var crash=Path.Combine(output,"crash.txt");
            Assert.True(File.Exists(reportPath),$"No report was written (exit code {code}).{(File.Exists(crash)?" "+File.ReadAllText(crash):"")}");
            using var report=JsonDocument.Parse(File.ReadAllText(reportPath));
            var steps=report.RootElement.GetProperty("Steps").EnumerateArray().ToDictionary(s=>s.GetProperty("Name").GetString()??"",
                s=>(Passed:s.GetProperty("Passed").GetBoolean(),Detail:s.GetProperty("Detail").GetString()??""));
            foreach(var (name,step) in steps)TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {(step.Passed?"passed":"failed")}: {step.Detail.Split('\n')[0]}");
            foreach(var name in (string[])["box","viewport","main-window",..InputSteps])
            {
                Assert.True(steps.TryGetValue(name,out var step),$"The self-check has no step {name}.");
                Assert.True(step.Passed,$"{name}: {step.Detail}");
            }
            Assert.StartsWith("1 body shown in the main window's 3D view (1 native view)",steps["main-window"].Detail);
            Assert.StartsWith("main window 1366x768",steps["input-main-window"].Detail);
            Assert.Contains("the move gizmo shows",steps["input-click-selects"].Detail);
            Assert.Contains("opened: EditFeature - Selected:Hide Selected:Isolate Selected:SeeThrough -",steps["input-right-click-menu"].Detail);
            Assert.StartsWith("left click: menu closed, nothing selected; next click selected",steps["input-menu-takes-the-click"].Detail);
            Assert.StartsWith("refused while referenced:",steps["input-keys-delete"].Detail);
            Assert.Contains("the box moved 12.5 mm along X",steps["input-keyed-move"].Detail);
            Assert.EndsWith("the command ended and no other editor opened",steps["input-fillet-window-alone"].Detail);
            Assert.StartsWith("dialog open: no native window over its card",steps["input-dialog-over-the-view"].Detail);
            Assert.Contains("closed: the view is back in its place",steps["input-dialog-over-the-view"].Detail);
            PublishedApplicationTests.AssertDrawsTheBox(Path.Combine(output,"viewport.bmp"));
            PublishedApplicationTests.AssertDrawsTheBox(Path.Combine(output,"main-window.bmp"));
            AssertInputPictures(Path.Combine(output,"input"));
            PublishedApplicationTests.AssertDrawsTheBox(Path.Combine(output,"input","dialog-after.bmp"));
        }
        finally
        {
            PublishedApplicationTests.Keep(output,"published-viewport-evidence");
            try{Directory.Delete(output,true);}catch(IOException){}
        }
    }

    /// <summary>
    /// The view's pictures before and after each input step, read again here: the box is drawn in each, and what the step did changed the
    /// picture (a hundred pixels for the selection and the hiding, a hundredth of the picture for turning, moving and zooming the view).
    /// </summary>
    internal static void AssertInputPictures(string folder)
    {
        foreach(var (step,least) in new[]{("select",-100),("clear",-100),("orbit",100),("pan",100),("zoom",100),("hide",-100),("keyed",-100)})
        {
            var before=Bitmap24.Read(Path.Combine(folder,step+"-before.bmp"));var after=Bitmap24.Read(Path.Combine(folder,step+"-after.bmp"));
            Assert.Equal((before.Width,before.Height),(after.Width,after.Height));
            int changed=before.Pixels.Zip(after.Pixels).Count(p=>p.First!=p.Second);
            int needed=least<0?-least:before.Pixels.Length/least;
            Assert.True(changed>=needed,$"{step}: {changed} of {before.Pixels.Length} pixels changed, {needed} needed.");
            if(step!="hide")PublishedApplicationTests.AssertDrawsTheBox(Path.Combine(folder,step+"-after.bmp"));
        }
    }
}
