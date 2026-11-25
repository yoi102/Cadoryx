using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Exchange;

/// <summary>Engineering properties of materials: library, storage and the STEP round trip.</summary>
public sealed class MaterialEngineeringTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static readonly MaterialEngineering Steel=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=355,TensileStrengthMPa=470,ThermalExpansionPerK=1.2e-5,ThermalConductivity=50,SpecificHeat=470};

    [Fact]
    public void TheLibraryIsValidAndDescriptionsReadBackExactly()
    {
        Assert.Equal(MaterialLibrary.Entries.Length,MaterialLibrary.Entries.Select(e=>e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach(var e in MaterialLibrary.Entries)
        {
            e.Engineering.Validate();Assert.InRange(e.DensityKgPerM3,500,20000);
            Assert.Equal(e.Engineering,MaterialEngineering.FromDescription(e.Engineering.ToDescription()));
        }
        foreach(var text in new[]{null,"","steel","Cadoryx material: E_MPa=x","Cadoryx material: E_MPa=1; E_MPa=2","Cadoryx material: nu=0.7","Cadoryx material: speed=3","Cadoryx material: "})
            Assert.Null(MaterialEngineering.FromDescription(text));
        Assert.Throws<CadValidationException>(()=>(Steel with{YieldStrengthMPa=500}).Validate());Assert.Throws<CadValidationException>(()=>new MaterialEngineering().Validate());
        Assert.Throws<CadValidationException>(()=>(Steel with{YoungsModulusMPa=-1}).Validate());
    }

    private static async Task<(CadDocumentSession Session,CadMaterial Material)> Box(MaterialEngineering? engineering)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Material"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        var material=new CadMaterial(MaterialId.New(),"S355J2",7.85e-6){Engineering=engineering};
        await session.ExecuteAsync(ResourceCommands.AddMaterial(material));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Part",material:material.Id));
        return (session,material);
    }

    [Fact]
    public async Task PropertiesPersistWithTheirOwnCapability()
    {
        var (session,material)=await Box(Steel);await using var _=session;using var files=new TestFiles();var path=files.PathFor("material.cadoryx");
        await session.SaveAsync(new CadDocumentStorage(),path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(MaterialEngineeringSectionStorage.Capability,manifest.RequiredCapabilities);Assert.Equal(MaterialEngineeringSectionStorage.Version,manifest.ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,session.Assets))Assert.Equal(material,loaded.Snapshot.Materials[material.Id]);
        await session.ExecuteAsync(ResourceCommands.UpdateMaterial(material with{Engineering=null}));
        await session.SaveAsync(new CadDocumentStorage(),path);Assert.DoesNotContain(MaterialEngineeringSectionStorage.Capability,CadoryxArchive.Manifest(path).RequiredCapabilities);
        await session.UndoAsync();Assert.Equal(Steel,session.Snapshot.Materials[material.Id].Engineering);
    }

    [Theory][InlineData(true)][InlineData(false)]
    public async Task StepCarriesNameDensityAndProperties(bool engineering)
    {
        var (session,material)=await Box(engineering?Steel:null);await using var _=session;using var files=new TestFiles();var path=files.PathFor("material.step");
        await Kernel.ExportAsync(session.Snapshot,session.Assets,path);
        var text=await File.ReadAllTextAsync(path);Assert.Contains("S355J2",text);Assert.Contains("density",text,StringComparison.OrdinalIgnoreCase);
        using var loaded=await Kernel.ImportAsync(path,session.Assets);
        var read=Assert.Single(loaded.Snapshot.Materials.Values);Assert.Equal("S355J2",read.Name);Assert.Equal(7.85e-6,read.DensityKgPerMm3,12);
        Assert.Equal(engineering?Steel:null,read.Engineering);Assert.Equal(read.Id,loaded.Snapshot.Bodies.Values.Single().MaterialId);
    }

    [Fact]
    public async Task TheResourceEditorFillsFromTheLibraryAndAppliesValues()
    {
        var (session,material)=await Box(null);await using var _=session;
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        using var editor=new DocumentResourcesViewModel(document);
        editor.SelectedMaterial=editor.Materials.Single();Assert.Null(editor.YoungsModulus);
        editor.SelectedLibraryEntry=editor.Library.Single(e=>e.Name=="EN AW-6061 T6");editor.FillFromLibraryCommand.Execute(null);Assert.Equal(2700,editor.DensityKgPerM3);
        Assert.Null(session.Snapshot.Materials[material.Id].Engineering);
        editor.YieldStrength=250;await editor.ApplyMaterialCommand.ExecuteAsync(null);
        var stored=session.Snapshot.Materials[material.Id];Assert.Equal("EN AW-6061 T6",stored.Name);Assert.Equal(250,stored.Engineering!.YieldStrengthMPa);Assert.Equal(23.6e-6,stored.Engineering.ThermalExpansionPerK!.Value,12);
        document.Detach();
    }
}
