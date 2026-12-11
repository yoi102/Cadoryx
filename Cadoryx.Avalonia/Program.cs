using System.Runtime.InteropServices;
using Avalonia;

namespace Cadoryx.Ava;

internal static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The isolated workers of the kernel and the exchange reader are this executable started again, as Cadoryx.wpf.exe is for the
        // WPF interface: native work that cannot be interrupted in process is killed with its own process.
        if(args is ["--native-drawing-worker",var drawingDirectory])
            return Cadoryx.Kernel.Occt.Workers.IsolatedDrawingExecutor.RunWorkerAsync(drawingDirectory).GetAwaiter().GetResult();
        if(args is ["--native-thread-worker",var threadDirectory])
            return Cadoryx.Kernel.Occt.Workers.IsolatedMetricThreadExecutor.RunWorkerAsync(threadDirectory).GetAwaiter().GetResult();
        if(args is ["--import-worker",var source,var directory])
            return Cadoryx.Kernel.Occt.Workers.IsolatedExchangeImporter.RunWorkerAsync(source,directory,new Cadoryx.IO.CadDocumentStorage()).GetAwaiter().GetResult();
        try
        {
            // Restrict software OpenGL DLL loading to explicit diagnostic/self-check invocations
            // so normal launches cannot be redirected via an ambient CADORYX_MESA environment variable.
            if(args is ["--self-check",..] or ["--software-opengl",..])
                LoadSoftwareOpenGl();
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch(Exception error) when(args is ["--self-check",var output,..])
        {
            // A self-check that cannot start says why in its folder: the tests that run it read the report there.
            Directory.CreateDirectory(output);File.WriteAllText(Path.Combine(output,"crash.txt"),error.ToString());
            return 2;
        }
    }

    /// <summary>
    /// Also used by the visual designer. The headless tests configure the application with their own platform. The fonts tried for the
    /// Chinese and Japanese characters follow the interface's language (Themes/UiFonts.cs).
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()=>
        AppBuilder.Configure<App>().UseWin32().UseSkia().UseHarfBuzz().With(Themes.UiFonts.Options()).LogToTrace();

    /// <summary>
    /// The software OpenGL of the window tests (Mesa's llvmpipe), for a run on a desktop of its own where the graphics driver draws
    /// nothing: CADORYX_MESA names its folder. Never set for the user.
    /// </summary>
    private static void LoadSoftwareOpenGl()
    {
        if(Environment.GetEnvironmentVariable("CADORYX_MESA") is not {Length:>0} folder)return;
        var library=Path.Combine(folder,"opengl32.dll");
        if(!File.Exists(library))return;
        Environment.SetEnvironmentVariable("GALLIUM_DRIVER","llvmpipe");
        // With its own folder as the search path, so that its other library is found next to it.
        if(LoadLibraryExW(library,0,0x100|0x1000)==0)throw new InvalidOperationException("The software OpenGL library could not be loaded: "+Marshal.GetLastPInvokeError());
    }
    [LibraryImport("kernel32.dll",StringMarshalling=StringMarshalling.Utf16,SetLastError=true)]
    private static partial nint LoadLibraryExW(string path,nint file,uint flags);
}
