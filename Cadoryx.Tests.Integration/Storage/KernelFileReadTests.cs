using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Storage;

public sealed class KernelFileReadTests
{
    /// <summary>A program that holds a new temporary file for a moment, as virus scanners do, is waited for; a missing file is not.</summary>
    [Fact]
    public async Task AFileThatIsHeldForAMomentIsWaitedFor()
    {
        using var files=new TestFiles();var path=files.PathFor("held.brep");byte[] content=[1,2,3,4];File.WriteAllBytes(path,content);
        var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None);var release=Task.Run(async ()=>{await Task.Delay(200);await held.DisposeAsync();});
        Assert.Equal(content,await Task.Run(()=>KernelFiles.Read(path)));await release;
        Assert.Throws<FileNotFoundException>(()=>KernelFiles.Read(files.PathFor("missing.brep")));
    }
}
