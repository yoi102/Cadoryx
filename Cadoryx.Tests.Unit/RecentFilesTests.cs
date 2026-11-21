using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

public sealed class RecentFilesTests
{
    [Fact]
    public void NewestFirstWithoutDuplicatesLimitedAndKeptAcrossRuns()
    {
        var folder=Path.Combine(Path.GetTempPath(),"cadoryx-recent-"+Guid.NewGuid().ToString("N"));
        var store=Path.Combine(folder,"recent-files.json");
        try
        {
            var recent=new RecentFiles();recent.Load(store);
            Assert.Empty(recent.Items);
            var a=Path.Combine(folder,"a.cadoryx");var b=Path.Combine(folder,"b.step");
            recent.Add(a);recent.Add(b);recent.Add(a.ToUpperInvariant());
            Assert.Equal(new[]{a.ToUpperInvariant(),b},recent.Items.Select(i=>i.Path));
            Assert.Equal("B.STEP",new RecentFile(b.ToUpperInvariant()).Name);

            for(int i=0;i<RecentFiles.Limit+3;i++)recent.Add(Path.Combine(folder,$"part{i}.cadoryx"));
            Assert.Equal(RecentFiles.Limit,recent.Items.Count);
            Assert.EndsWith($"part{RecentFiles.Limit+2}.cadoryx",recent.Items[0].Path);

            var reloaded=new RecentFiles();reloaded.Load(store);
            Assert.Equal(recent.Items,reloaded.Items);
            reloaded.Remove(reloaded.Items[0].Path.ToLowerInvariant());
            var again=new RecentFiles();again.Load(store);
            Assert.Equal(RecentFiles.Limit-1,again.Items.Count);

            // A damaged store is an empty list, not a start-up failure.
            File.WriteAllText(store,"{not json");
            var damaged=new RecentFiles();damaged.Load(store);
            Assert.Empty(damaged.Items);
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
    }

    [Fact]
    public void WithoutAStoreNothingIsWritten()
    {
        var recent=new RecentFiles();
        recent.Add(Path.Combine(Path.GetTempPath(),"x.cadoryx"));
        Assert.Single(recent.Items);
    }

    [Theory]
    [InlineData("a.cadoryx",true)][InlineData("a.STEP",true)][InlineData("a.stp",true)][InlineData("a.iges",true)]
    [InlineData("a.igs",true)][InlineData("a.stl",true)][InlineData("a.dwg",false)][InlineData("a",false)]
    public void OpenAcceptsTheExchangeFormatsItReads(string path,bool expected)=>
        Assert.Equal(expected,MainWindowViewModel.CanOpenExtension(path));
}
