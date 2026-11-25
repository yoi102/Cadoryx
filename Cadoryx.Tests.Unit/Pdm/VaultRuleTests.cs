using Cadoryx.Db;
using Cadoryx.Pdm;
using Xunit;

namespace Cadoryx.Tests.Pdm;

public sealed class VaultRuleTests
{
    private sealed class Clock(DateTimeOffset now):TimeProvider
    {
        public DateTimeOffset Now=now;
        public override DateTimeOffset GetUtcNow()=>Now=Now.AddSeconds(1);
    }

    [Fact] public async Task VersionsKeepTheirBytesAuthorTimeCommentAndDocumentIdentityAfterReopening()
    {
        using var f=new VaultFixture();var clock=new Clock(new(2026,11,25,8,0,0,TimeSpan.FromHours(9)));
        var vault=await f.CreateAsync(new(Clock:clock));
        var (path,first)=await f.DocumentAsync("bracket.cadoryx");var firstBytes=File.ReadAllBytes(path);
        var added=await vault.AddAsync(path," Ada ","first");
        Assert.Equal("Ada",added.Version.Author);Assert.Empty(added.Notes);
        await vault.CheckOutAsync(added.Item.Id,"Ada");
        var second=first with{Name="Bracket 2",StateId=DocumentStateId.New()};await f.DocumentAsync("bracket.cadoryx",second);
        var changed=await vault.CheckInAsync(added.Item.Id,path,"Ada","second");
        Assert.Equal(2,changed.Version.Number);Assert.Null(changed.Item.Lock);

        var read=await (await f.OpenAsync()).ReadAsync();Assert.Empty(read.Damage);
        var item=read.Item("BRACKET.cadoryx");Assert.Equal(added.Item.Id,item.Id);Assert.Equal(2,item.Versions.Length);
        Assert.Equal((first.Id.Value,first.StateId.Value),(item.Version(1).Document!.DocumentId,item.Version(1).Document!.StateId));
        Assert.Equal(second.StateId.Value,item.Latest.Document!.StateId);
        Assert.Contains("cadoryx.core.1",item.Latest.Document.Capabilities);Assert.Matches(@"^\d+\.\d+\.\d+$",item.Latest.Document.WriterVersion);
        Assert.Equal(("first","second"),(item.Version(1).Comment,item.Latest.Comment));
        Assert.All(item.Versions,v=>Assert.Equal(TimeSpan.Zero,v.TimeUtc.Offset));Assert.Equal(new(2026,11,24,23,0,0,TimeSpan.Zero),new DateTimeOffset(item.Version(1).TimeUtc.Year,item.Version(1).TimeUtc.Month,item.Version(1).TimeUtc.Day,item.Version(1).TimeUtc.Hour,0,0,TimeSpan.Zero));
        Assert.Equal(["item-added","checked-out","version-added"],read.HistoryOf(item.Id).Select(h=>h.Action));
        var output=f.PathFor("out/old.cadoryx");var receipt=await vault.GetAsync(item.Id,1,output);
        Assert.Equal(firstBytes,File.ReadAllBytes(output));Assert.Equal(firstBytes.Length,receipt.Length);
        Assert.Equal(new VaultVerification([],1,2,3,item.Versions.Sum(v=>v.Length)),(await vault.VerifyAsync()) with{Issues=[]});
        Assert.Empty((await vault.VerifyAsync()).Issues);
    }

