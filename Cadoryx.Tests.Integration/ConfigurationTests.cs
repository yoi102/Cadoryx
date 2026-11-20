using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests;

/// <summary>Part family table: configurations set document parameters, recompute the model, persist and export one file per row.</summary>
public sealed class ConfigurationTests
{
    private static async Task<(CadDocumentSession Session,CadParameter Width,FeatureId Box)> BoxWithParameter()
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Block"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(30,10,10,RigidTransform3d.Identity),"Block"));
        var box=session.Snapshot.Features.Values.Single().Id;
        var width=new CadParameter(Guid.NewGuid(),"width",ParameterDimension.Length,"30 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([width],[new ParameterBinding(Guid.NewGuid(),width.Id,ParameterTarget.Feature(box,"X"))])));
        return (session,width,box);
    }

    private static double Volume(DocumentSnapshot snapshot)=>snapshot.Bodies.Values.Single().Geometry.VolumeMm3;

    [Fact]
    public async Task ActivatingAConfigurationDrivesTheModelAndPersists()
    {
        var (session,width,box)=await BoxWithParameter();
        await using var _=session;
        var small=new ParameterConfiguration(Guid.NewGuid(),"Small",[new(width.Id,"20 mm")]);
        var large=new ParameterConfiguration(Guid.NewGuid(),"Large",[new(width.Id,"25 mm * 2")]);
        await session.ExecuteAsync(new SetConfigurationsCommand(new([small,large])));
        Assert.Equal(3000,Volume(session.Snapshot),4);
        await session.ExecuteAsync(new ActivateConfigurationCommand(large.Id));
        Assert.Equal(5000,Volume(session.Snapshot),4);Assert.Equal(large.Id,session.Snapshot.Configurations.Active);
        Assert.Equal("25 mm * 2",session.Snapshot.Parameters.Parameters.Single().Expression);
        await session.UndoAsync();Assert.Equal(3000,Volume(session.Snapshot),4);await session.RedoAsync();
        using var files=new TestFiles();
        string path=files.PathFor("family.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        var book=loaded.Snapshot.Configurations;
        Assert.Equal(["Small","Large"],book.Configurations.Select(c=>c.Name).ToArray());Assert.Equal(large.Id,book.Active);
        Assert.Equal("20 mm",book.Configurations[0].Values.Single().Expression);
        // Removing the parameter drops its configuration values instead of leaving dangling rows.
        await session.ExecuteAsync(new SetParametersCommand(ParameterBook.Empty));
        Assert.All(session.Snapshot.Configurations.Configurations,c=>Assert.Empty(c.Values));
    }

    [Fact]
    public void InvalidTablesAreRejected()
    {
        var width=new CadParameter(Guid.NewGuid(),"width",ParameterDimension.Length,"30 mm");var book=new ParameterBook([width],[]);
        Assert.Throws<CadValidationException>(()=>new ConfigurationBook([new(Guid.NewGuid(),"A",[]),new(Guid.NewGuid(),"a",[])]).Validate(book));
        Assert.Throws<CadValidationException>(()=>new ConfigurationBook([new(Guid.NewGuid(),"A",[new(Guid.NewGuid(),"1 mm")])]).Validate(book));
        Assert.Throws<CadValidationException>(()=>new ConfigurationBook([new(Guid.NewGuid(),"A",[new(width.Id," ")])]).Validate(book));
        Assert.Throws<CadValidationException>(()=>new ConfigurationBook([new(Guid.NewGuid(),"A",[])],Guid.NewGuid()).Validate(book));
        new ConfigurationBook([new(Guid.NewGuid(),"A",[new(width.Id,"1 mm")])]).Validate(book);
    }

    [Fact]
    public async Task TheEditorCapturesActivatesAndExportsTheFamily()
    {
        var (session,_,_)=await BoxWithParameter();
        await using var __=session;var kernel=new OcctGeometryKernel();
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        using var files=new TestFiles();
        try
        {
            var editor=new ConfigurationEditorViewModel(vm,kernel,new CadDocumentStorage());
            Assert.True(editor.HasParameters);Assert.Empty(editor.Rows);
            editor.AddCommand.Execute(null);editor.AddCommand.Execute(null);
            Assert.Equal(2,editor.Rows.Count);Assert.All(editor.Rows,r=>Assert.Equal("30 mm",r.Values.Single().Expression));
            editor.Rows[0].Name="Short";editor.Rows[0].Values.Single().Expression="12 mm";
            editor.Rows[1].Name="Long";editor.Rows[1].Values.Single().Expression="60 mm";
            editor.SelectedRow=editor.Rows[1];
            await editor.ActivateCommand.ExecuteAsync(null);
            Assert.True(editor.Rows[1].IsActive,editor.Status);Assert.False(editor.Rows[0].IsActive);
            Assert.Equal(6000,Volume(session.Snapshot),4);
            var before=session.Snapshot;
            var written=await editor.ExportFamilyAsync(files.PathFor("family"));
            Assert.Same(before,session.Snapshot);
            Assert.Equal(2,written.Count);
            var volumes=new List<double>();
            foreach(var file in written)
            {
                using var loaded=await new CadDocumentStorage().LoadAsync(file,new MemoryAssetStore());
                volumes.Add(Volume(loaded.Snapshot));
            }
            Assert.Equal([1200,6000],volumes.Select(v=>Math.Round(v,4)).ToArray());
            Assert.EndsWith("Short.cadoryx",written[0]);
            var bom=await File.ReadAllLinesAsync(editor.BomPath!);
            Assert.Equal("Configuration,width",bom[0]);Assert.Equal("Short,12 mm",bom[1]);Assert.Equal("Long,60 mm",bom[2]);
            Assert.Contains(bom,l=>l.StartsWith("Short,",StringComparison.Ordinal)&&l.Contains(",1,1200",StringComparison.Ordinal));Assert.Contains(bom,l=>l.StartsWith("Long,",StringComparison.Ordinal)&&l.Contains(",1,6000",StringComparison.Ordinal));
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }
}
