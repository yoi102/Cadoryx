using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Ava;

/// <summary>
/// The application as it is shipped: Cadoryx.Avalonia.exe in the folder named by CADORYX_AVALONIA_APP (the NativeAOT publish
/// output), started on a desktop of its own with Mesa's software OpenGL (the native view draws nothing there with the real driver).
/// Skipped when no application folder is named or Mesa is not on this machine.
/// </summary>
public sealed class PublishedApplicationTests
{
    internal static string? ApplicationFolder=>Environment.GetEnvironmentVariable("CADORYX_AVALONIA_APP") is {Length:>0} folder&&
        File.Exists(Path.Combine(folder,"Cadoryx.Avalonia.exe"))?Path.GetFullPath(folder):null;
    internal static string? MesaFolder
    {
        get
        {
            var packages=Environment.GetEnvironmentVariable("NUGET_PACKAGES") is {Length:>0} set?set:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".nuget","packages");
            var root=Path.Combine(packages,"macad.thirdparty.mesa");
            var candidates=new[]{Environment.GetEnvironmentVariable("CADORYX_MESA")}.Concat(Directory.Exists(root)?Directory.GetDirectories(root).OrderDescending().Select(d=>Path.Combine(d,"content")):[]);
            return candidates.OfType<string>().FirstOrDefault(f=>File.Exists(Path.Combine(f,"opengl32.dll")));
        }
    }

    [Fact]
    public void ThePublishedApplicationMakesSavesReadsImportsAndDrawsAModel()
    {
        var folder=ApplicationFolder;var mesa=MesaFolder;
        Assert.SkipWhen(folder is null,"CADORYX_AVALONIA_APP does not name a folder with Cadoryx.Avalonia.exe.");
        Assert.SkipWhen(mesa is null,"Software OpenGL (Mesa) is not on this machine.");
        var output=Path.Combine(Path.GetTempPath(),"cadoryx-avalonia-self-check-"+Guid.NewGuid().ToString("N"));
        try
        {
            var step=Path.Combine(AppContext.BaseDirectory,"Fixtures","rotated-colors.step");
            var code=HiddenDesktopProcess.Run(Path.Combine(folder!,"Cadoryx.Avalonia.exe"),["--self-check",output,step],TimeSpan.FromMinutes(5),
                new Dictionary<string,string>{["CADORYX_MESA"]=mesa!,["CADORYX_USER_DATA"]=Path.Combine(output,"user")});
            var reportPath=Path.Combine(output,"self-check.json");
            var crash=Path.Combine(output,"crash.txt");
            Assert.True(File.Exists(reportPath),$"No report was written (exit code {code}).{(File.Exists(crash)?" "+File.ReadAllText(crash):"")}");
            using var report=JsonDocument.Parse(File.ReadAllText(reportPath));
            var steps=report.RootElement.GetProperty("Steps").EnumerateArray().Select(s=>(Name:s.GetProperty("Name").GetString(),Passed:s.GetProperty("Passed").GetBoolean(),Detail:s.GetProperty("Detail").GetString())).ToArray();
            Assert.All(steps,s=>Assert.True(s.Passed,$"{s.Name}: {s.Detail}"));
            Assert.Equal(["box","save-and-read","import-worker","viewport","main-window","delete-referenced","dwg","datagrid"],steps.Select(s=>s.Name??"").ToArray());
            Assert.Equal(0,code);
            // The published application has no JIT: what passed above passed without dynamic code.
            Assert.False(report.RootElement.GetProperty("IsDynamicCodeSupported").GetBoolean());
            AssertDrawsTheBox(Path.Combine(output,"viewport.bmp"));
            // The main window made from the application's services draws the box of its new document in its 3D view (ViewportPane).
            AssertDrawsTheBox(Path.Combine(output,"main-window.bmp"));
            // The drawing sheet exported through ACadSharp (DWG) and as DXF; the "dwg" step read both back.
            Assert.All(new[]{"self-check.dwg","self-check.dxf"},name=>Assert.True(new FileInfo(Path.Combine(output,name)) is {Exists:true,Length:>0},name+" was not written."));
        }
        finally{try{Directory.Delete(output,true);}catch(IOException){}}
    }

    /// <summary>The box is drawn: the middle of the view is not the background of its corners, and there are shades of it.</summary>
    internal static void AssertDrawsTheBox(string picture)
    {
        Assert.True(File.Exists(picture),$"{Path.GetFileName(picture)} was not written.");
        var (width,height,pixels)=Bitmap24.Read(picture);
        Assert.True(width>100&&height>100,$"{Path.GetFileName(picture)}: {width}x{height}");
        Assert.NotEqual(pixels[0],pixels[(height/2)*width+width/2]);
        Assert.True(pixels.Distinct().Count()>16,$"{Path.GetFileName(picture)}: {pixels.Distinct().Count()} colours");
    }
}

/// <summary>A 24- or 32-bit uncompressed BMP, as the native viewer writes one, read into RGB values row by row from the top.</summary>
internal static class Bitmap24
{
    public static (int Width,int Height,int[] Pixels) Read(string path)
    {
        var data=File.ReadAllBytes(path);
        int offset=BitConverter.ToInt32(data,10),width=BitConverter.ToInt32(data,18),height=BitConverter.ToInt32(data,22),bits=BitConverter.ToInt16(data,28);
        bool bottomUp=height>0;height=Math.Abs(height);int bytes=bits/8,stride=(width*bytes+3)&~3;
        var pixels=new int[width*height];
        for(int y=0;y<height;y++)
        {
            int row=offset+(bottomUp?height-1-y:y)*stride;
            for(int x=0;x<width;x++){int p=row+x*bytes;pixels[y*width+x]=data[p+2]<<16|data[p+1]<<8|data[p];}
        }
        return(width,height,pixels);
    }
}
