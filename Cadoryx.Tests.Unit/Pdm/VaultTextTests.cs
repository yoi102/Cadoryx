using Cadoryx.Db;
using Cadoryx.Pdm;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;

namespace Cadoryx.Tests.Pdm;

/// <summary>The vault window shows sizes with their unit and refused relations in its own language.</summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class VaultTextTests
{
    [Theory]
    [InlineData(0,"0 B")][InlineData(1023,"1023 B")][InlineData(2048,"2 KB")][InlineData(1536,"1.5 KB")]
    [InlineData(5L*1024*1024,"5 MB")][InlineData(3L*1024*1024*1024,"3 GB")]
    public void SizesHaveTheirUnit(long length,string shown)=>Assert.Equal(shown,InCulture("en-US",()=>PdmVersionRow.Bytes(length)));

    [Fact]
    public async Task RefusedRelationsCarryTheirMessage()
    {
        using var f=new VaultFixture();var vault=await f.CreateAsync();
        async Task<Guid> Add(string name)=>(await vault.AddAsync(f.Text(name,name),"Ada")).Item.Id;
        Guid top=await Add("top.txt"),part=await Add("part.txt"),old=await Add("old.txt");
        VaultVersionRef At(Guid id)=>new(id,1);
        await vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(part),"Ada");
        await vault.SetStateAsync(old,1,VaultVersionState.Obsolete,"Ada");
        async Task<CadMessage> Refused(Func<Task> action)=>Assert.IsType<CadMessage>((await Assert.ThrowsAsync<CadValidationException>(action)).Data[CadMessage.DataKey]);
        Assert.Equal("VaultRelationExists",(await Refused(()=>vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(part),"Ada"))).Key);
        Assert.Equal("VaultRelationCycle",(await Refused(()=>vault.AddRelationAsync(At(part),VaultRelationKind.Uses,At(top),"Ada"))).Key);
        var obsolete=await Refused(()=>vault.AddRelationAsync(At(top),VaultRelationKind.Uses,At(old),"Ada"));
        Assert.Equal("old.txt version 1 is obsolete.",obsolete.Text);
        Assert.Equal("old.txt 的版本 1 已作废。",InCulture("zh-CN",()=>CadMessageText.Of(obsolete)));
    }
}
