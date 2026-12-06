using Avalonia;
using Avalonia.Headless;
using Cadoryx.Ava;

[assembly: AvaloniaTestApplication(typeof(Cadoryx.Tests.Ava.TestAppBuilder))]
// One test at a time: the headless platform has one UI thread, and TestUserData sets process-wide variables (the user's folder).
[assembly: Xunit.CollectionBehavior(DisableTestParallelization=true)]

namespace Cadoryx.Tests.Ava;

/// <summary>
/// The application on Avalonia's headless platform: its styles, resources and views, with no window on any screen and no input of the
/// user. The native 3D view is not made there (it is a Win32 window); the published application's test shows it.
/// </summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=true});
}

/// <summary>A folder of its own for the user's files of one test (settings, layout, recovery), removed afterwards.</summary>
public sealed class TestUserData : IDisposable
{
    public string Folder {get;}=Path.Combine(Path.GetTempPath(),"cadoryx-avalonia-test-"+Guid.NewGuid().ToString("N"));
    private readonly string? previousUserData=Environment.GetEnvironmentVariable("CADORYX_USER_DATA");
    private readonly string? previousAssets=Environment.GetEnvironmentVariable("CADORYX_ASSET_STORE");
    public TestUserData()
    {
        Directory.CreateDirectory(Folder);
        Environment.SetEnvironmentVariable("CADORYX_USER_DATA",Folder);
        Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE","memory");
    }
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("CADORYX_USER_DATA",previousUserData);
        Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE",previousAssets);
        try{Directory.Delete(Folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
