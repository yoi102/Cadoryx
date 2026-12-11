using System.Runtime.InteropServices;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Mesa's software OpenGL for the windows of a desktop that is not shown, where the graphics driver gives no context. It is not a dependency of the
/// repository: the tests that need it are skipped unless the folder with its opengl32.dll is named in CADORYX_MESA or the package
/// Macad.ThirdParty.Mesa is in the NuGet cache. It has to be loaded before anything else that uses OpenGL.
/// </summary>
internal static class SoftwareOpenGl
{
    public static string? Folder {get;}=Find();
    private static string? Find()
    {
        var packages=Environment.GetEnvironmentVariable("NUGET_PACKAGES") is {Length:>0} set?set:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".nuget","packages");
        var root=Path.Combine(packages,"macad.thirdparty.mesa");
        var candidates=new[]{Environment.GetEnvironmentVariable("CADORYX_MESA")}.Concat(Directory.Exists(root)?Directory.GetDirectories(root).OrderDescending().Select(d=>Path.Combine(d,"content")):[]);
        return candidates.OfType<string>().FirstOrDefault(f=>File.Exists(Path.Combine(f,"opengl32.dll")));
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern nint LoadLibraryExW(string path,nint file,uint flags);
    private static readonly Lazy<bool> Loaded=new(()=>
    {
        if(Folder is null)return false;
        Environment.SetEnvironmentVariable("GALLIUM_DRIVER","llvmpipe");
        // With its own folder as the search path, so that its other library is found next to it.
        if(LoadLibraryExW(Path.Combine(Folder,"opengl32.dll"),0,0x100|0x1000)==0)throw new InvalidOperationException("The software OpenGL library could not be loaded: "+Marshal.GetLastWin32Error());
        return true;
    });
    public static bool Load()=>Loaded.Value;
}
/// <summary>A test that shows the native 3D viewport with software OpenGL; skipped where that is not available.</summary>
public class ViewportFactAttribute:FactAttribute
{
    public ViewportFactAttribute(){if(SoftwareOpenGl.Folder is null)Skip="Software OpenGL (Mesa) is not on this machine.";}
}

/// <summary>A viewport test requiring an external large STEP model named in CADORYX_LARGE_STEP; skipped explicitly when unset or missing.</summary>
public sealed class LargeModelViewportFactAttribute:ViewportFactAttribute
{
    public LargeModelViewportFactAttribute()
    {
        if(Skip is not null)return;
        if(Environment.GetEnvironmentVariable("CADORYX_LARGE_STEP") is not {Length:>0} source||!File.Exists(source))
            Skip="CADORYX_LARGE_STEP does not name an existing STEP file.";
    }
}
