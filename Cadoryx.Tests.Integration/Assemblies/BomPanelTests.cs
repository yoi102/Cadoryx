using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Assemblies;

/// <summary>
/// 2026-12-09, A8 of docs/CAD_WORKFLOW_COMPARISON.md: the bill of materials in a panel beside the model, the list of the engineering
/// delivery, following every change of the document; a row clicked selects its part's instances.
/// </summary>
public sealed class BomPanelTests
{
    private sealed class Icons:IToolboxIconProvider
    {public object ModelTree=>"";public object Properties=>"";public object Modeling=>"";public object Messages=>"";}
    private static readonly StandardPartSpec Bolt=new(StandardPartKind.HexBolt,"M8",30);
    private static async Task Until(Func<bool> done,Func<string>? state=null)
    {
        for(int i=0;i<500&&!done();i++)await Task.Delay(10);
        Assert.True(done(),"Not there in time: "+state?.Invoke());
    }

    [Fact]
    public async Task TheBillOfMaterialsPanelFollowsTheAssemblyAndSelectsAPartsInstances()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Bom"),assets,kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        var panel=new BomToolboxViewModel(new Icons());
        try
        {
            Assert.Equal(Strings.BomPanel,panel.Title);Assert.Equal("toolbox.bom",panel.ContentId);Assert.False(panel.DefaultOpen);
            Assert.False(panel.HasDocument);Assert.False(panel.IsEmpty);Assert.Empty(panel.Parts);
            panel.Bind(document);
            Assert.True(panel.HasDocument);Assert.True(panel.IsEmpty);Assert.False(panel.HasParts);
            // Two bolts of one specification share their part and are one row of two; a nut is a row of its own.
            await session.ExecuteAsync(new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity));
            await session.ExecuteAsync(new InsertStandardPartCommand(Bolt,RigidTransform3d.Translate(20,0,0)));
            await session.ExecuteAsync(new InsertStandardPartCommand(Bolt with{Kind=StandardPartKind.HexNut},RigidTransform3d.Translate(40,0,0)));
            await Until(()=>panel.Parts.Length==2,()=>string.Join(", ",panel.Parts.Select(p=>$"{p.Name}×{p.Quantity}")));
            var bolts=Assert.Single(panel.Parts,p=>p.Name==Bolt.DisplayName);Assert.Equal(2,bolts.Quantity);
            Assert.Equal(1,Assert.Single(panel.Parts,p=>p.Name!=Bolt.DisplayName).Quantity);
            Assert.Equal(string.Format(Strings.DeliverySummary,2,3),panel.Summary);Assert.True(panel.HasParts);Assert.False(panel.IsEmpty);
            // The list is the delivery's.
            Assert.Equal(BillOfMaterials.Create(session.Snapshot).Parts.ToArray(),panel.Parts.ToArray());
            // A row clicked selects every instance of its part, all its bodies.
            panel.SelectedPart=bolts;
            var instances=session.Snapshot.EnumerateOccurrences().Where(o=>o.DefinitionId==bolts.DefinitionId).Select(o=>o.Path).ToHashSet();
            Assert.Equal(2,document.Selection.Items.Length);Assert.Equal(instances,document.Selection.Items.Select(i=>i.Path).ToHashSet());
            // Undo takes the nut away from the list; the chosen row stays chosen and the selection is not made again.
            document.Selection.Replace([]);
            await session.UndoAsync();
            await Until(()=>panel.Parts.Length==1);
            Assert.Equal(bolts,panel.SelectedPart);Assert.Empty(document.Selection.Items);
            // An instance deleted is one fewer.
            var first=session.Snapshot.EnumerateOccurrences().First(o=>o.DefinitionId==bolts.DefinitionId).Path;
            await session.ExecuteAsync(Cadoryx.Commands.Assemblies.AssemblyOccurrenceCommands.Remove(first));
            await Until(()=>panel.Parts.Single().Quantity==1);
            // The language changes the title.
            panel.RefreshLanguage();Assert.Equal(Strings.BomPanel,panel.Title);
            panel.Bind(null);
            Assert.False(panel.HasDocument);Assert.Empty(panel.Parts);Assert.Null(panel.SelectedPart);
        }
        finally{panel.Bind(null);document.Detach();}
    }
}
