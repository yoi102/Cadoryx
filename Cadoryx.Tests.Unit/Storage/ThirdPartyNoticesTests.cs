using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Storage;

/// <summary>The shipped notices list every locked package of the application with its locked version, apart from those that only take part in the build.</summary>
public sealed class ThirdPartyNoticesTests
{
    private static string RepositoryPath(string path,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..","..",path);
    private static readonly string[] BuildOnly=["MessagePackAnalyzer","OCCT.Wrapper.Essentials"];

    [Fact]
    public void EveryLockedPackageIsListedOrBuildOnly()
    {
        using var json=JsonDocument.Parse(File.ReadAllText(RepositoryPath("Cadoryx.wpf/packages.lock.json")));
        var locked=json.RootElement.GetProperty("dependencies").GetProperty("net11.0-windows7.0").EnumerateObject()
            .Where(p=>p.Value.GetProperty("type").GetString()!="Project").ToDictionary(p=>p.Name,p=>p.Value.GetProperty("resolved").GetString()!,StringComparer.OrdinalIgnoreCase);
        var listed=File.ReadLines(RepositoryPath("licenses/THIRD-PARTY-NOTICES.md"))
            .TakeWhile(l=>!l.StartsWith("## ",StringComparison.Ordinal))
            .Where(l=>l.StartsWith("| ",StringComparison.Ordinal)&&!l.StartsWith("| Package",StringComparison.Ordinal))
            .Select(l=>l.Split('|',StringSplitOptions.TrimEntries)).ToDictionary(c=>c[1],c=>(Version:c[2],Licence:c[3],Copyright:c[4]),StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(listed);
        foreach(var (id,version) in locked.Where(p=>!BuildOnly.Contains(p.Key)))Assert.Equal((id,version),(id,listed.TryGetValue(id,out var row)?row.Version:"missing"));
        Assert.Empty(listed.Keys.Except(locked.Keys,StringComparer.OrdinalIgnoreCase));
        Assert.All(listed.Values,v=>{Assert.NotEmpty(v.Licence);Assert.NotEmpty(v.Copyright);});
    }
}
