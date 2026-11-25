using Cadoryx.Db;
using Cadoryx.Pdm;
using Xunit;

namespace Cadoryx.Tests.Pdm;

/// <summary>Damage is found, named and left as it is; an interrupted change is either complete or absent.</summary>
public sealed class VaultDamageTests
{
    /// <summary>Records: 1 add a, 2 add b, 3 check out a, 4 check in a, 5 release a 1.</summary>
    private static async Task<(VaultStore Vault,Guid A,Guid B)> FilledAsync(VaultFixture f)
    {
        var vault=await f.CreateAsync();
        var a=(await vault.AddAsync(f.Text("a.txt","one"),"Ada")).Item.Id;var b=(await vault.AddAsync(f.Text("b.txt","bee"),"Ada")).Item.Id;
        await vault.CheckOutAsync(a,"Ada");await vault.CheckInAsync(a,f.Text("a.txt","two"),"Ada");await vault.SetStateAsync(a,1,VaultVersionState.Released,"Ada");
        Assert.Empty((await vault.VerifyAsync()).Issues);return (vault,a,b);
    }
    private static async Task RefusesChangesAsync(VaultFixture f,VaultStore vault)
    {
        var before=f.Bytes();var item=(await vault.ReadAsync()).Items.Values.FirstOrDefault();
        await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.AddAsync(f.Text("new.txt","new"),"Ada"));
        if(item is not null)await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.CheckOutAsync(item.Id,"Zoe"));
        Assert.Equal(before,f.Bytes());
    }

    [Fact] public async Task ChangedContentIsNotHandedOutAndNotRepaired()
    {
        using var f=new VaultFixture();var (vault,a,_)=await FilledAsync(f);
        var one=(await vault.ReadAsync()).Item(a).Version(1);VaultFixture.Flip(f.Content(one.Sha256));
        var output=f.PathFor("out.txt");
        Assert.Equal("VAULT.CONTENT_DAMAGED",(await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.GetAsync(a,1,output))).Issues.Single().Code);
        Assert.False(File.Exists(output));
        var report=await vault.VerifyAsync();Assert.False(report.IsSound);
        var issue=Assert.Single(report.Issues);Assert.Equal("VAULT.CONTENT_DAMAGED",issue.Code);Assert.Contains("a.txt version 1",issue.Message);
        // Checking in the same good bytes again must not silently put them back, nor count as stored.
        var before=f.Bytes();
        await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.AddAsync(f.Text("again.txt","one"),"Ada"));Assert.Equal(before,f.Bytes());
        // Other versions stay usable.
        await vault.GetAsync(a,2,output);Assert.Equal("two",File.ReadAllText(output));
    }

    [Fact] public async Task MissingContentIsNotRepairedByTheSameBytes()
    {
        using var f=new VaultFixture();var (vault,a,_)=await FilledAsync(f);
        var one=(await vault.ReadAsync()).Item(a).Version(1);File.Delete(f.Content(one.Sha256));
        Assert.Equal("VAULT.CONTENT_MISSING",(await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.GetAsync(a,1,f.PathFor("out.txt")))).Issues.Single().Code);
        Assert.Equal("VAULT.CONTENT_MISSING",Assert.Single((await vault.VerifyAsync()).Issues).Code);
        await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.AddAsync(f.Text("again.txt","one"),"Ada"));
        Assert.False(File.Exists(f.Content(one.Sha256)));
        File.WriteAllText(f.Content(one.Sha256),"on");Assert.Equal("VAULT.CONTENT_DAMAGED",Assert.Single((await vault.VerifyAsync()).Issues).Code);
    }

    [Theory]
    [InlineData("flip")][InlineData("truncate")][InlineData("empty")][InlineData("missing")][InlineData("swap")][InlineData("foreign")][InlineData("unknown-field")]
    [InlineData("unknown-kind")][InlineData("illegal-state")][InlineData("number")][InlineData("author")][InlineData("huge")][InlineData("null-content")]
    public async Task ADamagedRecordStopsReadingThereAndBlocksChanges(string damage)
    {
        using var f=new VaultFixture();var (old,a,_)=await FilledAsync(f);int at=2;
        switch(damage)
        {
            case "flip":VaultFixture.Flip(f.Record(2));break;
            case "truncate":File.WriteAllBytes(f.Record(2),File.ReadAllBytes(f.Record(2))[..^20]);break;
            case "empty":File.WriteAllBytes(f.Record(2),[]);break;
            case "missing":File.Delete(f.Record(2));break;
            case "swap":File.Move(f.Record(2),f.Record(99));File.Move(f.Record(3),f.Record(2));File.Move(f.Record(99),f.Record(3));break;
            case "foreign":
                using(var other=new VaultFixture()){await FilledAsync(other);File.Copy(other.Record(2),f.Record(2),true);}break;
            case "unknown-field":VaultFixture.Rewrite(f.Record(2),b=>b[..^1]+",\"extra\":1}");break;
            case "unknown-kind":VaultFixture.Rewrite(f.Record(2),b=>b.Replace("item-added","item-removed",StringComparison.Ordinal));break;
            case "illegal-state":at=5;VaultFixture.Rewrite(f.Record(5),b=>b.Replace("\"to\":\"Released\"","\"to\":\"InWork\"",StringComparison.Ordinal));break;
            case "number":at=4;VaultFixture.Rewrite(f.Record(4),b=>b.Replace("\"number\":2","\"number\":3",StringComparison.Ordinal));break;
            case "author":at=3;VaultFixture.Rewrite(f.Record(3),b=>b.Replace("\"author\":\"Ada\"","\"author\":\"\"",StringComparison.Ordinal));break;
            case "huge":using(var s=File.OpenWrite(f.Record(2)))s.SetLength(5L*1024*1024);break;
            case "null-content":VaultFixture.Rewrite(f.Record(2),b=>System.Text.RegularExpressions.Regex.Replace(b,"\"content\":\\{[^}]*\\}","\"content\":null"));break;
        }
        var vault=await f.OpenAsync();var read=await vault.ReadAsync();
        var issue=Assert.Single(read.Damage);Assert.Equal(at-1,read.RecordCount);Assert.Equal($"journal/{at:D9}.json",issue.Path);
        Assert.Equal(damage=="missing"?"VAULT.RECORD_MISSING":"VAULT.RECORD",issue.Code);
        Assert.False((await vault.VerifyAsync()).IsSound);Assert.False((await old.VerifyAsync()).IsSound);
        await RefusesChangesAsync(f,vault);
        // What was recorded before the damage can still be taken out.
        await vault.GetAsync(a,1,f.PathFor("rescued.txt"));Assert.Equal("one",File.ReadAllText(f.PathFor("rescued.txt")));
    }

    [Fact] public async Task RecordsMissingAtTheEndAreNoticed()
    {
        using var f=new VaultFixture();var (old,_,_)=await FilledAsync(f);File.Delete(f.Record(5));
        var vault=await f.OpenAsync();Assert.Equal("VAULT.RECORD_MISSING",Assert.Single((await vault.ReadAsync()).Damage).Code);await RefusesChangesAsync(f,vault);
        Assert.Equal("VAULT.JOURNAL_REPLACED",Assert.Single((await old.ReadAsync()).Damage).Code);await RefusesChangesAsync(f,old);
    }

    [Theory]
    [InlineData("missing")][InlineData("flip")][InlineData("other-hash")][InlineData("ahead")][InlineData("other-vault")]
    public async Task ADamagedHeadBlocksChanges(string damage)
    {
        using var f=new VaultFixture();await FilledAsync(f);
        switch(damage)
        {
            case "missing":File.Delete(f.Head);break;
            case "flip":VaultFixture.Flip(f.Head);break;
            case "other-hash":VaultFixture.Rewrite(f.Head,b=>System.Text.RegularExpressions.Regex.Replace(b,"[0-9a-f]{64}",new string('0',64)));break;
            case "ahead":VaultFixture.Rewrite(f.Head,b=>b.Replace("\"count\":5","\"count\":7",StringComparison.Ordinal));break;
            case "other-vault":using(var other=new VaultFixture()){await FilledAsync(other);File.Copy(other.Head,f.Head,true);}break;
        }
        var vault=await f.OpenAsync();Assert.Single((await vault.ReadAsync()).Damage);Assert.False((await vault.VerifyAsync()).IsSound);await RefusesChangesAsync(f,vault);
    }

    [Fact] public async Task AHeadThatIsBehindIsCompletedByTheNextChange()
    {
        using var f=new VaultFixture();var (_,a,_)=await FilledAsync(f);
        var before=File.ReadAllBytes(f.Head);var vault=await f.OpenAsync();await vault.CheckOutAsync(a,"Ada");File.WriteAllBytes(f.Head,before);
        var again=await f.OpenAsync();Assert.NotNull((await again.ReadAsync()).Item(a).Lock);
        var report=await again.VerifyAsync();Assert.True(report.IsSound);Assert.Equal(["VAULT.HEAD_BEHIND"],report.Issues.Select(i=>i.Code));
        await again.CancelCheckOutAsync(a,"Ada");Assert.Empty((await again.VerifyAsync()).Issues);
    }

    [Fact] public async Task ManifestsThatAreDamagedOrNewerAreRefused()
    {
        using var f=new VaultFixture();var (vault,_,_)=await FilledAsync(f);var good=File.ReadAllBytes(f.Manifest);
        VaultFixture.Flip(f.Manifest);await Assert.ThrowsAsync<VaultDamagedException>(()=>f.OpenAsync());Assert.False((await vault.VerifyAsync()).IsSound);
        foreach(var (from,to) in new[]{("\"schemaVersion\":1","\"schemaVersion\":2"),("[\"cadoryx.vault.1\"]","[\"cadoryx.vault.1\",\"cadoryx.vault-next.1\"]"),("Cadoryx.Vault","Another.Vault")})
        {
            File.WriteAllBytes(f.Manifest,good);VaultFixture.Rewrite(f.Manifest,b=>b.Replace(from,to,StringComparison.Ordinal));
            await Assert.ThrowsAsync<NotSupportedException>(()=>f.OpenAsync());
        }
        // Data without its declaration: the manifest must name the capability of this format.
        File.WriteAllBytes(f.Manifest,good);VaultFixture.Rewrite(f.Manifest,b=>b.Replace("[\"cadoryx.vault.1\"]","[]",StringComparison.Ordinal));
        await Assert.ThrowsAsync<VaultDamagedException>(()=>f.OpenAsync());
        // A manifest that was exchanged for another valid one does not fit the journal.
        File.WriteAllBytes(f.Manifest,good);VaultFixture.Rewrite(f.Manifest,b=>b.Replace("\"createdBy\":\"Ada\"","\"createdBy\":\"Eve\"",StringComparison.Ordinal));
        Assert.NotEmpty((await (await f.OpenAsync()).ReadAsync()).Damage);
        await Assert.ThrowsAsync<VaultDamagedException>(()=>vault.ReadAsync());
        File.WriteAllBytes(f.Manifest,good);Assert.Empty((await (await f.OpenAsync()).VerifyAsync()).Issues);
        Directory.Delete(Path.Combine(f.Root,"staging"));await Assert.ThrowsAsync<VaultDamagedException>(()=>f.OpenAsync());
    }

    [Fact] public async Task StrayFilesAreReportedAndKept()
    {
        using var f=new VaultFixture();var (vault,_,_)=await FilledAsync(f);
        var stray=new string('a',64);Directory.CreateDirectory(Path.GetDirectoryName(f.Content(stray))!);
        File.WriteAllText(f.Content(stray),"x");File.WriteAllText(Path.Combine(f.Root,"readme.txt"),"x");File.WriteAllText(Path.Combine(f.Root,"staging","x.tmp"),"x");
        var report=await vault.VerifyAsync();Assert.True(report.IsSound);
        Assert.Equal(["VAULT.CONTENT_UNREFERENCED","VAULT.STAGING","VAULT.UNKNOWN_FILE"],report.Issues.Select(i=>i.Code).Order());
        File.Copy(f.Record(5),f.Record(8));report=await vault.VerifyAsync();Assert.False(report.IsSound);Assert.Contains(report.Issues,i=>i.Code=="VAULT.RECORD_STRAY");
        Assert.True(File.Exists(f.Content(stray)));
    }

    [Fact] public async Task ARecordedIdentityThatIsNotTheOneInTheFileIsReported()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();var (path,d)=await f.DocumentAsync("d.cadoryx");await vault.AddAsync(path,"Ada");
        // Edited with a matching record hash and head.
        VaultFixture.Rewrite(f.Record(1),b=>b.Replace(d.StateId.Value.ToString(),Guid.NewGuid().ToString(),StringComparison.Ordinal));
        var hash=File.ReadAllText(f.Record(1)).Substring(11,64);
        VaultFixture.Rewrite(f.Head,b=>System.Text.RegularExpressions.Regex.Replace(b,"[0-9a-f]{64}",hash));
        var report=await (await f.OpenAsync()).VerifyAsync();Assert.Equal("VAULT.IDENTITY",Assert.Single(report.Issues).Code);Assert.False(report.IsSound);
        Assert.False((await vault.VerifyAsync()).IsSound);
    }

    [Theory]
    [InlineData("content-staged",false)][InlineData("content-published",false)][InlineData("record-published",true)]
    public async Task AnInterruptedCheckInIsCompleteOrAbsent(string point,bool complete)
    {
        using var f=new VaultFixture();var (vault,a,_)=await FilledAsync(f);await vault.CheckOutAsync(a,"Ada");
        vault.Fault=p=>{if(p==point)throw new OperationCanceledException(point);};
        var path=f.Text("a.txt","three");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>vault.CheckInAsync(a,path,"Ada"));
        var again=await f.OpenAsync();var item=(await again.ReadAsync()).Item(a);
        Assert.Equal(complete?3:2,item.Versions.Length);Assert.Equal(!complete,item.Lock is not null);
        Assert.True((await again.VerifyAsync()).IsSound);
        if(!complete)item=(await again.CheckInAsync(a,path,"Ada")).Item;
        Assert.Equal(3,item.Versions.Length);await again.GetAsync(a,3,f.PathFor("three.txt"));Assert.Equal("three",File.ReadAllText(f.PathFor("three.txt")));
        await again.CheckOutAsync(a,"Ada");Assert.True((await again.VerifyAsync()).Issues.IsEmpty);
    }
}
