namespace Cadoryx.Tests;

internal sealed class TestFiles:IDisposable
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"CadoryxTests",Guid.NewGuid().ToString("N"));
    public TestFiles()=>Directory.CreateDirectory(root);
    public string PathFor(string file)=>Path.Combine(root,file);
    public void Dispose()
    {
        var boundary=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"CadoryxTests"))+Path.DirectorySeparatorChar;
        if(!Path.GetFullPath(root).StartsWith(boundary,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();
        Directory.Delete(root,true);
    }
}
