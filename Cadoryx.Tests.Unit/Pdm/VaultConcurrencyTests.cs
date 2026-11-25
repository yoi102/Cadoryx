using System.Diagnostics;
using Cadoryx.Db;
using Cadoryx.Pdm;
using Xunit;

namespace Cadoryx.Tests.Pdm;

public sealed class VaultConcurrencyTests
{
    [Fact] public async Task ParallelWritersKeepOneUnbrokenJournal()
    {
        using var f=new VaultFixture();await f.CreateAsync();const int writers=6,each=8;
        using var stop=new CancellationTokenSource();
        // Readers never see damage while others write.
        var reader=Task.Run(async()=>{int reads=0;var vault=await f.OpenAsync();while(!stop.IsCancellationRequested){Assert.Empty((await vault.ReadAsync()).Damage);Assert.Empty((await (await f.OpenAsync()).ReadAsync()).Damage);reads++;}return reads;});
        await Task.WhenAll(Enumerable.Range(0,writers).Select(w=>Task.Run(async()=>
        {
            var vault=await f.OpenAsync(new(LockWait:TimeSpan.FromMinutes(2)));
            for(int i=0;i<each;i++)await vault.AddAsync(f.Text($"w{w}-{i}.txt",$"{w} {i%3}"),"Writer "+w);
        })));
        stop.Cancel();Assert.True(await reader>0);
        var last=await f.OpenAsync();var read=await last.ReadAsync();Assert.Equal(writers*each,read.Items.Count);Assert.Equal(writers*each,read.RecordCount);
        Assert.Empty((await last.VerifyAsync()).Issues);
        Assert.Equal(writers*3,Directory.EnumerateFiles(Path.Combine(f.Root,"content"),"*",SearchOption.AllDirectories).Count());
    }

    [Fact] public async Task OnlyOneOfManyCheckOutsSucceeds()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();var id=(await vault.AddAsync(f.Text("a.txt","1"),"Ada")).Item.Id;
        for(int round=0;round<5;round++)
        {
            var results=await Task.WhenAll(Enumerable.Range(0,8).Select(n=>Task.Run(async()=>
            {
                var own=await f.OpenAsync(new(LockWait:TimeSpan.FromMinutes(2)));
                try{await own.CheckOutAsync(id,"Person "+n);return n;}catch(CadValidationException){return -1;}
            })));
            var winner=Assert.Single(results,r=>r>=0);
            Assert.Equal("Person "+winner,(await vault.ReadAsync()).Item(id).Lock!.Holder);await vault.CancelCheckOutAsync(id,"Person "+winner);
        }
    }

    [Fact] public async Task AWaitForAnotherProcessIsBounded()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();await vault.AddAsync(f.Text("a.txt","1"),"Ada");
        var waiting=await f.OpenAsync(new(LockWait:TimeSpan.FromMilliseconds(300)));
        using(new FileStream(Path.Combine(f.Root,"vault.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            var clock=Stopwatch.StartNew();
            await Assert.ThrowsAsync<VaultBusyException>(()=>waiting.AddAsync(f.Text("b.txt","2"),"Ada"));
            Assert.InRange(clock.ElapsedMilliseconds,250,20_000);
            // Reading needs no lock.
            Assert.Single((await waiting.ReadAsync()).Items);
            using var cancel=new CancellationTokenSource(50);
            var patient=await f.OpenAsync(new(LockWait:TimeSpan.FromMinutes(5)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>patient.AddAsync(f.Text("b.txt","2"),"Ada",token:cancel.Token));
        }
        await waiting.AddAsync(f.PathFor("b.txt"),"Ada");Assert.Empty((await waiting.VerifyAsync()).Issues);
    }

    [Fact] public async Task AFileThatIsBeingWrittenIsNotCheckedIn()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();var path=f.Text("a.txt","1");
        using(new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite))
            await Assert.ThrowsAsync<IOException>(()=>vault.AddAsync(path,"Ada"));
        Assert.Empty((await vault.VerifyAsync()).Issues);
    }
}
