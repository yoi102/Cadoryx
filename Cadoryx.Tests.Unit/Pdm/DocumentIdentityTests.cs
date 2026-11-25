using Cadoryx.Db;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Xunit;

namespace Cadoryx.Tests.Pdm;

public sealed class DocumentIdentityTests
{
    public static TheoryData<string> OldFiles=>[..Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory,"Fixtures"),"*.cadoryx",SearchOption.AllDirectories)
        .Select(p=>Path.GetRelativePath(AppContext.BaseDirectory,p)).Order(StringComparer.Ordinal)];

    /// <summary>Documents of every earlier format keep telling who they are, and reading that changes nothing.</summary>
    [Theory][MemberData(nameof(OldFiles))]
    public async Task OldDocumentsDeclareTheIdentityOfTheirManifest(string file)
    {
        var path=Path.Combine(AppContext.BaseDirectory,file);var before=VaultFixture.CadoryxHash(path);
        var identity=await new CadDocumentStorage().ReadIdentityAsync(path);
        using var zip=System.IO.Compression.ZipFile.OpenRead(path);using var manifest=System.Text.Json.JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
        Assert.Contains(identity.DocumentId.Value.ToString(),manifest.RootElement.GetProperty("documentId").GetRawText());
        Assert.Equal(manifest.RootElement.GetProperty("applicationVersion").GetString(),identity.WriterVersion);
        Assert.Equal(before,VaultFixture.CadoryxHash(path));
    }

    [Fact] public async Task ANewerDocumentIsRefused()
    {
        using var files=new TestFiles();var path=files.PathFor("d.cadoryx");await new CadDocumentStorage().SaveAsync(DocumentSnapshot.Create("D"),new MemoryAssetStore(),path);
        using(var zip=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Update))
        {
            string text;using(var r=new StreamReader(zip.GetEntry("manifest.json")!.Open()))text=r.ReadToEnd();
            zip.GetEntry("manifest.json")!.Delete();using var w=new StreamWriter(zip.CreateEntry("manifest.json").Open());w.Write(text.Replace("cadoryx.core.1","cadoryx.core.99",StringComparison.Ordinal));
        }
        await Assert.ThrowsAsync<NotSupportedException>(()=>new CadDocumentStorage().ReadIdentityAsync(path));
    }
}
