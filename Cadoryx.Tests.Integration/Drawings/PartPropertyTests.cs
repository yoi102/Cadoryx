using System.Collections.Immutable;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using MessagePack;
using Xunit;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): custom properties of the document and of its parts and assemblies,
/// typed or linked to the model, the parts list's own columns, <c>$PRP:"Name"</c> in drawing texts, the outputs that carry them and
/// what a file keeps of them, through the commands both interfaces run.
/// </summary>
public sealed class PartPropertyTests
{
    private sealed class Model:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public DefinitionId Part {get;private set;}
        public DocumentSnapshot Snapshot=>Session.Snapshot;
        public static async Task<Model> Create()
        {
            var m=new Model();m.Session=new(DocumentSnapshot.Create("Bracket"),m.Assets,m.Kernel,new InlineSessionDispatcher());
            await m.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,20,10,RigidTransform3d.Identity),"Block"));
            m.Part=m.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
            return m;
        }
        public Task Add(DefinitionId? owner,CustomProperty property)=>Session.ExecuteAsync(CustomPropertyCommands.Add(owner,property));
        public string Value(DefinitionId? owner,string name,string? fileName=null)=>CustomPropertyValues.Find(Snapshot,owner,name,fileName)!;
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static CustomProperty Text(string name,string value)=>new(name,CustomPropertyType.Text,value);

    [Fact]
    public async Task PropertiesKeepTheirOrderEachChangeIsOneUndoStepAndATypedValueMustSuitItsType()
    {
        await using var m=await Model.Create();
        await m.Add(m.Part,Text("Part number","BR-100"));
        await m.Add(m.Part,new("Revision",CustomPropertyType.Number,"3"));
        await m.Add(m.Part,new("Checked on",CustomPropertyType.Date,"2026-12-10"));
        await m.Add(m.Part,new("Bought in",CustomPropertyType.YesNo,CustomProperty.No));
        await m.Add(null,Text("Project","Atlas"));
        Assert.Equal(["Part number","Revision","Checked on","Bought in"],m.Snapshot.CustomProperties.Of(m.Part).Select(p=>p.Name));
        Assert.Equal("Atlas",Assert.Single(m.Snapshot.CustomProperties.Of(null)).Value);
        // Moved, changed and removed, one step each; undo takes each back.
        await m.Session.ExecuteAsync(CustomPropertyCommands.Move(m.Part,3,-2));
        Assert.Equal(["Part number","Bought in","Revision","Checked on"],m.Snapshot.CustomProperties.Of(m.Part).Select(p=>p.Name));
        await m.Session.ExecuteAsync(CustomPropertyCommands.Replace(m.Part,0,Text("Part number","BR-101")));Assert.Equal("BR-101",m.Value(m.Part,"part NUMBER"));
        await m.Session.ExecuteAsync(CustomPropertyCommands.Remove(m.Part,1));Assert.Equal(3,m.Snapshot.CustomProperties.Of(m.Part).Length);
        await m.Session.UndoAsync();Assert.Equal(4,m.Snapshot.CustomProperties.Of(m.Part).Length);
        await m.Session.UndoAsync();Assert.Equal("BR-100",m.Value(m.Part,"Part number"));
        await m.Session.UndoAsync();Assert.Equal("Revision",m.Snapshot.CustomProperties.Of(m.Part)[1].Name);
        // Refused, the document unchanged: a value not of its type, a name twice (case ignored), a name with a quotation mark, a
        // linked property with a typed value, a part that is not there.
        var before=m.Snapshot;
        foreach(var command in new[]
        {
            CustomPropertyCommands.Replace(m.Part,1,new("Revision",CustomPropertyType.Number,"three")),
            CustomPropertyCommands.Replace(m.Part,2,new("Checked on",CustomPropertyType.Date,"10.12.2026")),
            CustomPropertyCommands.Replace(m.Part,3,new("Bought in",CustomPropertyType.YesNo,"maybe")),
            CustomPropertyCommands.Add(m.Part,Text("PART NUMBER","x")),CustomPropertyCommands.Add(m.Part,Text("Say \"hi\"","x")),
            CustomPropertyCommands.Add(m.Part,new("Mass",CustomPropertyType.Number,"1",CustomPropertyLink.Mass)),
            CustomPropertyCommands.Add(DefinitionId.New(),Text("Vendor","x")),CustomPropertyCommands.Remove(m.Part,9),
        })
            await Assert.ThrowsAsync<CadValidationException>(()=>m.Session.ExecuteAsync(command));
        Assert.Same(before,m.Snapshot);
        // An empty value is allowed for every type, to be filled in later.
        await m.Session.ExecuteAsync(CustomPropertyCommands.Replace(m.Part,1,new("Revision",CustomPropertyType.Number,"")));
        Assert.Equal("",m.Value(m.Part,"Revision"));Assert.Null(CustomPropertyValues.Find(m.Snapshot,m.Part,"Vendor"));
        // The lists of a part that is gone are dropped.
        var pruned=m.Snapshot.CustomProperties.Prune(m.Snapshot with{Definitions=m.Snapshot.Definitions.Remove(m.Part)});
        Assert.Empty(pruned.Of(m.Part));Assert.Single(pruned.Of(null));
    }

    [Fact]
    public async Task LinkedValuesFollowTheModelInTheDocumentsUnits()
    {
        await using var m=await Model.Create();
        var steel=new CadMaterial(MaterialId.New(),"Steel",7.85e-6);var block=m.Snapshot.Bodies.Values.Single();
        await m.Session.ExecuteAsync(new EditDocumentCommand("Steel",d=>d with{Materials=d.Materials.Add(steel.Id,steel),Bodies=d.Bodies.SetItem(block.Id,block with{MaterialId=steel.Id})}));
        foreach(var (name,link) in new[]{("Material",CustomPropertyLink.Material),("Mass",CustomPropertyLink.Mass),("Volume",CustomPropertyLink.Volume),
            ("Area",CustomPropertyLink.SurfaceArea),("Name",CustomPropertyLink.PartName),("File",CustomPropertyLink.FileName)})
            await m.Add(m.Part,CustomProperty.Linked(name,link));
        Assert.All(m.Snapshot.CustomProperties.Of(m.Part).Skip(1).Take(3),p=>Assert.Equal(CustomPropertyType.Number,p.Type));
        Assert.Equal("Steel",m.Value(m.Part,"Material"));Assert.Equal("0.063 kg",m.Value(m.Part,"Mass"));
        Assert.Equal("8000.000 mm³",m.Value(m.Part,"Volume"));
        // The area is measured by the kernel once for the shape, after the command that asked for it.
        Assert.Equal(2800,m.Snapshot.CustomProperties.SurfaceAreas[block.Geometry.Revision],6);Assert.Equal("2800.000 mm²",m.Value(m.Part,"Area"));
        var partName=m.Snapshot.Definitions[m.Part].Name;Assert.Equal(partName,m.Value(m.Part,"Name"));
        Assert.Equal("Bracket",m.Value(m.Part,"File"));Assert.Equal("bracket-07",m.Value(m.Part,"File","bracket-07"));
        // A second body without material: the volume and area grow, the mass is no longer known.
        await m.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(50,0,0)),"Lug",m.Part));
        Assert.Equal("9000.000 mm³",m.Value(m.Part,"Volume"));Assert.Equal("3400.000 mm²",m.Value(m.Part,"Area"));Assert.Equal("",m.Value(m.Part,"Mass"));
        // In centimetres with one decimal.
        await m.Session.ExecuteAsync(DocumentEdits.SetSettings(m.Snapshot.Settings with{DisplayUnit=LengthUnit.Centimeter,DecimalPlaces=1}));
        Assert.Equal("9.0 cm³",m.Value(m.Part,"Volume"));Assert.Equal("34.0 cm²",m.Value(m.Part,"Area"));
        // The document's own linked values are those of the whole model.
        await m.Add(null,CustomProperty.Linked("Total volume",CustomPropertyLink.Volume));await m.Add(null,CustomProperty.Linked("Title",CustomPropertyLink.PartName));
        Assert.Equal("9.0 cm³",m.Value(null,"Total volume"));Assert.Equal("Bracket",m.Value(null,"Title"));
        // Areas no body has any longer are dropped as the model changes.
        await m.Session.UndoAsync();await m.Session.UndoAsync();await m.Session.UndoAsync();await m.Session.UndoAsync();
        Assert.Equal("8000.000 mm³",m.Value(m.Part,"Volume"));
    }

    [Fact]
    public async Task PropertiesAndColumnsAreKeptUnderTheirCapabilityAndAFileWithoutThemReadsAsBefore()
    {
        await using var m=await Model.Create();
        var sheet=DrawingSheetTemplate.Create("Sheet");await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(150,110),1));
        await m.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(sheet.Id,new(30,30)));
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        var plain=files.PathFor("plain.cadoryx");await m.Session.SaveAsync(storage,plain);
        var manifest=CadoryxArchive.Manifest(plain);
        Assert.DoesNotContain(PartPropertySection.Capability,manifest.RequiredCapabilities);Assert.DoesNotContain(manifest.Sections,s=>s.Kind==PartPropertySection.Kind);
        Assert.NotEqual(ExtendedModelingCapability.DrawingDataVersion,manifest.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(plain,m.Assets))
        {Assert.True(loaded.Snapshot.CustomProperties.IsEmpty);Assert.Empty(loaded.Snapshot.DrawingSheets[sheet.Id].PartsListColumns);}

        await m.Add(null,Text("Project","Atlas"));await m.Add(m.Part,Text("Part number","BR-100"));
        await m.Add(m.Part,CustomProperty.Linked("Area",CustomPropertyLink.SurfaceArea));
        ImmutableArray<DrawingPartsListColumn> columns=[..DrawingPartsListColumns.Defaults(DrawingCaptionLanguage.English),
            new(DrawingPartsListColumnKind.Property,"Part number",30,DrawingTextAlignment.Center,"Part number")];
        await m.Session.ExecuteAsync(CustomPropertyCommands.SetPartsListColumns(sheet.Id,columns));
        var path=files.PathFor("properties.cadoryx");await m.Session.SaveAsync(storage,path);
        manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(PartPropertySection.Capability,manifest.RequiredCapabilities);Assert.True(manifest.Sections.Single(s=>s.Kind==PartPropertySection.Kind).Required);
        Assert.Equal("0.7.27",manifest.ApplicationVersion);Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadDocumentStorage.NewestWriterVersion);
        using(var loaded=await storage.LoadAsync(path,m.Assets))
        {
            var read=loaded.Snapshot;
            Assert.Equal(m.Snapshot.CustomProperties.Of(null).ToArray(),read.CustomProperties.Of(null).ToArray());Assert.Equal(m.Snapshot.CustomProperties.Of(m.Part).ToArray(),read.CustomProperties.Of(m.Part).ToArray());
            Assert.Equal(m.Snapshot.CustomProperties.SurfaceAreas.ToArray(),read.CustomProperties.SurfaceAreas.ToArray());
            Assert.Equal(columns.ToArray(),read.DrawingSheets[sheet.Id].PartsListColumns.ToArray());Assert.Equal("2800.000 mm²",CustomPropertyValues.Find(read,m.Part,"Area"));
        }
        // Refused before anything is published: the declaration taken away, the partition made optional, a list of a part that is not
        // there; values of one configuration are left to a later reader, as is a partition of a later version.
        string Copy(string name,Action<string> edit){var copy=files.PathFor(name);File.Copy(path,copy);edit(copy);return copy;}
        var options=MessagePackSerializerOptions.Standard;
        byte[] Pack(Func<PackPartProperties,PackPartProperties> edit,byte[] bytes)=>MessagePackSerializer.Serialize(edit(MessagePackSerializer.Deserialize<PackPartProperties>(bytes,options)),options);
        foreach(var file in new[]
        {
            Copy("undeclared.cadoryx",p=>CadoryxArchive.RewriteManifest(p,x=>x with{RequiredCapabilities=x.RequiredCapabilities.Remove(PartPropertySection.Capability)})),
            Copy("optional.cadoryx",p=>CadoryxArchive.RewriteManifest(p,x=>x with{Sections=x.Sections.Select(s=>s.Kind==PartPropertySection.Kind?s with{Required=false}:s).ToImmutableArray()})),
            Copy("missing-part.cadoryx",p=>CadoryxArchive.RewriteSection(p,PartPropertySection.Kind,b=>Pack(x=>x with{Owners=[..x.Owners.Select(o=>o.Definition is null?o:o with{Definition=Guid.NewGuid()})]},b))),
            Copy("bad-number.cadoryx",p=>CadoryxArchive.RewriteSection(p,PartPropertySection.Kind,b=>Pack(x=>x with{Owners=[..x.Owners.Select(o=>o with{Properties=[..o.Properties.Select(q=>q with{Type=(int)CustomPropertyType.Number})]})]},b))),
            Copy("empty.cadoryx",p=>CadoryxArchive.RewriteSection(p,PartPropertySection.Kind,b=>Pack(x=>x with{Owners=[],Sheets=[]},b))),
        })
        {
            int assets=m.Assets.Count;
            await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(file,m.Assets));Assert.Equal(assets,m.Assets.Count);
        }
        foreach(var file in new[]
        {
            Copy("configuration.cadoryx",p=>CadoryxArchive.RewriteSection(p,PartPropertySection.Kind,b=>Pack(x=>x with{Owners=[..x.Owners.Select(o=>o with{Configuration=Guid.NewGuid()})]},b))),
            Copy("version.cadoryx",p=>CadoryxArchive.RewriteManifest(p,x=>x with{Sections=x.Sections.Select(s=>s.Kind==PartPropertySection.Kind?s with{SchemaVersion=2}:s).ToImmutableArray()})),
        })
            await Assert.ThrowsAsync<NotSupportedException>(()=>storage.LoadAsync(file,m.Assets));
    }

    [Fact]
    public async Task ThePartsListShowsItsOwnColumnsAndASheetWithoutThemDrawsTheOlderThree()
    {
        await using var m=await Model.Create();
        var pin=DefinitionId.New();await m.Session.ExecuteAsync(ResourceCommands.AddPart(pin,"Pin"));
        await m.Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(3,30,RigidTransform3d.Translate(60,10,0)),"Pin",pin));
        await m.Add(pin,Text("Part number","PN-7"));
        var sheet=DrawingSheetTemplate.Create("Sheet");await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(170,110),1));
        await m.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(sheet.Id,new(30,30)));
        var drawn=m.Snapshot.DrawingSheets[sheet.Id];int pinRow=drawn.PartsList.Single(r=>r.Definition==pin).ItemNumber;
        // Without columns of its own: item, part and quantity as before, left aligned at the same places.
        var older=DrawingPageLayout.Create(m.Snapshot,drawn,1,1);
        Assert.Contains(older.Labels,l=>l is {Text:"Item",Position:{X:31,Y:35},Alignment:DrawingTextAlignment.Left});
        Assert.Contains(older.Labels,l=>l is {Text:"Part",Position:{X:42,Y:35}});Assert.Contains(older.Labels,l=>l is {Text:"Qty",Position:{X:90,Y:35}});
        Assert.Equal(DrawingPageLayout.Create(drawn,1,1).Labels.ToArray(),older.Labels.ToArray());Assert.DoesNotContain(older.Labels,l=>l.Text=="PN-7");
        ImmutableArray<DrawingPartsListColumn> columns=
        [
            new(DrawingPartsListColumnKind.ItemNumber,"No.",10,DrawingTextAlignment.Center),new(DrawingPartsListColumnKind.Name,"Part",40),
            new(DrawingPartsListColumnKind.Property,"Part number",30,DrawingTextAlignment.Left,"Part number"),
            new(DrawingPartsListColumnKind.Quantity,"Qty",12,DrawingTextAlignment.Right),
        ];
        await m.Session.ExecuteAsync(CustomPropertyCommands.SetPartsListColumns(sheet.Id,columns));
        drawn=m.Snapshot.DrawingSheets[sheet.Id];Assert.Equal(92,DrawingPartsListColumns.Width(drawn));
        var layout=DrawingPageLayout.Create(m.Snapshot,drawn,1,1);double row=30+pinRow*7+5;
        Assert.Contains(layout.Labels,l=>l is {Text:"No.",Alignment:DrawingTextAlignment.Center}&&l.Position==new Point2d(35,35));
        Assert.Contains(layout.Labels,l=>l.Text=="PN-7"&&l.Position==new Point2d(81,row)&&l.Alignment==DrawingTextAlignment.Left);
        Assert.Contains(layout.Labels,l=>l.Text=="1"&&l.Position==new Point2d(121,row)&&l.Alignment==DrawingTextAlignment.Right);
        // The block has no part number: its cell is empty. Without the document the column has no values.
        Assert.Single(layout.Labels,l=>l.Text=="PN-7");Assert.DoesNotContain(DrawingPageLayout.Create(drawn,1,1).Labels,l=>l.Text=="PN-7");
        // The table's lines: its frame, a line between columns and one under each row.
        var vertical=layout.Lines.Where(l=>l.A.X==l.B.X&&Math.Min(l.A.Y,l.B.Y)==30&&Math.Max(l.A.Y,l.B.Y)==30+7*3).Select(l=>l.A.X).Order().ToArray();
        Assert.Equal([30d,40,80,110,122],vertical);
        // A table wider than the paper, an unnamed property and a column too narrow are refused; undo goes back to the older three.
        foreach(var wrong in new ImmutableArray<DrawingPartsListColumn>[]{[..columns,new(DrawingPartsListColumnKind.Name,"Wide",200)],
            [new(DrawingPartsListColumnKind.Property,"P",20)],[new(DrawingPartsListColumnKind.Name,"Narrow",2)]})
            await Assert.ThrowsAsync<CadValidationException>(()=>m.Session.ExecuteAsync(CustomPropertyCommands.SetPartsListColumns(sheet.Id,wrong)));
        await m.Session.UndoAsync();Assert.Empty(m.Snapshot.DrawingSheets[sheet.Id].PartsListColumns);
    }

    [Fact]
    public async Task PropertyLinksInTitleBlockFieldsAndNotesShowTheDrawnModelsValuesInEveryOutput()
    {
        await using var m=await Model.Create();
        await m.Add(null,Text("Project","Atlas"));await m.Add(null,Text("Part number","DOC-1"));
        await m.Add(m.Part,Text("Part number","BR-100"));await m.Add(m.Part,CustomProperty.Linked("Volume",CustomPropertyLink.Volume));
        var sheet=DrawingSheetTemplate.Create("Sheet");var template=sheet.Template!;
        sheet=sheet with{Template=template with{TitleBlock=new(DrawingNumber:"$PRP:\"Part number\""),
            CustomFields=[new(Guid.NewGuid(),"Project","$PRP:\"Project\"",new(30,105),70)],
            Notes=[new(Guid.NewGuid(),"Volume $PRP:\"Volume\"\nKeep $PRP:\"Nothing\"",new(30,122),70)]}};
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        // Without a view the document's own values are shown; a name nobody has stays as written.
        string[] Texts()=>[..DrawingPageLayout.Create(m.Snapshot,m.Snapshot.DrawingSheets[sheet.Id],1,1).Labels.Select(l=>l.Text)];
        Assert.Contains("DOC-1",Texts());Assert.Contains("Atlas",Texts());Assert.Contains("Keep $PRP:\"Nothing\"",Texts());Assert.Contains("Volume $PRP:\"Volume\"",Texts());
        Assert.Null(DrawingPropertyText.ModelOf(m.Snapshot,m.Snapshot.DrawingSheets[sheet.Id]));
        // With the block drawn in the first view, its values come first.
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(170,90),1));
        var drawn=m.Snapshot.DrawingSheets[sheet.Id];Assert.Equal(m.Part,DrawingPropertyText.ModelOf(m.Snapshot,drawn));
        Assert.Contains("BR-100",Texts());Assert.Contains("Volume 8000.000 mm³",Texts());Assert.Contains("Atlas",Texts());Assert.DoesNotContain("DOC-1",Texts());
        Assert.Equal("BR-100 / Atlas / $PRP:\"Nope\"",DrawingPropertyText.Resolve(m.Snapshot,drawn,"$prp:\"part number\" / $PRP:\"Project\" / $PRP:\"Nope\""));
        // The stored texts stay as typed.
        Assert.Equal("$PRP:\"Part number\"",drawn.Template!.TitleBlock.DrawingNumber);
        // DXF, DWG and PDF write the values.
        var dxf=TechnicalDrawingDxf.Create(m.Snapshot);Assert.Contains("BR-100",dxf);Assert.Contains("Atlas",dxf);Assert.DoesNotContain("$PRP:\"Part number\"",dxf);
        using var files=new TestFiles();var dwg=files.PathFor("sheet.dwg");TechnicalDrawingDwg.Write(m.Snapshot,dwg);
        using(var stream=File.OpenRead(dwg))
        {
            var texts=DwgReader.Read(stream).Entities.OfType<TextEntity>().Select(t=>t.Value).ToArray();
            Assert.Contains("BR-100",texts);Assert.Contains("Atlas",texts);
        }
        var pdf=files.PathFor("sheet.pdf");TechnicalDrawingPdf.Write(m.Snapshot,pdf,"bracket");Assert.True(new FileInfo(pdf).Length>1000);
        // A long value is cut to its field instead of being refused by the PDF.
        await m.Session.ExecuteAsync(CustomPropertyCommands.Replace(m.Part,0,Text("Part number",new string('W',200))));
        var cut=DrawingPageLayout.Create(m.Snapshot,m.Snapshot.DrawingSheets[sheet.Id],1,1).Labels.Single(l=>l.Text.StartsWith("WWW",StringComparison.Ordinal));
        Assert.EndsWith("…",cut.Text);Assert.True(cut.Text.Length<200);
        TechnicalDrawingPdf.Write(m.Snapshot,files.PathFor("long.pdf"));
    }

    [Fact]
    public async Task ASheetNoteShowsItsPropertyLinksResolvedIsFramedByTheTextItShowsAndKeepsTheLinksInItsText()
    {
        await using var m=await Model.Create();
        await m.Add(m.Part,Text("Part number","BR-100"));
        var sheet=DrawingSheetTemplate.Create("Sheet");
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(170,90),1));
        var note=Guid.NewGuid();var plain=Guid.NewGuid();
        await m.Session.ExecuteAsync(DrawingSheetNoteCommands.AddNote(sheet.Id,note,"PART $PRP:\"Part number\"",new(40,40),3.5,DrawingNoteBorder.Rectangle));
        await m.Session.ExecuteAsync(DrawingSheetNoteCommands.AddNote(sheet.Id,plain,"DEBURR",new(40,60),3.5));
        var drawn=m.Snapshot.DrawingSheets[sheet.Id];
        // The stored note keeps its link, so it is edited with it; what is shown is the drawn part's value.
        Assert.Equal("PART $PRP:\"Part number\"",drawn.SheetNotes.Single(n=>n.Id==note).Text);
        var shown=DrawingPropertyText.WithResolvedNotes(m.Snapshot,drawn);
        Assert.Equal("PART BR-100",shown.SheetNotes.Single(n=>n.Id==note).Text);Assert.Equal("DEBURR",shown.SheetNotes.Single(n=>n.Id==plain).Text);
        Assert.Equal(["PART BR-100"],DrawingPageLayout.Create(m.Snapshot,drawn,1,1).Labels.Where(l=>l.Note==note).Select(l=>l.Text).ToArray());
        // The note is framed and hit by the text it shows, which is shorter than its link.
        var typed=DrawingSheetNotes.Box(drawn,drawn.SheetNotes.Single(n=>n.Id==note));var value=DrawingSheetNotes.Box(shown,shown.SheetNotes.Single(n=>n.Id==note));
        Assert.True(value.Right<typed.Right-5,$"{value.Right} {typed.Right}");
        var beyond=new Point2d(typed.Right-1,(typed.Top+typed.Bottom)/2);
        Assert.Equal(note,DrawingSheetNotes.NoteAt(drawn,beyond)?.Id);Assert.Null(DrawingSheetNotes.NoteAt(shown,beyond));
        // A sheet whose notes hold no link is shown as it is.
        var unlinked=drawn with{SheetNotes=[..drawn.SheetNotes.Where(n=>n.Id==plain)]};
        Assert.Same(unlinked,DrawingPropertyText.WithResolvedNotes(m.Snapshot,unlinked));
        // The outputs write the value.
        var dxf=TechnicalDrawingDxf.Create(m.Snapshot);Assert.Contains("PART BR-100",dxf);Assert.DoesNotContain("$PRP:\"Part number\"",dxf);
    }

    [Fact]
    public async Task ALibraryPartComesWithItsPartNumberAndTheBomCsvHasAColumnForEachProperty()
    {
        await using var m=await Model.Create();
        var bolt=new StandardPartSpec(StandardPartKind.HexBolt,"M8",30);
        await m.Session.ExecuteAsync(new InsertStandardPartCommand(bolt,RigidTransform3d.Translate(80,0,0)));
        var part=m.Snapshot.Definitions.Values.OfType<PartDefinition>().Single(p=>p.Name==bolt.DisplayName).Id;
        Assert.Equal(bolt.DisplayName,CustomPropertyValues.Find(m.Snapshot,part,"Part number"));Assert.False(string.IsNullOrEmpty(CustomPropertyValues.Find(m.Snapshot,part,"Description")));
        await m.Add(m.Part,Text("Vendor","=HYPERLINK(1)"));await m.Add(m.Part,Text("Part number","BR-100"));
        // The delivery's BOM CSV: its columns of before, then one for each property in the order the BOM panel shows them.
        var bom=BillOfMaterials.Create(m.Snapshot);var names=CustomPropertyValues.NamesOf(m.Snapshot,bom.Parts.Select(p=>p.DefinitionId));
        Assert.Equal(["Description","Part number","Vendor"],names.Order(StringComparer.Ordinal));
        string[] Cells(string line)=>[..line.Split(',').Select(c=>c.Trim('"'))];
        using var files=new TestFiles();var path=files.PathFor("bom.csv");
        await new DocumentDeliveryService(new CadDocumentStorage(),m.Kernel).WriteAsync(m.Snapshot,m.Assets,path,new(DeliveryOutput.BomCsv));
        var bytes=File.ReadAllBytes(path);Assert.Equal([0xEF,0xBB,0xBF],bytes[..3]);
        var lines=File.ReadAllLines(path);var header=Cells(lines[0]);
        Assert.Equal("DefinitionId,Name,Quantity,BodiesPerInstance,UnitVolumeMm3,UnitMassKg,TotalMassKg,VisibleOnly,DocumentId,StateId".Split(','),header[..10]);
        Assert.Equal(names,header[10..]);
        string Value(DefinitionId owner,string name)=>Cells(lines.Single(l=>l.StartsWith("\""+owner,StringComparison.Ordinal)))[Array.IndexOf(header,name)];
        Assert.Equal("BR-100",Value(m.Part,"Part number"));Assert.Equal(bolt.DisplayName,Value(part,"Part number"));
        // A part without the property has an empty cell; a value a spreadsheet would run as a formula is written as text.
        Assert.Equal("",Value(part,"Vendor"));Assert.Equal("'=HYPERLINK(1)",Value(m.Part,"Vendor"));
        // Without properties the file has the columns of before.
        Assert.Equal(EngineeringReport.Csv(bom),EngineeringReport.Csv(bom,DocumentSnapshot.Create("None")));
        Assert.Equal(10,EngineeringReport.Csv(bom).Split("\r\n")[0].Split(',').Length);
    }

    [Fact]
    public async Task APartLinkedFromAnotherFileKeepsItsProperties()
    {
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        await using var source=await Model.Create();
        await source.Add(null,Text("Description","Mounting bracket"));await source.Add(null,CustomProperty.Linked("File",CustomPropertyLink.FileName));
        var sourcePath=files.PathFor("bracket-source.cadoryx");await source.Session.SaveAsync(storage,sourcePath);
        var initial=DocumentSnapshot.Create("Assembly");
        await using var target=new CadDocumentSession(initial,source.Assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        var partId=DefinitionId.New();
        await target.ExecuteAsync(ExternalPartCommands.Link(storage,sourcePath,new(initial.Id,[]),partId,ComponentSlotId.New(),"Bracket",source.Part,files.PathFor("assembly.cadoryx")));
        // A file of one part gives its own properties to the part; its file name is kept as typed text.
        var list=target.Snapshot.CustomProperties.Of(partId);
        Assert.Equal(["Description","File"],list.Select(p=>p.Name));Assert.Equal(CustomPropertyLink.None,list[1].Link);
        Assert.Equal("bracket-source",CustomPropertyValues.Find(target.Snapshot,partId,"File"));
    }
}
