using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>2026-12-10: what a column of the parts list shows: the item number, the quantity, the part's name or one of its custom properties.</summary>
public enum DrawingPartsListColumnKind { ItemNumber=0, Quantity=1, Name=2, Property=3 }

/// <summary>2026-12-10: where a text sits in its column or field.</summary>
public enum DrawingTextAlignment { Left=0, Center=1, Right=2 }

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): one column of a sheet's parts list, with its header text, width in
/// millimetres and alignment; <see cref="Property"/> names the custom property a property column shows (a part without it shows an
/// empty cell).
/// </summary>
public sealed record DrawingPartsListColumn(DrawingPartsListColumnKind Kind,string Header,double WidthMm,
    DrawingTextAlignment Alignment=DrawingTextAlignment.Left,string? Property=null)
{
    public const int MaximumHeaderLength=48;
    public const double MinimumWidthMm=5,MaximumWidthMm=200;
    public void Validate()
    {
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Alignment)||Header is null||Header.Length>MaximumHeaderLength||Header.Any(char.IsControl)||
           !double.IsFinite(WidthMm)||WidthMm is <MinimumWidthMm or >MaximumWidthMm||
           (Kind==DrawingPartsListColumnKind.Property)!=(Property is not null)||Property is not null&&!CustomProperty.IsValidName(Property))
            throw CadMessage.Failure("Db.PartsListColumnInvalid","A parts list column needs a header of up to 48 characters, a width of 5–200 mm and, for a property, the property's name.");
    }
}

