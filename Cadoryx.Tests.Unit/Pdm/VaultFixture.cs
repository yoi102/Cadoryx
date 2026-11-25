using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Pdm;

namespace Cadoryx.Tests.Pdm;

/// <summary>A vault in a temporary folder, with helpers that write working files beside it.</summary>
internal sealed class VaultFixture:IDisposable
{
    private readonly TestFiles files=new();
    public CadDocumentStorage Documents { get; }=new();
    public string Root=>files.PathFor("vault");
    public string PathFor(string name)=>files.PathFor(name);
    public Task<VaultStore> CreateAsync(VaultOptions? options=null)=>VaultStore.CreateAsync(Root,"Ada",Documents,options);
    public Task<VaultStore> OpenAsync(VaultOptions? options=null)=>VaultStore.OpenAsync(Root,Documents,options);
    public string Text(string name,string text){var path=PathFor(name);File.WriteAllText(path,text);return path;}
    public async Task<(string Path,DocumentSnapshot Snapshot)> DocumentAsync(string name,DocumentSnapshot? snapshot=null)
    {
        snapshot??=DocumentSnapshot.Create(Path.GetFileNameWithoutExtension(name));var path=PathFor(name);
        await Documents.SaveAsync(snapshot,new MemoryAssetStore(),path);return (path,snapshot);
    }
    /// <summary>A document with a frozen part linked to the exact bytes of another file.</summary>
    public async Task<(string Path,DocumentSnapshot Snapshot)> LinkedAsync(string name,DocumentSnapshot source,string sourcePath)
    {
        var (d,part)=TestDocuments.SinglePart();
        var link=new ExternalPartLink(part,source.Id,DefinitionId.New(),source.StateId,CadoryxHash(sourcePath),@"C:\Somebody\Private\"+Path.GetFileName(sourcePath),null,
            ExternalPartLink.Fingerprint(d,(PartDefinition)d.Definitions[part]));
        return await DocumentAsync(name,d with{ExternalParts=d.ExternalParts.Add(part,link)});
    }
    public static string CadoryxHash(string path)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
    public string Record(long sequence)=>Path.Combine(Root,"journal",sequence.ToString("D9")+".json");
    public string Content(string hash)=>Path.Combine(Root,"content",hash[..2],hash);
    public string Head=>Path.Combine(Root,"head.json");
    public string Manifest=>Path.Combine(Root,VaultStore.ManifestFile);
    /// <summary>Changes the body of a stored record and gives it a matching hash, as an edit by hand with care would.</summary>
    public static void Rewrite(string path,Func<string,string> edit)
    {
        var text=File.ReadAllText(path);const string middle="\",\"body\":";int at=text.IndexOf(middle,StringComparison.Ordinal)+middle.Length;
        var body=edit(text[at..^1]);var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body)));
        File.WriteAllText(path,"{\"sha256\":\""+hash+middle+body+"}");
    }
    public static void Flip(string path,int at=-1)
    {
        var bytes=File.ReadAllBytes(path);at=at<0?bytes.Length/2:at;bytes[at]^=1;File.WriteAllBytes(path,bytes);
    }
    /// <summary>Every file of the vault with its bytes, to prove that nothing was changed.</summary>
    public Dictionary<string,string> Bytes()=>Directory.EnumerateFiles(Root,"*",SearchOption.AllDirectories).Where(p=>Path.GetFileName(p)!="vault.lock")
        .ToDictionary(p=>Path.GetRelativePath(Root,p),CadoryxHash);
    public void Dispose()=>files.Dispose();
}
