using System.Diagnostics;
using System.Globalization;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The programs of an installed FreeCAD (CalculiX, Gmsh, FreeCAD's own Python), run without a window to compare our results with software of another origin.
/// CADORYX_FREECAD names the FreeCAD folder (with bin\ccx.exe), CADORYX_FREECAD_OUT an existing folder for the files of the comparison.
/// </summary>
internal static class FreeCadTools
{
    public const string FolderVariable="CADORYX_FREECAD",OutputVariable="CADORYX_FREECAD_OUT";
    public static string Program(string name)=>Path.Combine(Environment.GetEnvironmentVariable(FolderVariable)!,"bin",name);
    /// <summary>A new or emptied folder of this comparison under the output folder.</summary>
    public static string Folder(string name)
    {
        string root=Path.GetFullPath(Environment.GetEnvironmentVariable(OutputVariable)!),folder=Path.GetFullPath(Path.Combine(root,name));
        if(!folder.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(folder);
        if(Directory.Exists(folder))foreach(var f in Directory.GetFiles(folder))File.Delete(f);
        Directory.CreateDirectory(folder);return folder;
    }
    /// <summary>Runs a program of the FreeCAD folder in a folder of the comparison; its output is kept next to its files.</summary>
    public static string Run(string program,IEnumerable<string> arguments,string folder,TimeSpan timeout,IReadOnlyDictionary<string,string>? environment=null)
    {
        var info=new ProcessStartInfo(Program(program)){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in arguments)info.ArgumentList.Add(a);
        // FreeCAD keeps its settings and temporary files in these folders: inside the comparison, never in the user's profile.
        string home=Path.Combine(folder,"freecad-home");Directory.CreateDirectory(home);
        info.Environment["FREECAD_USER_HOME"]=home;info.Environment["FREECAD_USER_DATA"]=home;info.Environment["FREECAD_USER_TEMP"]=home;
        info.Environment["OMP_NUM_THREADS"]="1";
        if(environment is not null)foreach(var (k,v) in environment)info.Environment[k]=v;
        using var process=Process.Start(info)!;
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(timeout)){process.Kill(true);throw new TimeoutException($"{program} did not finish in {timeout.TotalSeconds:0} s.");}
        process.WaitForExit();string text=output.Result+error.Result;
        File.WriteAllText(Path.Combine(folder,Path.GetFileNameWithoutExtension(program)+".log"),text);
        if(process.ExitCode!=0)throw new InvalidOperationException($"{program} ended with {process.ExitCode}: {Tail(text)}");
        return text;
    }
    public static string Tail(string text)=>text.Length>2000?text[^2000..]:text;
    public static string N(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
}

public sealed class ExternalFreeCadFactAttribute:FactAttribute
{
    public ExternalFreeCadFactAttribute()
    {
        if(Environment.GetEnvironmentVariable(FreeCadTools.FolderVariable) is not {Length:>0} folder||!File.Exists(Path.Combine(folder,"bin","ccx.exe")))
            Skip=$"{FreeCadTools.FolderVariable} names no FreeCAD folder with bin\\ccx.exe.";
        else if(Environment.GetEnvironmentVariable(FreeCadTools.OutputVariable) is not {Length:>0} output||!Directory.Exists(output))
            Skip=$"{FreeCadTools.OutputVariable} names no folder.";
    }
}
