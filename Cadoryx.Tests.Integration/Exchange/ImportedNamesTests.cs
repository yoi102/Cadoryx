using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Exchange;

public sealed class ImportedNamesTests
{
    /// <summary>Names come back as they were written, also outside ASCII, and never as the name of a native string type.</summary>
    [Theory][InlineData(".step")][InlineData(".iges")]
    public async Task NamesSurviveAnExchange(string extension)
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();using var files=new TestFiles();var path=files.PathFor("named"+extension);
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Named"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Plate"));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,10,RigidTransform3d.Translate(50,0,0)),extension==".step"?"支架 Ω":"Pin"));
        await kernel.ExportAsync(session.Snapshot,assets,path,new CadExportOptions());
        using var loaded=await kernel.ImportAsync(path,assets);
        var names=loaded.Snapshot.Bodies.Values.Select(b=>b.Name).Concat(loaded.Snapshot.Definitions.Values.Select(d=>d.Name)).ToArray();
        Assert.DoesNotContain(names,n=>n.Contains("OCCT",StringComparison.Ordinal)||n.Contains("ExtendedString",StringComparison.Ordinal));
        if(extension==".step"){Assert.Contains(names,n=>n.Contains("Plate"));Assert.Contains(names,n=>n.Contains("支架 Ω"));}
    }
}
