using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests.Storage;

/// <summary>
/// Warnings are errors in every project, but NuGet's audit warnings (NU1901–NU1904, a known vulnerability of low to critical severity) stay
/// warnings (2026-12-14): an advisory published after a commit must not make the restore of that commit fail. The audit itself is not turned off.
/// </summary>
public sealed class PackageAuditSettingsTests
{
    private static string RepositoryPath(string path,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..","..",path);
    private static readonly string[] Audit=["NU1901","NU1902","NU1903","NU1904"];

    [Fact]
    public void AuditWarningsStayWarningsAndTheAuditStaysOn()
    {
        var props=XDocument.Load(RepositoryPath("Directory.Build.props"));
        string Property(string name)=>string.Concat(props.Descendants(name).Select(e=>e.Value));
        Assert.Equal("true",Property("TreatWarningsAsErrors"));
        var notErrors=Property("WarningsNotAsErrors").Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        Assert.Contains("$(WarningsNotAsErrors)",notErrors);
        Assert.All(Audit,code=>Assert.Contains(code,notErrors));
        // Nothing hides the findings: neither the shared properties nor a product project turns the audit off or silences its warnings.
        // (Only the product folders at the top are read: the repository also holds the artifacts junction and other worktrees.)
        var projects=Directory.EnumerateDirectories(RepositoryPath("."),"Cadoryx*",SearchOption.TopDirectoryOnly)
            .SelectMany(d=>Directory.EnumerateFiles(d,"*.csproj",SearchOption.TopDirectoryOnly)).ToArray();
        Assert.NotEmpty(projects);
        foreach(var file in projects.Prepend(RepositoryPath("Directory.Build.props")))
        {
            var text=File.ReadAllText(file);
            Assert.DoesNotContain("<NuGetAudit>false",text,StringComparison.OrdinalIgnoreCase);
            Assert.All(Audit,code=>Assert.DoesNotMatch($"<NoWarn>[^<]*{code}",text));
        }
    }
}
