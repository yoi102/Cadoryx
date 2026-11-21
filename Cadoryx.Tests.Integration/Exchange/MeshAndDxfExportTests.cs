using System.IO.Compression;
using System.Xml.Linq;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO.Drawings;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Exchange;

public sealed class MeshAndDxfExportTests
{
    private static async Task<(CadDocumentSession Session,MemoryAssetStore Assets,OcctGeometryKernel Kernel)> Box()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        var session=new CadDocumentSession(DocumentSnapshot.Create("Export box"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        return (session,assets,kernel);
    }

    [Fact]
    public async Task ABoxExportsAsAnObjAndA3MfMeshInMillimetres()
    {
        var (session,assets,kernel)=await Box();
        await using(session)
        {
            using var files=new TestFiles();
            var obj=files.PathFor("box.obj");
            var report=await kernel.ExportAsync(session.Snapshot,assets,obj,new CadExportOptions());
            Assert.Equal("OBJ",report.Format);
            var lines=File.ReadAllLines(obj);
            Assert.Equal(8,lines.Count(l=>l.StartsWith("v ",StringComparison.Ordinal)));
            Assert.Equal(12,lines.Count(l=>l.StartsWith("f ",StringComparison.Ordinal)));
            Assert.Contains("v 10 20 30",lines);

            var package=files.PathFor("box.3mf");
            Assert.Equal("3MF",(await kernel.ExportAsync(session.Snapshot,assets,package,new CadExportOptions())).Format);
            using var zip=ZipFile.OpenRead(package);
            Assert.NotNull(zip.GetEntry("[Content_Types].xml"));Assert.NotNull(zip.GetEntry("_rels/.rels"));
            using var stream=zip.GetEntry("3D/3dmodel.model")!.Open();
            var model=XDocument.Load(stream);XNamespace core="http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
            Assert.Equal("millimeter",(string?)model.Root!.Attribute("unit"));
            Assert.Equal(8,model.Descendants(core+"vertex").Count());Assert.Equal(12,model.Descendants(core+"triangle").Count());
        }
    }

    [Fact]
    public async Task DrawingSheetsExportAsDxfLinesAndText()
    {
        var (session,_,_)=await Box();
        await using(session)
        {
            var sheet=DrawingSheetTemplate.Create("A");
            await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Top",DrawingViewKind.Top,new(100,75),1));
            var dxf=TechnicalDrawingDxf.Create(session.Snapshot);
            Assert.StartsWith("0\r\nSECTION\r\n2\r\nHEADER",dxf);Assert.EndsWith("0\r\nEOF\r\n",dxf);
            var layout=DrawingPageLayout.Create(session.Snapshot.DrawingSheets[sheet.Id],1,1);
            Assert.Equal(layout.Lines.Length,CountEntities(dxf,"LINE"));
            Assert.Equal(layout.Labels.Count(l=>!string.IsNullOrWhiteSpace(l.Text)),CountEntities(dxf,"TEXT"));
            Assert.True(layout.Lines.Length>4);

            using var files=new TestFiles();var path=files.PathFor("sheet.dxf");
            TechnicalDrawingDxf.Write(session.Snapshot,path);
            Assert.Equal(dxf,File.ReadAllText(path));
            Assert.Throws<CadValidationException>(()=>TechnicalDrawingDxf.Write(DocumentSnapshot.Create("No sheets"),files.PathFor("none.dxf")));
        }
    }
    private static int CountEntities(string dxf,string type)=>dxf.Split("\r\n").Zip(dxf.Split("\r\n").Skip(1)).Count(p=>p.First=="0"&&p.Second==type);
}
