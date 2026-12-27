using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Ava.Parity;

/// <summary>
/// The Avalonia interface ships its own third-party notices (licenses/THIRD-PARTY-NOTICES.Avalonia.md, published as
/// licenses/THIRD-PARTY-NOTICES.md next to Cadoryx.Avalonia.exe), as the WPF interface ships its own: every locked package of the application
/// is listed with its locked version, apart from those that only take part in the build, and the notices of the .NET runtime that NativeAOT
/// compiles into the executables are there.
/// </summary>
public sealed class ThirdPartyNoticesTests
{
    private static string RepositoryPath(string path,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..","..",path);
    /// <summary>
    /// The packages whose files are not shipped: analyzers and build tasks (MessagePackAnalyzer, Avalonia.BuildServices), the wrapper's build
    /// package (OCCT.Wrapper.Essentials), and the NativeAOT compiler and trimmer, whose runtime is listed at the end of the notices.
    /// </summary>
    private static readonly string[] BuildOnly=["MessagePackAnalyzer","OCCT.Wrapper.Essentials","Avalonia.BuildServices","Microsoft.DotNet.ILCompiler","Microsoft.NET.ILLink.Tasks"];

    [Fact]
    public void EveryLockedPackageIsListedOrBuildOnlyAndTheRuntimeNoticesAreThere()
    {
        using var json=JsonDocument.Parse(File.ReadAllText(RepositoryPath("Cadoryx.Avalonia/packages.lock.json")));
        var locked=json.RootElement.GetProperty("dependencies").GetProperty("net11.0").EnumerateObject()
            .Where(p=>p.Value.GetProperty("type").GetString()!="Project").ToDictionary(p=>p.Name,p=>p.Value.GetProperty("resolved").GetString()!,StringComparer.OrdinalIgnoreCase);
        var notices=File.ReadAllLines(RepositoryPath("licenses/THIRD-PARTY-NOTICES.Avalonia.md"));
        var listed=notices.TakeWhile(l=>!l.StartsWith("## ",StringComparison.Ordinal))
            .Where(l=>l.StartsWith("| ",StringComparison.Ordinal)&&!l.StartsWith("| Package",StringComparison.Ordinal))
            .Select(l=>l.Split('|',StringSplitOptions.TrimEntries)).ToDictionary(c=>c[1],c=>(Version:c[2],Licence:c[3],Copyright:c[4]),StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(listed);
        // SkiaSharp's and HarfBuzzSharp's native files for other systems (Linux, macOS, WebAssembly) are locked but not shipped on win-x64.
        static bool OtherSystem(string id)=>id.Contains(".NativeAssets.",StringComparison.Ordinal)&&!id.EndsWith(".NativeAssets.Win32",StringComparison.Ordinal);
        foreach(var (id,version) in locked.Where(p=>!BuildOnly.Contains(p.Key)&&!OtherSystem(p.Key)))
            Assert.Equal((id,version),(id,listed.TryGetValue(id,out var row)?row.Version:"missing"));
        Assert.Empty(listed.Keys.Except(locked.Keys,StringComparer.OrdinalIgnoreCase));
        Assert.All(listed.Values,v=>{Assert.NotEmpty(v.Licence);Assert.NotEmpty(v.Copyright);});
        foreach(var id in new[]{"Avalonia","SkiaSharp","HarfBuzzSharp","Avalonia.Angle.Windows.Natives"})Assert.True(listed.ContainsKey(id),id+" is not listed.");
        // The runtime compiled in: its version is the compiler's, and its own notices close the file.
        var compiler=locked["Microsoft.DotNet.ILCompiler"];
        Assert.Contains(notices,l=>l.StartsWith($"## .NET runtime {compiler} (THIRD-PARTY-NOTICES.TXT",StringComparison.Ordinal));
    }
}
