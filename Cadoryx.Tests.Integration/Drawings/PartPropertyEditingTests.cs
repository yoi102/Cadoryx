using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): what both interfaces share for custom properties: the properties window's
/// model, the BOM panel's property columns and the parts list settings of the drawing windows, worked as the windows work them.
/// </summary>
public sealed class PartPropertyEditingTests
{
    private sealed class Icons:IToolboxIconProvider
    {public object ModelTree=>"";public object Properties=>"";public object Modeling=>"";public object Messages=>"";}
    private static async Task Until(Func<bool> done,Func<string>? state=null)
    {
        for(int i=0;i<500&&!done();i++)await Task.Delay(10);
        Assert.True(done(),"Not there in time: "+state?.Invoke());
    }
    private static async Task<(CadDocumentSession Session,CadDocumentViewModel Document,DefinitionId Part)> Open()
    {
        var kernel=new OcctGeometryKernel();
        var session=new CadDocumentSession(DocumentSnapshot.Create("Bracket"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,20,10,RigidTransform3d.Identity),"Block"));
        var part=session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
        return(session,new CadDocumentViewModel(session,kernel,new CadMessageLog()),part);
    }

    [Fact]
    public async Task ThePropertiesWindowsModelMakesOneChangeAtATimeAndFollowsTheModel()
    {
        var (session,document,part)=await Open();
        await using var opened=session;
        using var model=new CustomPropertiesViewModel(document,part);
        try
        {
            ImmutableArray<CustomProperty> Stored()=>session.Snapshot.CustomProperties.Of(part);
            Assert.True(model.IsEmpty);Assert.True(model.CanEdit);Assert.False(model.HasSelection);
            Assert.True(model.AddCommand.CanExecute(null));Assert.False(model.DeleteCommand.CanExecute(null));
            Assert.Equal(string.Format(Strings.CustomPropertiesTitleFormat,session.Snapshot.Definitions[part].Name),model.Title);
            Assert.Equal(CustomProperty.SuggestedNames.ToArray(),model.SuggestedNames.ToArray());Assert.Equal(4,model.Types.Length);Assert.Equal(7,model.Links.Length);

            // Add: the first usual name, chosen to be filled in; the value and the name typed are kept, one step each.
            await model.AddCommand.ExecuteAsync(null);
            Assert.Equal("Part number",Assert.Single(model.Rows).Name);Assert.Same(model.Rows[0],model.SelectedRow);
            Assert.Equal("Part number",model.Name);Assert.True(model.IsTyped);Assert.Equal(CustomPropertyType.Text,model.SelectedType!.Value);
            model.Value=" BR-100 ";await model.CommitValueAsync();
            Assert.Equal("BR-100",CustomPropertyValues.Find(session.Snapshot,part,"Part number"));Assert.Equal("BR-100",model.Value);
            model.Name="Drawing number";await model.CommitNameAsync();
            Assert.Equal("Drawing number",Assert.Single(Stored()).Name);Assert.Equal("BR-100",Stored()[0].Value);
            // A second row: the next usual name not taken.
            await model.AddCommand.ExecuteAsync(null);
            Assert.Equal(["Drawing number","Part number"],model.Rows.Select(r=>r.Name));Assert.Equal(1,model.SelectedRow!.Index);

            // A number: chosen at once; a value that is not one is refused, says why and is put back.
            model.SelectedType=model.Types.Single(t=>t.Value==CustomPropertyType.Number);
            await Until(()=>Stored()[1].Type==CustomPropertyType.Number&&model.SelectedRow?.Property.Type==CustomPropertyType.Number);
            model.Value="three";await model.CommitValueAsync();
            Assert.NotEqual("",model.Status);Assert.Equal("",model.Value);Assert.Equal("",Stored()[1].Value);
            model.Value="3";await model.CommitValueAsync();Assert.Equal("",model.Status);Assert.Equal("3",Stored()[1].Value);
            Assert.Equal(Strings.CustomPropertyTypeNumber,model.SelectedRow!.TypeName);

            // A link: the row follows the model, its value shown and not typed.
            model.SelectedLink=model.Links.Single(l=>l.Value==CustomPropertyLink.Volume);
            await Until(()=>Stored()[1].Link==CustomPropertyLink.Volume&&model.SelectedRow?.Property.IsLinked==true);
            var linked=model.SelectedRow!;
            Assert.False(model.IsTyped);Assert.Equal(Strings.CustomPropertyLinkVolume,linked.ValueOrLink);Assert.Equal("8000.000 mm³",linked.Evaluated);
            Assert.Equal(linked.Evaluated,model.Value);
            // The model changes: the value shown follows, the row stays chosen.
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(60,0,0)),"Lug",part));
            await Until(()=>model.SelectedRow?.Evaluated=="9000.000 mm³",()=>model.SelectedRow?.Evaluated??"");
            Assert.Equal(1,model.SelectedRow!.Index);Assert.Equal("9000.000 mm³",model.Value);

            // Moved up and down, then deleted; undo follows.
            Assert.True(model.MoveUpCommand.CanExecute(null));Assert.False(model.MoveDownCommand.CanExecute(null));
            await model.MoveUpCommand.ExecuteAsync(null);
            Assert.Equal(["Part number","Drawing number"],Stored().Select(p=>p.Name));Assert.Equal(0,model.SelectedRow!.Index);Assert.Equal("Part number",model.Name);
            await model.DeleteCommand.ExecuteAsync(null);
            Assert.Equal("Drawing number",Assert.Single(Stored()).Name);Assert.Equal("Drawing number",model.SelectedRow!.Name);
            await session.UndoAsync();
            await Until(()=>model.Rows.Length==2);Assert.Equal("Part number",model.Rows[0].Name);

            // Esc in a box: the text put back from the document.
            model.SelectedRow=model.Rows[1];model.Name="Typed";model.Fill();Assert.Equal("Drawing number",model.Name);
            // A name taken already is refused.
            model.Name="PART NUMBER";await model.CommitNameAsync();
            Assert.NotEqual("",model.Status);Assert.Equal("Drawing number",model.Name);Assert.Equal("Drawing number",Stored()[1].Name);
        }
        finally{document.Detach();}

        // The document's own properties, and a part that is not there (any longer): nothing to change.
        var (other,owner,_)=await Open();
        await using var second=other;
        try
        {
            using var documentProperties=new CustomPropertiesViewModel(owner,null);
            Assert.Equal(string.Format(Strings.CustomPropertiesTitleFormat,owner.DisplayName),documentProperties.Title);
            await documentProperties.AddCommand.ExecuteAsync(null);
            Assert.Equal("Part number",Assert.Single(other.Snapshot.CustomProperties.Of(null)).Name);
            using var gone=new CustomPropertiesViewModel(owner,DefinitionId.New());
            Assert.True(gone.IsOwnerMissing);Assert.False(gone.CanEdit);Assert.False(gone.AddCommand.CanExecute(null));Assert.True(gone.IsEmpty);
        }
        finally{owner.Detach();}
    }

    [Fact]
    public async Task TheBomPanelShowsAColumnForEachPropertyAndThePartsListSettingsSetTheSheetsColumns()
    {
        var (session,document,part)=await Open();
        await using var opened=session;
        var panel=new BomToolboxViewModel(new Icons());
        try
        {
            int changed=0;panel.PropertyColumnsChanged+=(_,_)=>changed++;
            panel.Bind(document);
            await Until(()=>panel.Parts.Length==1);Assert.Empty(panel.PropertyColumns);
            var bolt=new StandardPartSpec(StandardPartKind.HexBolt,"M8",30);
            await session.ExecuteAsync(new InsertStandardPartCommand(bolt,RigidTransform3d.Translate(80,0,0)));
            await Until(()=>panel.Parts.Length==2&&panel.PropertyColumns.Length==2,()=>string.Join(", ",panel.PropertyColumns));
            Assert.Equal(["Description","Part number"],panel.PropertyColumns.Order(StringComparer.Ordinal));Assert.True(changed>0);
            await session.ExecuteAsync(CustomPropertyCommands.Add(part,new("Vendor",CustomPropertyType.Text,"ACME")));
            await Until(()=>panel.PropertyColumns.Contains("Vendor"));
            var block=panel.Parts.Single(p=>p.DefinitionId==part);var bolts=panel.Parts.Single(p=>p.DefinitionId!=part);
            Assert.Equal("ACME",panel.PropertyValue(block,"Vendor"));Assert.Equal("",panel.PropertyValue(bolts,"Vendor"));
            Assert.Equal(bolt.DisplayName,panel.PropertyValue(bolts,"Part number"));Assert.Equal("",panel.PropertyValue(block,"Part number"));
            // The columns are the delivery's BOM CSV's.
            Assert.Equal(CustomPropertyValues.NamesOf(session.Snapshot,BillOfMaterials.Create(session.Snapshot).Parts.Select(p=>p.DefinitionId)).ToArray(),panel.PropertyColumns.ToArray());

            // The parts list settings: the older three while the sheet has none of its own.
            var sheet=DrawingSheetTemplate.Create("Sheet");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(170,110),1));
            await session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(sheet.Id,new(30,30)));
            TechnicalDrawingSheet Sheet()=>session.Snapshot.DrawingSheets[sheet.Id];
            var rows=DrawingPartsListColumnsEditor.Rows(Sheet());
            Assert.Equal([DrawingPartsListColumnKind.ItemNumber,DrawingPartsListColumnKind.Name,DrawingPartsListColumnKind.Quantity],rows.Select(r=>r.Column.Kind));
            Assert.Empty(Sheet().PartsListColumns);Assert.StartsWith("Item · ",rows[0].Name);
            Assert.Equal(["Description","Part number","Vendor"],DrawingPartsListColumnsEditor.PropertyNames(session.Snapshot,Sheet()).Order(StringComparer.Ordinal));
            // Added: a column for a property no column shows yet, then for another.
            await session.ExecuteAsync(DrawingPartsListColumnsEditor.Add(session.Snapshot,Sheet()));
            await session.ExecuteAsync(DrawingPartsListColumnsEditor.Add(session.Snapshot,Sheet()));
            var columns=Sheet().PartsListColumns;Assert.Equal(5,columns.Length);
            Assert.All(columns.Skip(3),c=>{Assert.Equal(DrawingPartsListColumnKind.Property,c.Kind);Assert.Equal(c.Property,c.Header);});
            Assert.NotEqual(columns[3].Property,columns[4].Property);
            Assert.Contains(DrawingPageLayout.Create(session.Snapshot,Sheet(),1,1).Labels,l=>l.Text==columns[4].Header);
            // Moved; what it shows changed: a header that was the old caption follows, one typed stays.
            await session.ExecuteAsync(DrawingPartsListColumnsEditor.Move(Sheet(),4,-4));
            Assert.Equal(columns[4],Sheet().PartsListColumns[0]);Assert.False(DrawingPartsListColumnsEditor.CanMove(Sheet(),0,-1));
            Assert.True(DrawingPartsListColumnsEditor.CanMove(Sheet(),4,-1));Assert.False(DrawingPartsListColumnsEditor.CanMove(Sheet(),4,1));
            var item=Sheet().PartsListColumns[1];Assert.Equal(DrawingPartsListColumnKind.ItemNumber,item.Kind);
            var quantity=DrawingPartsListColumnsEditor.WithKind(Sheet(),item,DrawingPartsListColumnKind.Quantity,null);
            Assert.Equal(DrawingPartsListColumns.Caption(DrawingPartsListColumnKind.Quantity,Sheet().Template?.Language),quantity.Header);Assert.Null(quantity.Property);
            var vendor=DrawingPartsListColumnsEditor.WithKind(Sheet(),item with{Header="No."},DrawingPartsListColumnKind.Property,"Vendor");
            Assert.Equal("No.",vendor.Header);Assert.Equal("Vendor",vendor.Property);
            await session.ExecuteAsync(DrawingPartsListColumnsEditor.Replace(Sheet(),1,quantity with{WidthMm=14,Alignment=DrawingTextAlignment.Right}));
            Assert.Equal(quantity with{WidthMm=14,Alignment=DrawingTextAlignment.Right},Sheet().PartsListColumns[1]);
            // Removed, down to one column; back to the defaults, and undo goes back to the columns before.
            while(DrawingPartsListColumnsEditor.CanRemove(Sheet()))await session.ExecuteAsync(DrawingPartsListColumnsEditor.Remove(Sheet(),0));
            Assert.Single(Sheet().PartsListColumns);
            await session.ExecuteAsync(DrawingPartsListColumnsEditor.Defaults(Sheet()));Assert.Empty(Sheet().PartsListColumns);
            await session.UndoAsync();Assert.Single(Sheet().PartsListColumns);
        }
        finally{panel.Bind(null);document.Detach();}
    }
}