/// <summary>2026-12-10: the columns of parts lists; a sheet without its own columns keeps the three of earlier versions.</summary>
public static class DrawingPartsListColumns
{
    public const int MaximumColumns=16;
    /// <summary>The width of the older table, whose columns are item (10 mm), part (48 mm) and quantity (12 mm).</summary>
    public const double DefaultWidthMm=70;
    public static string Caption(DrawingPartsListColumnKind kind,DrawingCaptionLanguage? language)=>(kind,language) switch
    {
        (DrawingPartsListColumnKind.ItemNumber,DrawingCaptionLanguage.Chinese)=>"序号",(DrawingPartsListColumnKind.ItemNumber,DrawingCaptionLanguage.Japanese)=>"番号",
        (DrawingPartsListColumnKind.ItemNumber,_)=>"Item",
        (DrawingPartsListColumnKind.Name,DrawingCaptionLanguage.Chinese)=>"零件",(DrawingPartsListColumnKind.Name,DrawingCaptionLanguage.Japanese)=>"部品",
        (DrawingPartsListColumnKind.Name,_)=>"Part",
        (DrawingPartsListColumnKind.Quantity,DrawingCaptionLanguage.Chinese or DrawingCaptionLanguage.Japanese)=>"数量",
        (DrawingPartsListColumnKind.Quantity,_)=>"Qty",
        _=>"",
    };
    /// <summary>The columns the older table draws, as columns: the start of a sheet's own.</summary>
    public static ImmutableArray<DrawingPartsListColumn> Defaults(DrawingCaptionLanguage? language)=>
    [
        new(DrawingPartsListColumnKind.ItemNumber,Caption(DrawingPartsListColumnKind.ItemNumber,language),10),
        new(DrawingPartsListColumnKind.Name,Caption(DrawingPartsListColumnKind.Name,language),48),
        new(DrawingPartsListColumnKind.Quantity,Caption(DrawingPartsListColumnKind.Quantity,language),12),
    ];
    /// <summary>The columns <paramref name="sheet"/> draws.</summary>
    public static ImmutableArray<DrawingPartsListColumn> Of(TechnicalDrawingSheet sheet)=>
        sheet.PartsListColumns.IsDefaultOrEmpty?Defaults(sheet.Template?.Language):sheet.PartsListColumns;
    public static double Width(TechnicalDrawingSheet sheet)=>sheet.PartsListColumns.IsDefaultOrEmpty?DefaultWidthMm:sheet.PartsListColumns.Sum(c=>c.WidthMm);
    public static void Validate(ImmutableArray<DrawingPartsListColumn> columns)
    {
        if(columns.IsDefault||columns.Length>MaximumColumns)throw CadMessage.Failure("Db.PartsListColumnsTooMany","A parts list has at most 16 columns.");
        foreach(var column in columns)(column??throw CadMessage.Failure("Db.PartsListColumnInvalid","A parts list column needs a header of up to 48 characters, a width of 5–200 mm and, for a property, the property's name.")).Validate();
    }
    /// <summary>
    /// The parts table with its own columns, as the older one draws it: a header row and one row of 7 mm per part, each text 1 mm
    /// inside its column, shrunk to the column. <paramref name="property"/> gives a part's property by name (null: none).
    /// </summary>
    internal static void Add(TechnicalDrawingSheet sheet,Point2d table,Func<DefinitionId,string,string?>? property,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels)
    {
        // The parts list's rows, else one for each balloon number, as the older table has them.
        var rows=!sheet.PartsList.IsDefaultOrEmpty?sheet.PartsList.Select(r=>(r.ItemNumber,PartName:r.Name,r.Quantity,Definition:(DefinitionId?)r.Definition)).ToArray():
            sheet.Balloons.GroupBy(b=>b.ItemNumber).OrderBy(g=>g.Key).Select(g=>g.First()).Select(b=>(b.ItemNumber,b.PartName,b.Quantity,Definition:(DefinitionId?)b.Source.DefinitionId)).ToArray();
        var columns=sheet.PartsListColumns;double width=columns.Sum(c=>c.WidthMm),height=7*(rows.Length+1);
        void Line(double x1,double y1,double x2,double y2)=>lines.Add(new(new(x1,y1),new(x2,y2),false,.18));
        Line(table.X,table.Y,table.X+width,table.Y);Line(table.X+width,table.Y,table.X+width,table.Y+height);
        Line(table.X+width,table.Y+height,table.X,table.Y+height);Line(table.X,table.Y+height,table.X,table.Y);
        double left=table.X;
        foreach(var column in columns)
        {
            if(left>table.X)Line(left,table.Y,left,table.Y+height);
            void Cell(double baseline,string text,double size)
            {
                if(text.Length==0)return;
                double room=column.WidthMm-2;text=DrawingTextFit.Clip(text,room);
                double x=column.Alignment switch{DrawingTextAlignment.Center=>left+column.WidthMm/2,DrawingTextAlignment.Right=>left+column.WidthMm-1,_=>left+1};
                labels.Add(new DrawingPageLabel(new(x,baseline),text,size,MaxWidthMm:room){Alignment=column.Alignment});
            }
            Cell(table.Y+5,column.Header,2.4);
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];
                Cell(table.Y+(i+1)*7+5,column.Kind switch
                {
                    DrawingPartsListColumnKind.ItemNumber=>row.ItemNumber.ToString(CultureInfo.InvariantCulture),
                    DrawingPartsListColumnKind.Quantity=>row.Quantity.ToString(CultureInfo.InvariantCulture),
                    DrawingPartsListColumnKind.Name=>row.PartName,
                    _=>row.Definition is {} definition&&property?.Invoke(definition,column.Property!) is {} value?value:"",
                },2.6);
            }
            left+=column.WidthMm;
        }
        for(int i=0;i<rows.Length;i++)Line(table.X,table.Y+(i+1)*7,table.X+width,table.Y+(i+1)*7);
    }
}

/// <summary>2026-12-10: texts cut to what a field can print legibly.</summary>
public static class DrawingTextFit
{
    /// <summary>
    /// <paramref name="text"/>, cut with an ellipsis where it would have to shrink below <paramref name="minimumSizeMm"/> to fit
    /// <paramref name="widthMm"/> (estimating three quarters of the size for a Latin character, a full size for W, M and a wide character), so PDF output,
    /// which refuses text below 1.5 mm, keeps a long property value.
    /// </summary>
    public static string Clip(string text,double widthMm,double minimumSizeMm=1.6)
    {
        double room=widthMm/minimumSizeMm,used=0;int index=0;
        var runes=text.EnumerateRunes().ToArray();
        static double Em(Rune rune)=>rune.Value>=0x2E80?1.05:rune.Value is 'W' or 'M' or 'm' or 'w' or '@' or '%'?1:.75;
        if(runes.Sum(Em)<=room)return text;
        var kept=new System.Text.StringBuilder();
        for(;index<runes.Length&&used+Em(runes[index])+1<=room;index++){used+=Em(runes[index]);kept.Append(runes[index].ToString());}
        return kept.Append('…').ToString();
    }
}
