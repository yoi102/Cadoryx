using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>
/// The 3D view in the application as it is shipped (CADORYX_AVALONIA_APP), on a desktop of its own with Mesa's software OpenGL: the
/// self-check's steps of the native view — the box drawn in a bare view, and in the main window made from the application's services, in
/// the 3D view of its new document (ViewportView, ViewportPane). The whole self-check is <see cref="PublishedApplicationTests"/>; this test
/// looks at the 3D view's steps whatever the others say.
/// </summary>
public sealed class PublishedViewportTests
{
    [Fact]
    public void TheMainWindowsThreeDViewDrawsTheBoxOfANewDocument()
    {
        var folder=PublishedApplicationTests.ApplicationFolder;var mesa=PublishedApplicationTests.MesaFolder;
        Assert.SkipWhen(folder is null,"CADORYX_AVALONIA_APP does not name a folder with Cadoryx.Avalonia.exe.");
        Assert.SkipWhen(mesa is null,"Software OpenGL (Mesa) is not on this machine.");
        var output=Path.Combine(Path.GetTempPath(),"cadoryx-avalonia-viewport-check-"+Guid.NewGuid().ToString("N"));
        try
        {
            var code=HiddenDesktopProcess.Run(Path.Combine(folder!,"Cadoryx.Avalonia.exe"),["--self-check",output],TimeSpan.FromMinutes(5),
                new Dictionary<string,string>{["CADORYX_MESA"]=mesa!,["CADORYX_USER_DATA"]=Path.Combine(output,"user")});
            var reportPath=Path.Combine(output,"self-check.json");
            var crash=Path.Combine(output,"crash.txt");
            Assert.True(File.Exists(reportPath),$"No report was written (exit code {code}).{(File.Exists(crash)?" "+File.ReadAllText(crash):"")}");
            using var report=JsonDocument.Parse(File.ReadAllText(reportPath));
            var steps=report.RootElement.GetProperty("Steps").EnumerateArray().ToDictionary(s=>s.GetProperty("Name").GetString()??"",
                s=>(Passed:s.GetProperty("Passed").GetBoolean(),Detail:s.GetProperty("Detail").GetString()??""));
            foreach(var (name,step) in steps)TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {(step.Passed?"passed":"failed")}: {step.Detail.Split('\n')[0]}");
            foreach(var name in new[]{"box","viewport","main-window"})
            {
                Assert.True(steps.TryGetValue(name,out var step),$"The self-check has no step {name}.");
                Assert.True(step.Passed,$"{name}: {step.Detail}");
            }
            Assert.StartsWith("1 body shown in the main window's 3D view (1 native view)",steps["main-window"].Detail);
            PublishedApplicationTests.AssertDrawsTheBox(Path.Combine(output,"viewport.bmp"));
            PublishedApplicationTests.AssertDrawsTheBox(Path.Combine(output,"main-window.bmp"));
        }
        finally{try{Directory.Delete(output,true);}catch(IOException){}}
    }
}
