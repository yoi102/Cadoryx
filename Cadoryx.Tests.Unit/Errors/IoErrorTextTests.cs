using System.IO.Compression;
using System.Text.Json.Nodes;
using Cadoryx.Db;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Pdm;
using Cadoryx.Tests.Pdm;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;

namespace Cadoryx.Tests.Errors;

/// <summary>
/// Refusals of files, exports and the vault keep their exception type and English text and carry an "IO." message, so the window shows
/// them in its own language; names and numbers are arguments of the translated text.
/// </summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class IoErrorTextTests
{
    private static (string English,string Chinese,string Key) Shown(Exception error)=>
        (InCulture("en-US",()=>CadMessageText.Of(error)),InCulture("zh-CN",()=>CadMessageText.Of(error)),Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key);

    private static void Zip(string path,params (string Name,string Text)[] entries)
    {
        using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
        foreach(var (name,text) in entries){using var writer=new StreamWriter(zip.CreateEntry(name).Open());writer.Write(text);}
    }
    /// <summary>A saved document whose manifest was changed by hand.</summary>
    private static async Task<string> EditedManifestAsync(TestFiles files,Action<JsonObject> edit)
    {
        var path=files.PathFor("edited.cadoryx");
        await new CadDocumentStorage().SaveAsync(DocumentSnapshot.Create("Edited"),new MemoryAssetStore(),path);
        using var zip=ZipFile.Open(path,ZipArchiveMode.Update);
        var entry=zip.GetEntry("manifest.json")!;JsonObject manifest;
        using(var reader=new StreamReader(entry.Open()))manifest=JsonNode.Parse(reader.ReadToEnd())!.AsObject();
        edit(manifest);entry.Delete();
        using(var writer=new StreamWriter(zip.CreateEntry("manifest.json").Open()))writer.Write(manifest.ToJsonString());
        return path;
    }

    [Fact]
    public async Task ADocumentWithoutManifestIsRefusedAsDamagedInChinese()
    {
        using var files=new TestFiles();var path=files.PathFor("broken.cadoryx");
        Zip(path,("notes.txt","not a document"));
        var error=await Assert.ThrowsAsync<InvalidDataException>(()=>new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore()));
        Assert.Equal("Missing manifest.",error.Message);
        Assert.Equal(("Missing manifest.","缺少清单。","IO.MissingManifest"),Shown(error));
    }

    [Fact]
    public async Task AnUnknownContainerOrCapabilityIsRefusedAsUnsupportedInChinese()
    {
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        var container=await EditedManifestAsync(files,m=>m["format"]="Other");
        var unknown=await Assert.ThrowsAsync<NotSupportedException>(()=>storage.LoadAsync(container,new MemoryAssetStore()));
        Assert.Equal(("Unsupported document container.","不支持该文档容器。","IO.UnsupportedDocumentContainer"),Shown(unknown));
        var capability=await EditedManifestAsync(files,m=>m["requiredCapabilities"]!.AsArray().Add("vendor.future.1"));
        var later=await Assert.ThrowsAsync<NotSupportedException>(()=>storage.LoadAsync(capability,new MemoryAssetStore()));
        Assert.Equal(("Required capabilities are unsupported.","不支持所需的能力。","IO.RequiredCapabilitiesUnsupported"),Shown(later));
    }

    [Fact]
    public void ExportsAndTemplatesAreRefusedInChinese()
    {
        using var files=new TestFiles();
        var pdf=Assert.Throws<CadValidationException>(()=>TechnicalDrawingPdf.Write(DocumentSnapshot.Create("No sheets"),files.PathFor("out.pdf")));
        Assert.Equal(("There are no drawing sheets to export.","没有可导出的图纸。","IO.NoDrawingSheetsExport"),Shown(pdf));
        var dxf=Assert.Throws<CadValidationException>(()=>TechnicalDrawingDxf.Write(DocumentSnapshot.Create("No sheets"),files.PathFor("out.dxf")));
        Assert.Equal("IO.NoDrawingSheetsExport",Shown(dxf).Key);
        var template=files.PathFor("empty.cadoryx-template");File.WriteAllText(template,"null");
        var empty=Assert.Throws<InvalidDataException>(()=>DrawingTemplateFile.Read(template));
        Assert.Equal(("Empty drawing template.","图纸模板为空。","IO.EmptyDrawingTemplate"),Shown(empty));
    }

    [Fact]
    public async Task VaultRefusalsNameTheItemAndThePersonInChinese()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var path=f.Text("notes.txt","one");var item=(await vault.AddAsync(path,"Ada")).Item;
        var free=await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,path,"Ada"));
        Assert.Equal(("notes.txt is not checked out.","notes.txt 未被检出。","IO.NotCheckedOut"),Shown(free));
        Assert.Equal(["notes.txt"],Assert.IsType<CadMessage>(free.Data[CadMessage.DataKey]).Arguments);
        var held=(await vault.CheckOutAsync(item.Id,"Ada")).Item.Lock!;
        var other=await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,path,"Bob"));
        string since=held.SinceUtc.ToString("u");
        Assert.Equal(($"notes.txt is checked out by Ada since {since}.",$"notes.txt 自 {since} 起由 Ada 检出。","IO.CheckedOutBySince"),Shown(other));
        var missing=Assert.Throws<CadValidationException>(()=>item.Version(7));
        Assert.Equal(("notes.txt has no version 7.","notes.txt 没有版本 7。","IO.NoVersion"),Shown(missing));
        Assert.Equal(7,Assert.IsType<CadMessage>(missing.Data[CadMessage.DataKey]).Arguments[1]);
    }

    [Fact]
    public void ABusyOrDamagedVaultKeepsItsTypeAndIsTranslated()
    {
        var busy=new VaultBusyException(TimeSpan.FromSeconds(2.5),null);
        Assert.IsAssignableFrom<IOException>(busy);
        Assert.Equal("The vault is in use by another process; gave up after 2.5 s.",busy.Message);
        Assert.Equal("版本库正被另一个进程使用；等待 2.5 秒后已放弃。",Shown(busy).Chinese);
        Assert.Equal(2.5,Assert.IsType<CadMessage>(busy.Data[CadMessage.DataKey]).Arguments[0]);
        var issues=Enumerable.Range(1,4).Select(i=>new VaultIssue("VAULT.TEST",VaultIssueSeverity.Error,$"Issue {i}.")).ToArray();
        var damaged=new VaultDamagedException(issues);
        Assert.Equal("The vault is damaged: Issue 1. Issue 2. Issue 3. (and 1 more)",damaged.Message);
        Assert.Equal(("The vault is damaged: Issue 1. Issue 2. Issue 3. (and 1 more)","版本库已损坏：Issue 1. Issue 2. Issue 3.（另有 1 处）","IO.VaultDamagedMore"),Shown(damaged));
        Assert.Equal("IO.VaultDamaged",Shown(new VaultDamagedException(issues[..1])).Key);
    }
}
