using System.Diagnostics;
using System.Text.Json;
using Cadoryx.Cli;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Pdm;
using Xunit;

namespace Cadoryx.Tests.Pdm;

public sealed class VaultProcessTests
{
    private static Process Start(params string[] args)
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Cadoryx.Cli.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add("vault");foreach(var a in args)start.ArgumentList.Add(a);
        return Process.Start(start)!;
    }
    private static async Task<(int Code,string Output,string Error)> Finish(Process process)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var output=process.StandardOutput.ReadToEndAsync(limit.Token);var error=process.StandardError.ReadToEndAsync(limit.Token);
        try{await process.WaitForExitAsync(limit.Token);return (process.ExitCode,await output,await error);}
        finally{if(!process.HasExited)process.Kill(true);process.Dispose();}
    }
    private static async Task<(int Code,JsonElement Json,string Error)> Cli(params string[] args)
    {
        var output=new StringWriter();var error=new StringWriter();var code=await CadCommandLine.RunAsync(["vault",..args],output,error);
        return (code,output.ToString() is {Length:>0} text&&text.TrimStart()[0] is '{' or '['?JsonDocument.Parse(output.ToString()).RootElement.Clone():default,error.ToString());
    }
    private static string Text(TestFiles files,string name,string text){var path=files.PathFor(name);File.WriteAllText(path,text);return path;}

    [Fact] public async Task ProcessesWriteOneAfterAnotherAndOnlyOneChecksOut()
    {
        using var files=new TestFiles();var root=files.PathFor("vault");var vault=await VaultStore.CreateAsync(root,"Ada",new CadDocumentStorage());
        var shared=(await vault.AddAsync(Text(files,"shared.txt","1"),"Ada")).Item;
        var adds=Enumerable.Range(0,6).Select(i=>Start("add",root,Text(files,$"p{i}.txt","text "+i),"--author","P"+i,"--wait","120"));
        var outs=Enumerable.Range(0,6).Select(i=>Start("checkout",root,"shared.txt","--author","Q"+i,"--wait","120"));
        var processes=adds.Concat(outs).ToArray();Assert.Equal(12,processes.Length);
        var results=await Task.WhenAll(processes.Select(Finish));
        Assert.All(results[..6],r=>Assert.True(r.Code==0,r.Error));
        var winner=Assert.Single(results[6..],r=>r.Code==0);Assert.All(results[6..].Where(r=>r!=winner),r=>Assert.Contains("is checked out by Q",r.Error));
        var read=await vault.ReadAsync();Assert.Equal(7,read.Items.Count);
        Assert.Equal(read.Item(shared.Id).Lock!.Holder,JsonDocument.Parse(winner.Output).RootElement.GetProperty("lock").GetProperty("holder").GetString());
        Assert.Empty((await vault.VerifyAsync()).Issues);
    }

    [Fact] public async Task KilledWritersLeaveASoundVaultAndNoLock()
    {
        using var files=new TestFiles();var root=files.PathFor("vault");var vault=await VaultStore.CreateAsync(root,"Ada",new CadDocumentStorage());
        var big=files.PathFor("big.bin");File.WriteAllBytes(big,new byte[48*1024*1024]);int killed=0;
        for(int i=0;i<12;i++)
        {
            // Every file has its own bytes, so that its content has to be published.
            using(var s=new FileStream(big,FileMode.Open,FileAccess.Write))s.Write(BitConverter.GetBytes(i+1));
            var process=Start("add",root,big,"--name",$"big{i}.bin","--author","P");
            await Task.Delay(60+i*45);
            if(!process.HasExited){process.Kill(true);killed++;}
            await Finish(process);
            var report=await (await VaultStore.OpenAsync(root,new CadDocumentStorage())).VerifyAsync();
            Assert.True(report.IsSound,string.Join("; ",report.Issues));
        }
        Assert.True(killed>0);
        // The lock ended with the processes.
        var fresh=await VaultStore.OpenAsync(root,new CadDocumentStorage(),new(LockWait:TimeSpan.FromSeconds(1)));
        await fresh.AddAsync(Text(files,"after.txt","1"),"Ada");var read=await fresh.ReadAsync();
        foreach(var item in read.Items.Values.Where(i=>i.Name.StartsWith("big",StringComparison.Ordinal)))Assert.Equal(48L*1024*1024,item.Latest.Length);
        Assert.True((await vault.VerifyAsync()).IsSound);
    }

    [Fact] public async Task TheCommandLineCoversTheWorkflow()
    {
        using var files=new TestFiles();var root=files.PathFor("vault");var a=Text(files,"a.txt","one");
        Assert.Equal(0,(await Cli("create",root,"--author","Ada")).Code);
        var added=await Cli("add",root,a,"--author","Ada","--comment","first");Assert.Equal(1,added.Json.GetProperty("version").GetProperty("number").GetInt32());
        Assert.Equal(1,(await Cli("add",root,a)).Code); // the name exists
        var work=files.PathFor("work/a.txt");
        Assert.Equal(0,(await Cli("checkout",root,"a.txt","--author","Ada","--output",work)).Code);
        Assert.Contains("did not change",(await Cli("checkin",root,"a.txt",work,"--author","Ada")).Error);
        File.WriteAllText(work,"two");
        Assert.Contains("not the latest",(await Cli("checkin",root,"a.txt",work,"--author","Ada","--base","2")).Error);
        Assert.Single((await Cli("locks",root)).Json.EnumerateArray());
        Assert.Equal(2,(await Cli("checkin",root,"a.txt",work,"--author","Ada","--base","1")).Json.GetProperty("version").GetProperty("number").GetInt32());
        Assert.Contains("replacement was not requested",(await Cli("get",root,"a.txt","--version","1","--output",work)).Error);
        Assert.Equal(0,(await Cli("get",root,"a.txt","--version","1","--output",work,"--overwrite")).Code);Assert.Equal("one",File.ReadAllText(work));
        Assert.Equal(0,(await Cli("state",root,"a.txt","--version","2","--to","released","--author","Ada")).Code);
        Assert.Equal(1,(await Cli("state",root,"a.txt","--version","2","--to","InWork","--author","Ada")).Code);
        Assert.Equal(0,(await Cli("add",root,Text(files,"d.txt","drawing"),"--author","Ada")).Code);
        Assert.Equal("a.txt 2",(await Cli("relate",root,"d.txt","--version","1","--kind","DrawingOf","--target","a.txt","--target-version","2","--author","Ada")).Json[0].GetProperty("to").GetString());
        Assert.Equal("d.txt 1",(await Cli("where-used",root,"a.txt","--recursive")).Json[0].GetProperty("from").GetString());
        Assert.Empty((await Cli("where-used",root,"a.txt","--version","1")).Json.EnumerateArray());
        Assert.Empty((await Cli("unrelate",root,"d.txt","--version","1","--kind","DrawingOf","--target","a.txt","--target-version","2","--author","Ada")).Json.EnumerateArray());
        Assert.Equal(0,(await Cli("checkout",root,"d.txt","--author","Ada")).Code);
        Assert.Equal(2,(await Cli("release-lock",root,"d.txt","--holder","Ada")).Code);
        Assert.Equal(0,(await Cli("release-lock",root,"d.txt","--holder","Ada","--reason","gone","--author","Bob")).Code);
        Assert.Equal(4,(await Cli("history",root,"a.txt")).Json.GetProperty("records").GetArrayLength());
        Assert.Equal(0,(await Cli("verify",root)).Code);
        foreach(var bad in new[]{new[]{"items"},["frob",root],["add",root],["get",root,"a.txt"],["items",root,"--x"],["state",root,"a.txt","--version","0","--to","Released"],
            ["state",root,"a.txt","--version","1","--to","9"],["items",root,"--wait","-1"],["checkin",root,"a.txt",a,"--base","1","--base","1"]})
            Assert.Equal(2,(await Cli(bad)).Code);
        var content=Directory.EnumerateFiles(Path.Combine(root,"content"),"*",SearchOption.AllDirectories).First();File.AppendAllText(content,"x");
        var damaged=await Cli("verify",root);Assert.Equal(1,damaged.Code);Assert.Contains("VAULT.CONTENT_DAMAGED",damaged.Json.GetRawText());
    }

    [Fact] public async Task ALinkedPartOfARealAssemblyIsFoundInTheVault()
    {
        using var files=new TestFiles();var assets=new MemoryAssetStore();var storage=new CadDocumentStorage();var sourcePath=files.PathFor("source.cadoryx");
        await using var source=new CadDocumentSession(DocumentSnapshot.Create("Source"),assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await source.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Box"));await source.SaveAsync(storage,sourcePath);
        var targetPath=files.PathFor("target.cadoryx");var initial=DocumentSnapshot.Create("Target");
        await using var target=new CadDocumentSession(initial,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        var part=DefinitionId.New();
        await target.ExecuteAsync(ExternalPartCommands.Link(storage,sourcePath,new(initial.Id,[]),part,ComponentSlotId.New(),"Linked",null,targetPath));await target.SaveAsync(storage,targetPath);
        var identity=await storage.ReadIdentityAsync(targetPath);
        Assert.Equal((target.Snapshot.Id,target.Snapshot.StateId),(identity.DocumentId,identity.StateId));
        var external=Assert.Single(identity.ExternalSources);Assert.Equal((source.Snapshot.Id,source.Snapshot.StateId,"source.cadoryx",1),(external.DocumentId,external.StateId,external.FileName,external.Parts));
        var manifest=CadoryxArchive.Manifest(targetPath);Assert.Equal(manifest.ApplicationVersion,identity.WriterVersion);Assert.Equal(manifest.RequiredCapabilities.Order(StringComparer.Ordinal),identity.Capabilities);

        var vault=await VaultStore.CreateAsync(files.PathFor("vault"),"Ada",storage);
        var top=(await vault.AddAsync(targetPath,"Ada")).Item;var used=(await vault.AddAsync(sourcePath,"Ada")).Item;
        var link=Assert.Single(VaultRelations.Contains(await vault.ReadAsync(),top.Id,1));Assert.Equal((VaultLinkStatus.Resolved,new VaultVersionRef(used.Id,1)),(link.Status,link.To!.Value));
        // A changed source is a new version; refreshing the assembly pins that one.
        await vault.CheckOutAsync(used.Id,"Ada");await source.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Translate(20,0,0)),"Second"));await source.SaveAsync(storage,sourcePath);
        Assert.Equal(2,(await vault.CheckInAsync(used.Id,sourcePath,"Ada")).Version.Number);
        await vault.CheckOutAsync(top.Id,"Ada");await target.ExecuteAsync(ExternalPartCommands.Refresh(storage,part,targetPath));await target.SaveAsync(storage,targetPath);
        await vault.CheckInAsync(top.Id,targetPath,"Ada");var read=await vault.ReadAsync();
        Assert.Equal(1,Assert.Single(VaultRelations.Contains(read,top.Id,1)).To!.Value.Version);Assert.Equal(2,Assert.Single(VaultRelations.Contains(read,top.Id,2)).To!.Value.Version);
        Assert.Equal(2,Assert.Single(VaultRelations.WhereUsed(read,used.Id,2)).From.Version);
        // A version taken out opens again with its geometry.
        var old=files.PathFor("old.cadoryx");await vault.GetAsync(used.Id,1,old);using var loaded=await storage.LoadAsync(old,new MemoryAssetStore());Assert.Single(loaded.Snapshot.Bodies);
        Assert.Empty((await vault.VerifyAsync()).Issues);
    }
}
