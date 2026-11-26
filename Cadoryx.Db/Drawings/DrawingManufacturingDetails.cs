using System.Collections.Immutable;

namespace Cadoryx.Db.Drawings;

/// <summary>One row of the revision table.</summary>
public sealed record DrawingRevision(string Mark,string Description,string Date,string By)
{
    public void Validate()
    {
        static void Text(string? value,int length,bool required)
        {
            if(value is null||value.Length>length||value.Any(char.IsControl)||required&&string.IsNullOrWhiteSpace(value))
                throw CadMessage.Failure("Db.RevisionNeedsMarkUp8","A revision needs a mark (up to 8 characters) and one line of description (80), date (16) and name (28).");
        }
        Text(Mark,8,true);Text(Description,80,true);Text(Date,16,false);Text(By,28,false);
    }
    /// <summary>Reads one row per line: mark | description | date | by.</summary>
    public static ImmutableArray<DrawingRevision> Parse(string? text)
    {
        var rows=ImmutableArray.CreateBuilder<DrawingRevision>();
        foreach(var line in (text??"").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var cells=line.Split('|',StringSplitOptions.TrimEntries);
            if(cells.Length is <2 or >4)throw CadMessage.Failure("Db.WriteRevisionLineMarkDescription","Write one revision per line: mark | description | date | by.");
            rows.Add(new(cells[0],cells[1],cells.ElementAtOrDefault(2)??"",cells.ElementAtOrDefault(3)??""));
        }
        return rows.ToImmutable();
    }
    public static string Format(IEnumerable<DrawingRevision> rows)=>string.Join(Environment.NewLine,rows.Select(r=>$"{r.Mark} | {r.Description} | {r.Date} | {r.By}"));
}

/// <summary>
/// The centre line of a complete cylinder in a view: a cross where it is seen end-on, otherwise a chain line along its axis, both extended past
/// the outline. The axis and length come from the exact size evidence of the face.
/// </summary>
public sealed record DrawingCentreMark(Guid Id,Guid ViewId,DrawingTopologyReference Source,DrawingCylinderSizeEvidence? Size,double ExtensionMm=3,string? StaleReason=null)
{
    public void Validate(DocumentId document)
    {
        DrawingAnnotationGuard.Common(Id,ViewId,new(0,0),StaleReason);Source.Validate(document);
        if(Source.Geometry!=DrawingAttachmentGeometry.CylinderFace||StaleReason is null&&Size is null||!double.IsFinite(ExtensionMm)||ExtensionMm is <0 or >50)
            throw CadMessage.Failure("Db.CentreLineNeedsCompleteCylinder","A centre line needs a complete cylinder and an extension up to 50 mm.");
        if(Size is {} size){size.Validate(document);if(size.Source!=Source)throw CadMessage.Failure("Db.CentreLineEvidenceDifferentAttachment","Centre line evidence has a different attachment.");}
    }
}

public enum DrawingWeldKind { Fillet=0,SquareButt=1,VButt=2,BevelButt=3,UButt=4,JButt=5,Plug=6,Spot=7,Seam=8 }
public enum DrawingWeldSide { Arrow=0,Other=1,Both=2 }
public enum DrawingWeldContour { None=0,Flat=1,Convex=2,Concave=3 }

/// <summary>The fields of an ISO 2553 weld symbol beyond a plain fillet: kind, side, intermittent welds, field weld, contour and the tail.</summary>
public sealed record DrawingWeldDetail(DrawingWeldKind Kind=DrawingWeldKind.Fillet,DrawingWeldSide Side=DrawingWeldSide.Arrow,
    int? Count=null,double? LengthMm=null,double? PitchMm=null,bool FieldWeld=false,DrawingWeldContour Contour=DrawingWeldContour.None,string Tail="")
{
    public void Validate()
    {
        static bool Size(double? v)=>v is null||double.IsFinite(v.Value)&&v is >0 and <=100000;
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Side)||!Enum.IsDefined(Contour)||Count is <1 or >9999||!Size(LengthMm)||!Size(PitchMm)||
            Tail is null||Tail.Length>40||Tail.Any(char.IsControl))throw CadMessage.Failure("Db.InvalidWeldSymbolFields","Invalid weld symbol fields.");
        if((Count is not null||PitchMm is not null)&&LengthMm is null||PitchMm is not null&&Count is null)
            throw CadMessage.Failure("Db.IntermittentWeldGivesNumberLength","An intermittent weld gives the number, the length and the gap between welds.");
    }
    /// <summary>n × l (e), l, or nothing.</summary>
    public string LengthText=>LengthMm is not {} length?"":(Count is {} count?FormattableString.Invariant($"{count}×"):"")+FormattableString.Invariant($"{length:0.##}")+
        (PitchMm is {} pitch?FormattableString.Invariant($"({pitch:0.##})"):"");
}
