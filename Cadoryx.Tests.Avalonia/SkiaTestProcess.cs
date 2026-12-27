using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Cadoryx.Ava;
using Xunit;

namespace Cadoryx.Tests.Ava;

/// <summary>
/// Runs the explicit tests of a class in a test process of their own, whose only renderer is Skia. The other tests' headless platform draws
/// nothing (UseHeadlessDrawing), and Avalonia keeps the renderer of the first text it shapes for the rest of the process (GlyphRun's static
/// render interface), so what needs pixels or the real fonts cannot run beside them.
/// </summary>
internal static class SkiaTestProcess
{
    /// <param name="tests">The class whose explicit tests run.</param>
    /// <param name="limit">How long they may take; three minutes when it is not given.</param>
    public static async Task RunAsync(Type tests,TimeSpan? limit=null)
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Cadoryx.Tests.Avalonia.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=AppContext.BaseDirectory
        };
        foreach(var argument in new[]{"-class",tests.FullName!,"-explicit","only","-noColor","-parallel","none"})start.ArgumentList.Add(argument);
        start.Environment["AVALONIA_TELEMETRY_OPTOUT"]="1";
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(limit??TimeSpan.FromMinutes(3));
        using var process=Process.Start(start)!;
        try
        {
            var output=process.StandardOutput.ReadToEndAsync(deadline.Token);var errors=process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            string report=await output+await errors;
            Assert.True(process.ExitCode==0,report);
            int count=tests.GetMethods().Count(m=>m.GetCustomAttributes(typeof(FactAttribute),false).Length>0);
            Assert.Contains($"Total: {count}, Errors: 0, Failed: 0, Skipped: 0",report);
        }
        finally{if(!process.HasExited)process.Kill(entireProcessTree:true);}
    }
}

/// <summary>The application itself (its styles and views) on the headless platform, drawn by Skia with the application's fonts.</summary>
public static class SkiaTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<App>().UseSkia().UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).With(Cadoryx.Ava.Themes.UiFonts.Options());
}
