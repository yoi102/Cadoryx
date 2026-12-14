using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Commands;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): editing the custom properties of the document (owner null) or of a
/// part or assembly definition. Each change is one step to undo.
/// </summary>
public static class CustomPropertyCommands
{
    private static ImmutableArray<CustomProperty> Owned(DocumentSnapshot document,DefinitionId? owner)
    {
        if(owner is {} id&&!document.Definitions.ContainsKey(id))
            throw CadMessage.Failure("Commands.CustomPropertyOwnerMissing","The part or assembly whose properties were edited is gone.");
        return document.CustomProperties.Of(owner);
    }
    private static DocumentSnapshot With(DocumentSnapshot document,DefinitionId? owner,ImmutableArray<CustomProperty> list)
    {
        var book=document.CustomProperties.With(owner,list);book.Validate();
        return document with{CustomProperties=book};
    }
    private static ICadDocumentCommand Edit(Func<DocumentSnapshot,DocumentSnapshot> edit)=>
        new EditDocumentCommand(CommandText.Of("CustomPropertiesEditCommand","Edit custom properties"),edit);
    /// <summary>Adds <paramref name="property"/> at the end of the list.</summary>
    public static ICadDocumentCommand Add(DefinitionId? owner,CustomProperty property)=>Edit(document=>With(document,owner,Owned(document,owner).Add(property)));
    /// <summary>Puts <paramref name="property"/> in place of the one at <paramref name="index"/> (its name, type, value or link changed).</summary>
    public static ICadDocumentCommand Replace(DefinitionId? owner,int index,CustomProperty property)=>Edit(document=>
    {
        var list=Owned(document,owner);Check(list,index);
        return list[index]==property?document:With(document,owner,list.SetItem(index,property));
    });
    public static ICadDocumentCommand Remove(DefinitionId? owner,int index)=>Edit(document=>
    {
        var list=Owned(document,owner);Check(list,index);
        return With(document,owner,list.RemoveAt(index));
    });
    /// <summary>Moves the property at <paramref name="index"/> by <paramref name="offset"/> places (up when negative).</summary>
    public static ICadDocumentCommand Move(DefinitionId? owner,int index,int offset)=>Edit(document=>
    {
        var list=Owned(document,owner);Check(list,index);
        int target=Math.Clamp(index+offset,0,list.Length-1);
        return target==index?document:With(document,owner,list.RemoveAt(index).Insert(target,list[index]));
    });
    /// <summary>Puts <paramref name="properties"/> in place of the owner's whole list.</summary>
    public static ICadDocumentCommand Set(DefinitionId? owner,ImmutableArray<CustomProperty> properties)=>Edit(document=>
    {
        var list=Owned(document,owner);
        return list.SequenceEqual(properties)?document:With(document,owner,properties);
    });
    /// <summary>
    /// 2026-12-10: the properties a part linked from another file takes: the source part's own, else (a file of one part) the source
    /// document's. A linked file name would name this document, so it is kept as the source's file name, typed.
    /// </summary>
    public static CustomPropertyBook Linked(CustomPropertyBook target,DocumentSnapshot source,DefinitionId sourcePart,DefinitionId targetPart,string sourceFileName)
    {
        var list=source.CustomProperties.Of(sourcePart);
        if(list.IsEmpty&&source.Definitions.Values.OfType<PartDefinition>().Count()==1)list=source.CustomProperties.Of(null);
        if(list.IsEmpty)return target;
        var name=sourceFileName.Length>CustomProperty.MaximumValueLength?sourceFileName[..CustomProperty.MaximumValueLength]:sourceFileName;
        var next=target.With(targetPart,[..list.Select(p=>p.Link==CustomPropertyLink.FileName?new CustomProperty(p.Name,CustomPropertyType.Text,name):p)]);
        next.Validate();return next;
    }
    private static void Check(ImmutableArray<CustomProperty> list,int index)
    {
        if(index<0||index>=list.Length)throw CadMessage.Failure("Commands.CustomPropertyMissing","The property is gone; it may have been removed meanwhile.");
    }
    /// <summary>2026-12-10: the parts list's own columns of a sheet; an empty list goes back to the three columns of earlier versions.</summary>
    public static ICadDocumentCommand SetPartsListColumns(Guid sheetId,ImmutableArray<DrawingPartsListColumn> columns)=>
        new EditDocumentCommand(CommandText.Of("PartsListColumnsCommand","Set parts list columns"),document=>
        {
            if(!document.DrawingSheets.TryGetValue(sheetId,out var sheet))throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
            if(columns.IsDefault)columns=[];
            if(sheet.PartsListColumns.IsDefaultOrEmpty&&columns.IsEmpty||sheet.PartsListColumns.SequenceEqual(columns))return document;
            DrawingPartsListColumns.Validate(columns);
            var next=sheet with{PartsListColumns=columns};next.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)};
        });
}

/// <summary>
/// 2026-12-10: after every command, the custom properties of definitions that are gone are dropped and the surface area of each body
/// geometry a linked area needs is measured by the kernel (bodies it cannot measure keep an unknown area, shown empty, and are tried again
/// after the next command).
/// </summary>
internal static class CustomPropertyUpdate
{
    public static async Task<DocumentSnapshot> ApplyAsync(DocumentCommandContext context,DocumentSnapshot next,CancellationToken token)
    {
        if(next.StateId==context.Snapshot.StateId)return next;
        var book=next.CustomProperties.Prune(next);
        if(!ReferenceEquals(book,next.CustomProperties))next=next with{CustomProperties=book};
        var missing=CustomPropertyValues.UnmeasuredAreas(next).ToArray();
        if(missing.Length==0||context.Kernel is not IGeometryInspector inspector)return next;
        var paths=next.EnumerateOccurrences().GroupBy(o=>o.DefinitionId).ToDictionary(g=>g.Key,g=>g.First().Path);
        var instances=missing.Where(b=>paths.ContainsKey(b.PartId)).Select(b=>new GeometryInstance(paths[b.PartId],b.Id,b.Geometry,RigidTransform3d.Identity)).ToArray();
        var areas=next.CustomProperties.SurfaceAreas.ToBuilder();
        foreach(var chunk in instances.Chunk(256))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var inspection=await inspector.InspectAsync(chunk,context.Assets,token).ConfigureAwait(false);
                foreach(var (body,instance) in inspection.Bodies.Zip(chunk))
                    if(double.IsFinite(body.AreaMm2)&&body.AreaMm2>=0)areas[instance.Geometry.Revision]=body.AreaMm2;
            }
            // The measurement is a courtesy of every command: whatever the kernel cannot measure (an OCCT failure keeps its mapped .NET
            // type, e.g. ArgumentException or a NullReferenceException, see OCCT.Native.StandardFailure) stays unknown and is shown
            // empty. It must not fail the command, or every later one would fail on the same unmeasured body (audit of 2026-12-14).
            // Only the caller's cancellation and running out of memory go on.
            catch(Exception error) when(!(error is OperationCanceledException&&token.IsCancellationRequested)&&error is not OutOfMemoryException){}
        }
        return areas.Count==next.CustomProperties.SurfaceAreas.Count?next:next with{CustomProperties=next.CustomProperties with{SurfaceAreas=areas.ToImmutable()}};
    }
}
