using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>What a parts list column shows, as the drawing windows name it.</summary>
public sealed record DrawingPartsListColumnKindChoice(DrawingPartsListColumnKind Kind,string Name);
/// <summary>How a parts list column aligns its texts, as the drawing windows name it.</summary>
public sealed record DrawingTextAlignmentChoice(DrawingTextAlignment Alignment,string Name);
/// <summary>A column in the list of the parts list settings: its header, what it shows and its width.</summary>
public sealed record DrawingPartsListColumnRow(int Index,DrawingPartsListColumn Column,string Name);

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the parts list settings of both drawing windows. The list shows the
/// columns the sheet draws (the older three while it has none of its own); each change sets the sheet's whole list of columns with
/// one undoable command, from which on the sheet has columns of its own until "Default columns" gives them up again.
/// </summary>
public static class DrawingPartsListColumnsEditor
{
    public static ImmutableArray<DrawingPartsListColumnKindChoice> Kinds()=>
    [
        new(DrawingPartsListColumnKind.ItemNumber,Strings.DrawingPartsListColumnItem),new(DrawingPartsListColumnKind.Name,Strings.CustomPropertyLinkPartName),
        new(DrawingPartsListColumnKind.Quantity,Strings.DrawingPartsListColumnQuantity),new(DrawingPartsListColumnKind.Property,Strings.DrawingPartsListColumnProperty),
    ];
    public static ImmutableArray<DrawingTextAlignmentChoice> Alignments()=>
    [
        new(DrawingTextAlignment.Left,Strings.DrawingAlignLeft),new(DrawingTextAlignment.Center,Strings.DrawingAlignCenter),
        new(DrawingTextAlignment.Right,Strings.DrawingAlignRight),
    ];
    /// <summary>The columns <paramref name="sheet"/> draws, as rows of the list.</summary>
    public static ImmutableArray<DrawingPartsListColumnRow> Rows(TechnicalDrawingSheet sheet)
    {
        var kinds=Kinds();
        return[..DrawingPartsListColumns.Of(sheet).Select((c,i)=>new DrawingPartsListColumnRow(i,c,string.Format(CultureInfo.CurrentCulture,"{0} · {1} · {2:0.##} mm",
            c.Header.Length==0?"—":c.Header,c.Kind==DrawingPartsListColumnKind.Property?c.Property:kinds.First(k=>k.Kind==c.Kind).Name,c.WidthMm)))];
    }
    /// <summary>The names of the custom properties of the parts on the sheet's list (of every part and assembly when it has none).</summary>
    public static ImmutableArray<string> PropertyNames(DocumentSnapshot document,TechnicalDrawingSheet sheet)=>
        CustomPropertyValues.NamesOf(document,sheet.PartsList.IsDefaultOrEmpty?document.Definitions.Keys:sheet.PartsList.Select(r=>r.Definition));
    private static ICadDocumentCommand Set(TechnicalDrawingSheet sheet,ImmutableArray<DrawingPartsListColumn> columns)=>
        CustomPropertyCommands.SetPartsListColumns(sheet.Id,columns);
    /// <summary>The column at <paramref name="index"/> as <paramref name="column"/>.</summary>
    public static ICadDocumentCommand Replace(TechnicalDrawingSheet sheet,int index,DrawingPartsListColumn column)=>
        Set(sheet,DrawingPartsListColumns.Of(sheet).SetItem(index,column));
    /// <summary>
    /// The column with what it shows changed: a header that was the old kind's caption (or the old property's name) becomes the new
    /// one's; a property column takes <paramref name="property"/> (else its header) as the property's name.
    /// </summary>
    public static DrawingPartsListColumn WithKind(TechnicalDrawingSheet sheet,DrawingPartsListColumn column,DrawingPartsListColumnKind kind,string? property)
    {
        var language=sheet.Template?.Language;
        string Default(DrawingPartsListColumnKind k,string? name)=>k==DrawingPartsListColumnKind.Property?name??"":DrawingPartsListColumns.Caption(k,language);
        string name=kind==DrawingPartsListColumnKind.Property?(string.IsNullOrWhiteSpace(property)?column.Header:property.Trim()):"";
        bool defaultHeader=column.Header==Default(column.Kind,column.Property);
        return column with
        {
            Kind=kind,Property=kind==DrawingPartsListColumnKind.Property?name:null,
            Header=defaultHeader?Default(kind,name):column.Header,
        };
    }
    /// <summary>A property column at the end, for the first property of the parts no column shows yet.</summary>
    public static ICadDocumentCommand Add(DocumentSnapshot document,TechnicalDrawingSheet sheet)
    {
        var columns=DrawingPartsListColumns.Of(sheet);
        var shown=columns.Where(c=>c.Property is not null).Select(c=>c.Property!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name=PropertyNames(document,sheet).FirstOrDefault(n=>!shown.Contains(n))??CustomProperty.SuggestedNames[0];
        return Set(sheet,columns.Add(new(DrawingPartsListColumnKind.Property,name.Length>DrawingPartsListColumn.MaximumHeaderLength?
            name[..DrawingPartsListColumn.MaximumHeaderLength]:name,30,DrawingTextAlignment.Left,name)));
    }
    /// <summary>A list keeps one column at least.</summary>
    public static bool CanRemove(TechnicalDrawingSheet sheet)=>DrawingPartsListColumns.Of(sheet).Length>1;
    public static ICadDocumentCommand Remove(TechnicalDrawingSheet sheet,int index)=>Set(sheet,DrawingPartsListColumns.Of(sheet).RemoveAt(index));
    public static bool CanMove(TechnicalDrawingSheet sheet,int index,int offset)=>index+offset>=0&&index+offset<DrawingPartsListColumns.Of(sheet).Length;
    public static ICadDocumentCommand Move(TechnicalDrawingSheet sheet,int index,int offset)
    {
        var columns=DrawingPartsListColumns.Of(sheet);var column=columns[index];
        return Set(sheet,columns.RemoveAt(index).Insert(index+offset,column));
    }
    /// <summary>Back to the older three columns of the sheet's language.</summary>
    public static ICadDocumentCommand Defaults(TechnicalDrawingSheet sheet)=>Set(sheet,[]);
    /// <summary>A width typed in millimetres (the current culture's or an invariant number), or null.</summary>
    public static double? Width(string? text)=>
        double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out var value)||double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out value)?value:null;
}
