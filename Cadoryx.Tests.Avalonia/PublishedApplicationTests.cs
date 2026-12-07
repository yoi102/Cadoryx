using System.Text.Json;
using Cadoryx.Tests.Ava.Viewport;
using Xunit;

namespace Cadoryx.Tests.Ava;

/// <summary>
/// The application as it is shipped: Cadoryx.Avalonia.exe in the folder named by CADORYX_AVALONIA_APP (the NativeAOT publish
/// output), started on a desktop of its own with Mesa's software OpenGL (the native view draws nothing there with the real driver).
/// Skipped when no application folder is named or Mesa is not on this machine. Since 2026-12-08 the self-check also drives the main
/// window's 3D view with the mouse's and the keys' window messages (<see cref="PublishedViewportTests"/>) and draws the windows to pictures
/// in both themes and two languages (<see cref="PublishedLook"/>); the report and the pictures are kept in the test's folder
/// (published-evidence). Its last step speaks MCP through the published Cadoryx.Mcp.exe (NativeAOT, next to the application) to the main
/// window's CAD tools.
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
        // What is shipped next to the application, as next to Cadoryx.wpf.exe: the MCP bridge (NativeAOT, no managed assembly), the licence and
        // the notices of the Avalonia interface's own packages and of the runtime compiled in.
        Assert.True(File.Exists(Path.Combine(folder!,"Cadoryx.Mcp.exe")),"Cadoryx.Mcp.exe is not published.");
        Assert.False(File.Exists(Path.Combine(folder!,"Cadoryx.Mcp.dll")),"Cadoryx.Mcp is published as a managed assembly.");
        foreach(var file in new[]{"LICENSE",Path.Combine("licenses","MathNet.Numerics","LICENSE.md"),Path.Combine("licenses","THIRD-PARTY-NOTICES.md")})
            Assert.True(new FileInfo(Path.Combine(folder!,file)) is {Exists:true,Length:>0},file+" is not published.");
        Assert.StartsWith("# Third-party notices (Avalonia interface)",File.ReadAllText(Path.Combine(folder!,"licenses","THIRD-PARTY-NOTICES.md")));
        var output=Path.Combine(Path.GetTempPath(),"cadoryx-avalonia-self-check-"+Guid.NewGuid().ToString("N"));
        try
        {
            var step=Path.Combine(AppContext.BaseDirectory,"Fixtures","rotated-colors.step");
            var code=HiddenDesktopProcess.Run(Path.Combine(folder!,"Cadoryx.Avalonia.exe"),["--self-check",output,step],TimeSpan.FromMinutes(10),
                new Dictionary<string,string>{["CADORYX_MESA"]=mesa!,["CADORYX_USER_DATA"]=Path.Combine(output,"user")});
            var reportPath=Path.Combine(output,"self-check.json");
            var crash=Path.Combine(output,"crash.txt");
            Assert.True(File.Exists(reportPath),$"No report was written (exit code {code}).{(File.Exists(crash)?" "+File.ReadAllText(crash):"")}");
            using var report=JsonDocument.Parse(File.ReadAllText(reportPath));
            var steps=report.RootElement.GetProperty("Steps").EnumerateArray().Select(s=>(Name:s.GetProperty("Name").GetString(),Passed:s.GetProperty("Passed").GetBoolean(),Detail:s.GetProperty("Detail").GetString())).ToArray();
            foreach(var s in steps)TestContext.Current.TestOutputHelper?.WriteLine($"{s.Name}: {(s.Passed?"passed":"failed")}: {s.Detail?.Split('\n')[0]}");
            Assert.Equal(["box","save-and-read","import-worker","viewport","main-window","delete-referenced","dwg","datagrid","title-bar",
                    ..PublishedViewportTests.InputSteps,..PublishedLook.Steps,"mcp"],
                steps.Select(s=>s.Name??"").ToArray());
            // The windows' pictures, whatever the other steps say: opaque, their texts and icons drawn, the dialog's card covering, the theme
            // and the language asked for.
            if(steps.Where(s=>PublishedLook.Steps.Contains(s.Name)).All(s=>s.Passed))
                foreach(var line in PublishedLook.Check(Path.Combine(output,"look")))TestContext.Current.TestOutputHelper?.WriteLine(line);
            Assert.All(steps,s=>Assert.True(s.Passed,$"{s.Name}: {s.Detail}"));
            Assert.Equal(0,code);
            // The published application has no JIT: what passed above passed without dynamic code.
            Assert.False(report.RootElement.GetProperty("IsDynamicCodeSupported").GetBoolean());
            AssertDrawsTheBox(Path.Combine(output,"viewport.bmp"));
            // The main window made from the application's services draws the box of its new document in its 3D view (ViewportPane).
            AssertDrawsTheBox(Path.Combine(output,"main-window.bmp"));
            // The drawing sheet exported through ACadSharp (DWG) and as DXF; the "dwg" step read both back.
            Assert.All(new[]{"self-check.dwg","self-check.dxf"},name=>Assert.True(new FileInfo(Path.Combine(output,name)) is {Exists:true,Length:>0},name+" was not written."));
            PublishedViewportTests.AssertInputPictures(Path.Combine(output,"input"));
        }
        finally
        {
            Keep(output,"published-evidence");
            try{Directory.Delete(output,true);}catch(IOException){}
        }
    }
    /// <summary>
    /// Copies the self-check's report and pictures (the input steps' pictures of the view, the look steps' pictures of the windows) into the
    /// test's folder under <paramref name="name"/>, over those of the run before.
    /// </summary>
    internal static void Keep(string output,string name)
    {
        var kept=Path.Combine(AppContext.BaseDirectory,name);
        Directory.CreateDirectory(kept);
        foreach(var file in new[]{"self-check.json","viewport.bmp","main-window.bmp"})
            if(File.Exists(Path.Combine(output,file)))File.Copy(Path.Combine(output,file),Path.Combine(kept,file),true);
        foreach(var part in new[]{"input","look"})
        {
            var from=Path.Combine(output,part);
            if(!Directory.Exists(from))continue;
            Directory.CreateDirectory(Path.Combine(kept,part));
            foreach(var file in Directory.GetFiles(from))File.Copy(file,Path.Combine(kept,part,Path.GetFileName(file)),true);
        }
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
