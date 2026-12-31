using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadoryx.Probes;

// What a probe records about the binaries it really ran on. The wrapper packages ship occt/manifests/*.json with the SHA-256 of every managed, bridge,
// toolkit and dependency file, so a loaded library is accepted only at its manifest runtime_path under the probe's directory and with the listed hash.
internal sealed record ProbeFile([property:JsonPropertyName("name")] string Name,[property:JsonPropertyName("path")] string Path,
    [property:JsonPropertyName("sha256")] string Sha256,[property:JsonPropertyName("kind")] string Kind);

internal static class ProbePayload
{
    private readonly record struct ManifestEntry(string RelativePath,string FullPath,string Sha256,string Kind);

    internal static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    internal static bool IsWrapper(string file)=>file.StartsWith("OCCT.Wrapper.",StringComparison.OrdinalIgnoreCase);

    private static string Home()=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));

    private static List<ManifestEntry> Manifest()
    {
        string home=Home();
        string targetFramework=Environment.Version.Major>=6?"net6.0":"netstandard2.0";
        var byPath=new Dictionary<string,ManifestEntry>(StringComparer.OrdinalIgnoreCase);
        string directory=Path.Combine(home,"occt","manifests");
        foreach(string path in Directory.GetFiles(directory,"*.json").Order(StringComparer.Ordinal))
        {
            using var manifest=JsonDocument.Parse(File.ReadAllText(path));
            foreach(var row in manifest.RootElement.GetProperty("files").EnumerateArray())
            {
                if(row.TryGetProperty("framework",out var fw)&&fw.ValueKind==JsonValueKind.String&&
                    !string.Equals(fw.GetString(),targetFramework,StringComparison.OrdinalIgnoreCase))continue;
                string relative=row.GetProperty("runtime_path").GetString()!.Replace('/',Path.DirectorySeparatorChar);
                string full=Path.GetFullPath(Path.Combine(home,relative));
                byPath[relative]=new ManifestEntry(relative,full,row.GetProperty("sha256").GetString()!,row.GetProperty("kind").GetString()!);
            }
        }
        if(byPath.Count==0)throw new InvalidOperationException("No OCCT.Wrapper manifest is deployed next to the probe.");
        return [..byPath.Values];
    }

    /// <summary>The managed wrapper assemblies deployed next to the probe, checked against the package manifests.</summary>
    internal static ProbeFile[] Managed()=>Manifest().Where(x=>x.Kind=="managed").OrderBy(x=>x.RelativePath,StringComparer.OrdinalIgnoreCase)
        .Select(x=>Check(Path.GetFileName(x.RelativePath),x.FullPath,(x.Sha256,x.Kind))).ToArray();

    /// <summary>The wrapper's native libraries this process loaded, each at its manifest runtime_path under the probe's directory and with the manifest's hash.</summary>
    internal static ProbeFile[] Native()
    {
        var manifest=Manifest().Where(x=>x.Kind!="managed"&&x.Kind!="resource")
            .ToDictionary(x=>Path.GetFileName(x.RelativePath),StringComparer.OrdinalIgnoreCase);
        using var process=Process.GetCurrentProcess();
        var loaded=process.Modules.Cast<ProcessModule>().Where(m=>manifest.ContainsKey(m.ModuleName))
            .OrderBy(m=>m.ModuleName,StringComparer.OrdinalIgnoreCase).ToArray();
        foreach(var module in loaded)
            if(!string.Equals(Path.GetFullPath(module.FileName),manifest[module.ModuleName].FullPath,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A native library was loaded from elsewhere: "+module.FileName);
        if(!loaded.Any(m=>manifest[m.ModuleName].Kind=="bridge"))throw new InvalidOperationException("No native OCCT.Wrapper bridge is loaded.");
        return loaded.Select(m=>{var entry=manifest[m.ModuleName];return Check(m.ModuleName,m.FileName,(entry.Sha256,entry.Kind));}).ToArray();
    }

    /// <summary>True when this process has loaded a wrapper bridge or an OCCT toolkit.</summary>
    internal static bool NativeLoaded()
    {
        using var process=Process.GetCurrentProcess();
        return process.Modules.Cast<ProcessModule>().Any(m=>IsWrapper(m.ModuleName)&&m.ModuleName.EndsWith(".Native.dll",StringComparison.OrdinalIgnoreCase)||
            m.ModuleName.StartsWith("TK",StringComparison.Ordinal)&&m.ModuleName.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The application assemblies next to the probe; each must be byte-identical to the one in the build the probe is told to check.</summary>
    internal static ProbeFile[] Application(string build)
    {
        string self=System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name+".dll";
        var rows=Directory.GetFiles(AppContext.BaseDirectory,"Cadoryx.*.dll").Where(x=>!Path.GetFileName(x).Equals(self,StringComparison.OrdinalIgnoreCase))
            .Select(x=>new ProbeFile(Path.GetFileName(x),x,Hash(x),"application")).OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        if(rows.Length==0)throw new InvalidOperationException("No application assembly is next to the probe.");
        SameAs(rows,build);return rows;
    }

    /// <summary>An independent consumer runs on the native helper layer alone.</summary>
    internal static void RequireNoApplication()
    {
        string self=System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name+".dll";
        foreach(string path in Directory.GetFiles(AppContext.BaseDirectory,"Cadoryx.*.dll"))
            if(Path.GetFileName(path) is var name&&name!="Cadoryx.NativeOcct.dll"&&name!=self)throw new InvalidOperationException("An application assembly is in an independent consumer: "+name);
    }

    /// <summary>Every row must exist with the same hash at the same relative path in the other build directory.</summary>
    internal static void SameAs(IEnumerable<ProbeFile> rows,string build)
    {
        string home=Home();
        foreach(var row in rows)
        {
            string relative=Path.GetRelativePath(home,Path.GetFullPath(row.Path));
            if(Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))
                throw new InvalidOperationException("Payload is outside the probe directory: "+row.Path);
            if(Hash(Path.Combine(build,relative))!=row.Sha256)throw new InvalidOperationException("Payload differs from the build under test: "+relative);
        }
    }

    /// <summary>The executable that hosts the isolated drawing and thread workers in a build: the CLI when it is there, otherwise the desktop program
    /// (which handles its worker arguments before any window or setting).</summary>
    internal static string Worker(string build)
    {
        string cli=Path.Combine(build,"Cadoryx.Cli.exe");
        return File.Exists(cli)?cli:Path.Combine(build,"Cadoryx.wpf.exe");
    }

    private static ProbeFile Check(string name,string path,(string Sha256,string Kind) expected)
    {
        string actual=Hash(path);
        if(!actual.Equals(expected.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("The file does not match its package manifest: "+path);
        return new(name,path,actual,expected.Kind);
    }
}
