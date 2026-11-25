using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO.Exchange;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Exchange;

/// <summary>Drawing dimensions, tolerances and datums as AP242 semantic PMI, read back from the file.</summary>
public sealed class StepPmiTests
{
    private sealed class Part:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public Guid Sheet {get;private set;}
        public Guid View {get;private set;}
        public DocumentSnapshot Doc=>Session.Snapshot;
        public CadBody Body=>Doc.Bodies.Values.First();
        public static async Task<Part> Create(GeometryRecipe recipe)
        {
            var p=new Part();p.Session=new(DocumentSnapshot.Create("Pmi"),p.Assets,p.Kernel,new InlineSessionDispatcher());
            await p.Session.ExecuteAsync(new AddBodyCommand(recipe,"Part"));
            var sheet=DrawingSheetTemplate.Create("Sheet");p.Sheet=sheet.Id;p.View=Guid.NewGuid();
            await p.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await p.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(p.Sheet,p.View,"Front",DrawingViewKind.Front,new(130,100),1));
            return p;
        }
        private (int Index,string Fingerprint) Face(Func<ModelBounds,OCCT.GeomAbs_SurfaceType,bool> choose)
        {
            using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            return (map.Topology.First(t=>{if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var f=map.CopySubshape(t.Selection);return choose(f.GetBoundingBox(),f.GetFaceSurfaceSnapshot().SurfaceType);}).Selection.Index,map.Fingerprint);
        }
        private OccurrencePath Path=>Doc.EnumerateOccurrences().First().Path;
        public Task<AssemblyDatumReference> Datum(Func<ModelBounds,OCCT.GeomAbs_SurfaceType,bool> choose){var (i,f)=Face(choose);return Kernel.ResolveAssemblyDatumAsync(Doc,Path,Body.Id,i,f,Assets);}
        public Task<DrawingTopologyReference> Reference(Func<ModelBounds,OCCT.GeomAbs_SurfaceType,bool> choose){var (i,f)=Face(choose);return Kernel.ResolveDrawingTopologyAsync(Doc,Path,Body.Id,i,f,Assets);}
        public Task Dimension(DrawingMeasureKind kind,AssemblyDatumReference first,AssemblyDatumReference? second,string? fit=null,double upper=0,double lower=0)=>
            Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(Sheet,new(Guid.NewGuid(),View,kind,first,second,new(100,60),0){Fit=fit,UpperTolerance=upper,LowerTolerance=lower}));
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static bool Low(ModelBounds b,OCCT.GeomAbs_SurfaceType _)=>b.Maximum.X<.1;
    private static bool High(ModelBounds b,OCCT.GeomAbs_SurfaceType _)=>b.Minimum.X>59.9;
    private static bool Bottom(ModelBounds b,OCCT.GeomAbs_SurfaceType _)=>b.Maximum.Z<.1;
    private static bool Top(ModelBounds b,OCCT.GeomAbs_SurfaceType _)=>b.Minimum.Z>29.9;

    [Fact]
    public async Task PlanarDimensionsTolerancesAndDatumsComeBack()
    {
        await using var p=await Part.Create(new BoxRecipe(60,20,30,RigidTransform3d.Identity));
        await p.Dimension(DrawingMeasureKind.Length,await p.Datum(Low),await p.Datum(High),upper:.1,lower:.2);
        await p.Dimension(DrawingMeasureKind.Vertical,await p.Datum(Bottom),await p.Datum(Top),fit:"h9");
        await p.Dimension(DrawingMeasureKind.OrdinateX,await p.Datum(Low),await p.Datum(High));
        var datum=new DrawingDatumSymbol(Guid.NewGuid(),p.View,"A",await p.Reference(Bottom),new(40,40));await p.Session.ExecuteAsync(DrawingAnnotationCommands.PutDatum(p.Sheet,datum));
        var frame=new DrawingFeatureControlFrame(Guid.NewGuid(),p.View,await p.Reference(Top),new(60,40),DrawingGeometricCharacteristic.Parallelism,.05){DatumSystem=[new([new(datum.Id)])]};
        await p.Session.ExecuteAsync(DrawingAnnotationCommands.PutControlFrame(p.Sheet,frame));
        await p.Session.ExecuteAsync(DrawingAnnotationCommands.PutControlFrame(p.Sheet,new(Guid.NewGuid(),p.View,await p.Reference(Bottom),new(60,60),DrawingGeometricCharacteristic.Flatness,.02)));
        using var files=new TestFiles();var path=files.PathFor("pmi.step");
        var report=await p.Kernel.ExportAsync(p.Doc,p.Assets,path,new CadExportOptions());
        var message=report.Diagnostics.Single(d=>d.Code=="EXPORT.PMI").Message;Assert.Contains("written: 5 (dimensions 2, tolerances 2, datums 1)",message);Assert.Contains("ordinate",message);
        Assert.Contains("AP242",await File.ReadAllTextAsync(path));
        using var document=XdeDocument.ReadStep(path);var read=document.GetPmi();
        var length=read.Single(x=>x.Kind==XdePmiKind.Length&&x.Upper is not null);Assert.Equal(60,length.Value,9);Assert.Equal(.1,length.Upper!.Value,9);Assert.Equal(-.2,length.Lower!.Value,9);
        var fit=read.Single(x=>x.Kind==XdePmiKind.Length&&x.Fit is not null);Assert.Equal((30d,"h9"),(Math.Round(fit.Value,9),fit.Fit));
        var parallel=read.Single(x=>x.Name=="Parallelism");Assert.Equal(.05,parallel.Value,9);Assert.Equal(["A"],parallel.Datums.ToArray());
        Assert.Equal(.02,read.Single(x=>x.Name=="Flatness").Value,9);Assert.Equal("A",read.Single(x=>x.Kind==XdePmiKind.Datum).Name);Assert.Equal(5,read.Length);
        // Without PMI the file keeps its usual schema; importing lists what the file carries.
        var plain=files.PathFor("plain.step");report=await p.Kernel.ExportAsync(p.Doc,p.Assets,plain,new CadExportOptions(IncludePmi:false));
        Assert.DoesNotContain(report.Diagnostics,d=>d.Code=="EXPORT.PMI");Assert.DoesNotContain("AP242",await File.ReadAllTextAsync(plain));
        using var loaded=await p.Kernel.ImportAsync(path,p.Assets);Assert.Contains("5 semantic PMI",loaded.Diagnostics.Single(d=>d.Code=="IMPORT.PMI").Message);
    }

    [Fact]
    public async Task CylindersAndAnglesComeBackInTheirUnits()
    {
        await using var p=await Part.Create(new ConeRecipe(20,10,30,RigidTransform3d.Identity));
        await using var c=await Part.Create(new CylinderRecipe(10,40,RigidTransform3d.Translate(100,50,0)));
        var wall=await c.Datum((_,t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder);
        await c.Dimension(DrawingMeasureKind.Diameter,wall,null,fit:"g6");await c.Dimension(DrawingMeasureKind.Radius,wall,null);
        using var files=new TestFiles();var path=files.PathFor("cylinder.step");await c.Kernel.ExportAsync(c.Doc,c.Assets,path,new CadExportOptions());
        using(var document=XdeDocument.ReadStep(path))
        {
            var read=document.GetPmi();Assert.Equal((20d,"g6"),(Math.Round(read.Single(x=>x.Kind==XdePmiKind.Diameter).Value,9),read.Single(x=>x.Kind==XdePmiKind.Diameter).Fit));
            Assert.Equal(10,read.Single(x=>x.Kind==XdePmiKind.Radius).Value,9);
        }
        await using var w=await Part.Create(new WedgeRecipe(40,20,30,10,RigidTransform3d.Identity));
        var planes=w.Doc.Bodies.Values.Single();
        AssemblyDatumReference? inclined=null;
        await using var __=p;
        using(var shape=OcctGeometryBridge.ReadShape(planes.Geometry,w.Assets))using(var map=TopologySnapshot.Create(shape))
            foreach(var t in map.Topology.Where(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
            {
                var d=await w.Kernel.ResolveAssemblyDatumAsync(w.Doc,w.Doc.EnumerateOccurrences().First().Path,planes.Id,t.Selection.Index,map.Fingerprint,w.Assets);
                if(Math.Max(Math.Abs(d.LocalAxis.X),Math.Max(Math.Abs(d.LocalAxis.Y),Math.Abs(d.LocalAxis.Z)))<.99)inclined=d;
            }
        Assert.NotNull(inclined);var flat=await w.Datum((b,_)=>b.Maximum.X<.1||b.Maximum.Z<.1);
        await w.Dimension(DrawingMeasureKind.Angle,flat,inclined,upper:.5,lower:.25);double angle=w.Doc.DrawingSheets[w.Sheet].Dimensions.Single().Value;
        path=files.PathFor("angle.step");await w.Kernel.ExportAsync(w.Doc,w.Assets,path,new CadExportOptions());
        using(var document=XdeDocument.ReadStep(path)){var read=document.GetPmi().Single(x=>x.Kind==XdePmiKind.Angle);Assert.Equal(angle,read.Value,6);Assert.Equal(.5,read.Upper!.Value,6);Assert.Equal(-.25,read.Lower!.Value,6);}
    }

    [Fact]
    public async Task TheRoundTripReportComparesPmiMaterialsColoursAndUnits()
    {
        await using var p=await Part.Create(new BoxRecipe(60,20,30,RigidTransform3d.Identity));
        await p.Dimension(DrawingMeasureKind.Length,await p.Datum(Low),await p.Datum(High));
        var material=new CadMaterial(MaterialId.New(),"S235",7.85e-6);await p.Session.ExecuteAsync(ResourceCommands.AddMaterial(material));
        var body=p.Body;await p.Session.ExecuteAsync(DocumentEdits.SetBodyProperties(body.Id,body.Name,new CadAppearance(0xFF204080),true,body.LayerId,material.Id));
        using var files=new TestFiles();var path=files.PathFor("round.step");await p.Kernel.ExportAsync(p.Doc,p.Assets,path,new CadExportOptions());
        using var loaded=await p.Kernel.ImportAsync(path,p.Assets);
        var source=await p.Kernel.ObserveExchangeAsync(p.Doc,p.Assets);var reopened=await p.Kernel.ObserveExchangeAsync(loaded.Snapshot,p.Assets,false);
        var rows=ExchangeMeasuredReport.Compare(source,reopened,"STEP",new(),ExchangeMeasuredReport.DeclaredUnit("STEP",path)).ToDictionary(r=>r.Aspect);
        Assert.Equal("Same",rows["PMI"].Status);Assert.Equal("Declared",rows["IntrinsicUnitDeclaration"].Status);Assert.Contains("millimetre",rows["IntrinsicUnitDeclaration"].Note);
        if(rows["HierarchyAndNames"].Status=="Same"){Assert.Equal("Same",rows["BodyMaterials"].Status);Assert.Equal("Same",rows["BodyColors"].Status);}
        var lost=ExchangeMeasuredReport.Compare(source,reopened with{Pmi=[]},"STEP",new()).Single(r=>r.Aspect=="PMI");Assert.Equal("Different",lost.Status);Assert.Contains("Length",lost.Note);
        var iges=files.PathFor("round.iges");await p.Kernel.ExportAsync(p.Doc,p.Assets,iges,new CadExportOptions());Assert.Equal("millimetre",ExchangeMeasuredReport.DeclaredUnit("IGES",iges));
    }
}