    [Fact] public async Task OnlyOnePersonHoldsACheckOut()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var item=(await vault.AddAsync(f.Text("notes.txt","one"),"Ada")).Item;
        var copy=f.PathFor("work/notes.txt");
        var receipt=await vault.CheckOutAsync(item.Id,"Ada",copy);Assert.Equal("one",File.ReadAllText(copy));Assert.Equal(1,receipt.Item.Lock!.BaseVersion);
        Assert.Contains("checked out by Ada",(await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckOutAsync(item.Id,"Bob"))).Message);
        Assert.Contains("by you",(await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckOutAsync(item.Id,"ADA"))).Message);
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.CancelCheckOutAsync(item.Id,"Bob"));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.Text("notes.txt","two"),"Bob"));
        // The administrative release needs the holder it saw and a reason, and says who did it.
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.ReleaseLockAsync(item.Id,"Ada","Bob"," "));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.ReleaseLockAsync(item.Id,"Cleo","Bob","left"));
        await vault.ReleaseLockAsync(item.Id,"Ada","Bob","Ada left the company");
        var last=(await vault.ReadAsync()).HistoryOf(item.Id)[^1];
        Assert.Equal(("lock-released","Bob","Ada: Ada left the company"),(last.Action,last.Author,last.Text));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.PathFor("notes.txt"),"Ada"));
        await vault.CheckOutAsync(item.Id,"Bob");Assert.Null((await vault.CancelCheckOutAsync(item.Id,"bob")).Lock);
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.ReleaseLockAsync(item.Id,"Bob","Ada","none"));
    }

    [Fact] public async Task CheckInNeedsAChangeTheLatestBaseTheSameKindOfFileAndTheSameDocument()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var text=f.Text("a.txt","one");var item=(await vault.AddAsync(text,"Ada")).Item;
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.Text("a.txt","two"),"Ada"));
        await vault.CheckOutAsync(item.Id,"Ada");
        Assert.Contains("did not change",(await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.Text("a.txt","one"),"Ada"))).Message);
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.Text("a.csv","two"),"Ada"));
        await vault.CheckInAsync(item.Id,f.Text("a.txt","two"),"Ada");
        await vault.CheckOutAsync(item.Id,"Ada");
        var before=f.Bytes();
        Assert.Contains("not the latest",(await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.Text("a.txt","three"),"Ada",baseVersion:1))).Message);
        Assert.Equal(before,f.Bytes());
        // Older bytes are a real change; the receipt says so.
        Assert.Equal(["The bytes equal version 1."],(await vault.CheckInAsync(item.Id,f.Text("a.txt","one"),"Ada",baseVersion:2)).Notes.ToArray());

        var (document,_)=await f.DocumentAsync("d.cadoryx");var cad=(await vault.AddAsync(document,"Ada")).Item;await vault.CheckOutAsync(cad.Id,"Ada");
        await f.DocumentAsync("d.cadoryx");
        Assert.Contains("another item",(await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(cad.Id,document,"Ada"))).Message);
        File.WriteAllText(document,"not a document");
        Assert.Contains("not a readable",(await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(cad.Id,document,"Ada"))).Message);
        Assert.True((await vault.VerifyAsync()).Issues.IsEmpty);
    }

    [Fact] public async Task ADocumentWhoseStoredBytesAreDamagedIsNotAccepted()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var (path,_)=await f.DocumentAsync("d.cadoryx");
        using(var zip=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Update))
        {
            var entry=zip.Entries.First(e=>e.FullName!="manifest.json");var name=entry.FullName;byte[] bytes;
            using(var s=entry.Open()){using var m=new MemoryStream();s.CopyTo(m);bytes=m.ToArray();}
            bytes[^1]^=1;entry.Delete();using var o=zip.CreateEntry(name).Open();o.Write(bytes);
        }
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(path,"Ada"));
        Assert.Empty((await vault.ReadAsync()).Items);Assert.Empty((await vault.VerifyAsync()).Issues);
    }

    [Fact] public async Task AnExistingDifferentFileIsReplacedOnlyOnRequest()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var item=(await vault.AddAsync(f.Text("a.txt","one"),"Ada")).Item;var output=f.Text("mine.txt","mine");
        await Assert.ThrowsAsync<IOException>(()=>vault.GetAsync(item.Id,1,output));Assert.Equal("mine",File.ReadAllText(output));
        // A refused target leaves no lock behind.
        await Assert.ThrowsAsync<IOException>(()=>vault.CheckOutAsync(item.Id,"Ada",output));Assert.Null((await vault.ReadAsync()).Item(item.Id).Lock);
        Assert.False((await vault.GetAsync(item.Id,1,output,true)).AlreadyThere);Assert.Equal("one",File.ReadAllText(output));
        var time=File.GetLastWriteTimeUtc(output);Assert.True((await vault.GetAsync(item.Id,1,output)).AlreadyThere);Assert.Equal(time,File.GetLastWriteTimeUtc(output));
        foreach(var bad in new[]{Path.Combine(f.Root,"x.txt"),f.Root,"relative.txt",""})
            await Assert.ThrowsAsync<CadValidationException>(()=>vault.GetAsync(item.Id,1,bad,true));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.GetAsync(item.Id,2,output));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(Path.Combine(f.Root,"head.json"),"Ada"));
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.GetDirectoryName(output)!),p=>p.EndsWith(".tmp",StringComparison.Ordinal));
    }

    [Fact] public async Task StatesMoveOnlyForwardAndAReleaseIsSupersededByANewVersion()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var item=(await vault.AddAsync(f.Text("a.txt","1"),"Ada")).Item;
        async Task Next(string text){await vault.CheckOutAsync(item.Id,"Ada");await vault.CheckInAsync(item.Id,f.Text("a.txt",text),"Ada");}
        await Next("2");await Next("3");
        Task Refused(int version,VaultVersionState to)=>Assert.ThrowsAsync<CadValidationException>(()=>vault.SetStateAsync(item.Id,version,to,"Ada"));
        await Refused(2,VaultVersionState.InWork);await Refused(9,VaultVersionState.Released);
        var released=await vault.SetStateAsync(item.Id,2,VaultVersionState.Released,"Ada","approved");
        Assert.Equal(VaultVersionState.Released,released.Version.State);Assert.Null(released.Item.SupersededBy(2));
        await Refused(1,VaultVersionState.Released); // older than the released one
        await Refused(2,VaultVersionState.InWork);await Refused(2,VaultVersionState.Released);
        item=(await vault.SetStateAsync(item.Id,3,VaultVersionState.Released,"Ada")).Item;
        Assert.Equal(3,item.SupersededBy(2));Assert.Null(item.SupersededBy(3));
        await vault.SetStateAsync(item.Id,2,VaultVersionState.Obsolete,"Ada");await vault.SetStateAsync(item.Id,1,VaultVersionState.Obsolete,"Ada");
        await Refused(1,VaultVersionState.InWork);await Refused(2,VaultVersionState.Released);
        await Next("4");var read=(await (await f.OpenAsync()).ReadAsync()).Item(item.Id);
        Assert.Equal([VaultVersionState.Obsolete,VaultVersionState.Obsolete,VaultVersionState.Released,VaultVersionState.InWork],read.Versions.Select(v=>v.State));
        Assert.Contains("InWork → Released: approved",(await vault.ReadAsync()).HistoryOf(item.Id).Select(h=>h.Text));
    }

    [Fact] public async Task DeclaredRelationsArePinnedToVersionsAndFixedByRelease()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        async Task<Guid> Add(string name)=>(await vault.AddAsync(f.Text(name,name),"Ada")).Item.Id;
        Guid top=await Add("top.txt"),sub=await Add("sub.txt"),part=await Add("part.txt"),drawing=await Add("drawing.pdf");
        VaultVersionRef At(Guid id,int version=1)=>new(id,version);
        await vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(sub),"Ada");
        await vault.AddRelationAsync(At(sub),VaultRelationKind.Uses,At(part),"Ada");
        await vault.AddRelationAsync(At(drawing),VaultRelationKind.DrawingOf,At(part),"Ada");
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(sub),"Ada")); // duplicate
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(part),VaultRelationKind.Uses,At(top),"Ada")); // cycle
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(part),VaultRelationKind.Uses,At(part),"Ada"));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(part,2),"Ada"));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(top),(VaultRelationKind)9,At(part),"Ada"));
        var read=await vault.ReadAsync();
        Assert.Equal([At(sub)],VaultRelations.Contains(read,top,1).Select(l=>l.To!.Value));
        Assert.Equal([(1,At(sub)),(2,At(part))],VaultRelations.Contains(read,top,1,true).Select(l=>(l.Depth,l.To!.Value)));
        Assert.Equal(new[]{At(sub),At(drawing)}.ToHashSet(),VaultRelations.WhereUsed(read,part,1).Select(l=>l.From).ToHashSet());
        Assert.Contains(VaultRelations.WhereUsed(read,part,1,true),l=>l.From==At(top)&&l.Depth==2);
        // A new version of the part is another version: nothing refers to it.
        await vault.CheckOutAsync(part,"Ada");await vault.CheckInAsync(part,f.Text("part.txt","changed"),"Ada");read=await vault.ReadAsync();
        Assert.Empty(VaultRelations.WhereUsed(read,part,2));Assert.Equal(2,VaultRelations.WhereUsed(read,part,1).Count);
        Assert.Empty(VaultRelations.Contains(read,part,1));
        // A check-out by another person protects the relations, and a release fixes them.
        await vault.CheckOutAsync(top,"Ada");
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.RemoveRelationAsync(At(top),VaultRelationKind.Uses,At(sub),"Bob"));
        await vault.CancelCheckOutAsync(top,"Ada");
        Assert.Equal(["Uses sub.txt version 1, which is InWork."],(await vault.SetStateAsync(top,1,VaultVersionState.Released,"Ada")).Notes.ToArray());
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.RemoveRelationAsync(At(top),VaultRelationKind.Uses,At(sub),"Ada"));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(part,2),"Ada"));
        await vault.RemoveRelationAsync(At(sub),VaultRelationKind.Uses,At(part),"Bob");
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.RemoveRelationAsync(At(sub),VaultRelationKind.Uses,At(part),"Ada"));
        await vault.SetStateAsync(part,1,VaultVersionState.Obsolete,"Ada");
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddRelationAsync(At(sub),VaultRelationKind.Uses,At(part),"Ada"));
        Assert.Empty((await vault.VerifyAsync()).Issues);
    }

    [Fact] public async Task ALinkStoredInADocumentIsMatchedOnlyWithTheExactSourceBytes()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        var (sourcePath,source)=await f.DocumentAsync("screw.cadoryx");var (assemblyPath,_)=await f.LinkedAsync("assembly.cadoryx",source,sourcePath);
        var assembly=await vault.AddAsync(assemblyPath,"Ada");
        Assert.Equal(["The exact bytes of the external source screw.cadoryx are not in the vault."],assembly.Notes.ToArray());
        var missing=Assert.Single(VaultRelations.Contains(await vault.ReadAsync(),assembly.Item.Id,1));
        Assert.Equal((VaultLinkStatus.NotInVault,VaultLinkOrigin.Document,"screw.cadoryx"),(missing.Status,missing.Origin,missing.SourceName!));
        // The folder recorded in the document is not copied into the vault.
        Assert.DoesNotContain("Somebody",File.ReadAllText(f.Record(1)));
        var screw=await vault.AddAsync(sourcePath,"Ada");var read=await vault.ReadAsync();
        var link=Assert.Single(VaultRelations.Contains(read,assembly.Item.Id,1));
        Assert.Equal((VaultLinkStatus.Resolved,new VaultVersionRef(screw.Item.Id,1)),(link.Status,link.To!.Value));
        Assert.Equal(assembly.Item.Id,Assert.Single(VaultRelations.WhereUsed(read,screw.Item.Id,1)).From.ItemId);
        // It is the author's document that says so: it cannot be removed by hand.
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.RemoveRelationAsync(new(assembly.Item.Id,1),VaultRelationKind.Uses,new(screw.Item.Id,1),"Ada"));
        await vault.CheckOutAsync(screw.Item.Id,"Ada");await f.DocumentAsync("screw.cadoryx",source with{StateId=DocumentStateId.New()});
        await vault.CheckInAsync(screw.Item.Id,sourcePath,"Ada");read=await vault.ReadAsync();
        Assert.Equal(1,Assert.Single(VaultRelations.Contains(read,assembly.Item.Id,1)).To!.Value.Version);Assert.Empty(VaultRelations.WhereUsed(read,screw.Item.Id,2));
        // The same bytes in a second item: both are listed and neither is chosen.
        var copy=await vault.AddAsync((await CopyAsync()),"Ada",name:"copy.cadoryx");Assert.Contains("screw.cadoryx holds the same document identity.",copy.Notes);
        Assert.Equal([VaultLinkStatus.SeveralMatches,VaultLinkStatus.SeveralMatches],VaultRelations.Contains(await vault.ReadAsync(),assembly.Item.Id,1).Select(l=>l.Status));
        async Task<string> CopyAsync(){var path=f.PathFor("first.cadoryx");await vault.GetAsync(screw.Item.Id,1,path);return path;}
    }

    [Theory]
    [InlineData("")][InlineData("   ")][InlineData("a\nb")]
    public async Task AnAuthorIsRequired(string author)
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();var path=f.Text("a.txt","1");
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(path,author));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(path,new string('x',129)));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(path,"Ada",new string('x',4001)));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(path,"Ada","bell\a"));
        Assert.Empty((await vault.ReadAsync()).Items);
    }

    [Theory]
    [InlineData("../a.txt")][InlineData("a/b.txt")][InlineData("a\\b.txt")][InlineData("CON.txt")][InlineData("com1.txt")][InlineData(" a.txt")][InlineData("a.txt.")]
    [InlineData("a?.txt")][InlineData(".txt")][InlineData("b.csv")]
    public async Task ItemNamesAreOnePortableFileName(string name)
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(f.Text("a.txt","1"),"Ada",name:name));
    }

    [Fact] public async Task NamesAreUniqueAndLimitsAreKept()
    {
        using var f=new VaultFixture();var limits=new VaultLimits(MaxFileBytes:4,MaxItems:2,MaxVersionsPerItem:2);
        var vault=await f.CreateAsync(new(Limits:limits));
        var item=(await vault.AddAsync(f.Text("a.txt","1"),"Ada")).Item;
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(f.Text("A.TXT","2"),"Ada"));
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(f.Text("b.txt","12345"),"Ada"));
        await vault.AddAsync(f.Text("b.txt",""),"Ada");
        await Assert.ThrowsAsync<CadValidationException>(()=>vault.AddAsync(f.Text("c.txt","1"),"Ada"));
        await vault.CheckOutAsync(item.Id,"Ada");await vault.CheckInAsync(item.Id,f.Text("a.txt","2"),"Ada");
        await vault.CheckOutAsync(item.Id,"Ada");await Assert.ThrowsAsync<CadValidationException>(()=>vault.CheckInAsync(item.Id,f.Text("a.txt","3"),"Ada"));
        Assert.Empty((await vault.VerifyAsync()).Issues);
        await Assert.ThrowsAsync<CadValidationException>(()=>f.OpenAsync(new(Limits:new(MaxItems:0))));
        await Assert.ThrowsAsync<CadValidationException>(()=>f.OpenAsync(new(LockWait:TimeSpan.FromDays(1))));
        await Assert.ThrowsAsync<CadValidationException>(()=>VaultStore.OpenAsync("relative",f.Documents));
    }

    [Fact] public async Task AVaultIsCreatedOnlyInAnEmptyFolder()
    {
        using var f=new VaultFixture();Directory.CreateDirectory(f.Root);File.WriteAllText(Path.Combine(f.Root,"mine.txt"),"x");
        await Assert.ThrowsAsync<CadValidationException>(()=>f.CreateAsync());
        Assert.Equal(["mine.txt"],Directory.EnumerateFileSystemEntries(f.Root).Select(p=>Path.GetFileName(p)!));
        await Assert.ThrowsAsync<FileNotFoundException>(()=>f.OpenAsync());
        File.Delete(Path.Combine(f.Root,"mine.txt"));await f.CreateAsync();
        await Assert.ThrowsAsync<CadValidationException>(()=>f.CreateAsync());
        // An interrupted creation is finished by the next one.
        File.Delete(f.Manifest);await f.CreateAsync();Assert.Empty((await (await f.OpenAsync()).VerifyAsync()).Issues);
    }
}
