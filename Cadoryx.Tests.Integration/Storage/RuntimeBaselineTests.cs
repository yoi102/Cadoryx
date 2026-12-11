using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Xunit;

namespace Cadoryx.Tests.Storage;

/// <summary>The runtime baseline shipped with the app (and checked by the installer script) states what the code really writes.</summary>
public sealed class RuntimeBaselineTests
{
    private static string RepositoryPath(string relative,[CallerFilePath] string source="")=>
        Path.Combine(Path.GetDirectoryName(source)!,"..","..",relative);

    [Fact]
    public void TheBaselineStatesTheVersionsTheCodeWrites()
    {
        using var baseline=JsonDocument.Parse(File.ReadAllText(RepositoryPath("Cadoryx.wpf/runtime-baseline.json")));var root=baseline.RootElement;
        Assert.Equal(CadDocumentStorage.NewestWriterVersion,root.GetProperty("documentWriterVersion").GetString());
        // No version declared for a newer capability was forgotten.
        var declared=typeof(ExtendedModelingCapability).GetFields(BindingFlags.Public|BindingFlags.Static)
            .Where(f=>f.IsLiteral&&f.Name.EndsWith("Version",StringComparison.Ordinal)).Select(f=>Version.Parse((string)f.GetRawConstantValue()!)).ToArray();
        Assert.NotEmpty(declared);Assert.Equal(declared.Max(),Version.Parse(CadDocumentStorage.NewestWriterVersion));
        Assert.Equal(CadSectionMigrationRegistry.CurrentFormats.ToDictionary(f=>f.Key,f=>f.Value.Version),
            root.GetProperty("sectionVersions").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetInt32()));
        var wrapper=Regex.Match(File.ReadAllText(RepositoryPath("Directory.Build.props")),"<OcctWrapperVersion>(.+?)</OcctWrapperVersion>").Groups[1].Value;
        Assert.Equal(wrapper,root.GetProperty("occtWrapperPackage").GetString());
        var messagePack=Regex.Match(File.ReadAllText(RepositoryPath("Cadoryx.IO/Cadoryx.IO.csproj")),"Include=\"MessagePack\"\\s+Version=\"([^\"]+)\"").Groups[1].Value;
        Assert.Equal(messagePack,root.GetProperty("messagePackPackage").GetString());
    }

    [Fact]
    public void TheInstallerTakesItsVersionFromTheBaseline()
    {
        var script=File.ReadAllText(RepositoryPath("scripts/build-installer.ps1"));
        Assert.DoesNotMatch(@"\$Version\s*=\s*'\d",script);
        Assert.Contains("Cadoryx.wpf/runtime-baseline.json",script);
        // An MSI version has three parts.
        Assert.Matches(@"^\d+\.\d+\.\d+$",CadDocumentStorage.NewestWriterVersion);
    }
}
