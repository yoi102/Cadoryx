using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.IO.Exchange;

public sealed record ExchangeComparison(string Aspect,string Status,string Note,double? MaximumDifference=null);
public sealed record ExchangeMeasuredFormat(string Format,string Entry,long Bytes,string Sha256,
    ExchangeModelObservation Reopened,ImmutableArray<CadDiagnostic> ExportDiagnostics,ImmutableArray<CadDiagnostic> ImportDiagnostics,
    ImmutableArray<ExchangeComparison> Comparisons)
{
    /// <summary>The length unit the file itself declares.</summary>
    public string? DeclaredUnit {get;init;}
}
public sealed record ExchangeMeasuredReport(int SchemaVersion,string DocumentId,string StateId,DateTimeOffset RecordedUtc,
    string Kernel,string Basis,DeliveryOptions Options,ImmutableArray<string> SourceAssetHashes,ExchangeModelObservation Source,ImmutableArray<ExchangeMeasuredFormat> Formats,
    ImmutableArray<string> NotMeasured)
{
    /// <summary>3: PMI, body colours and materials, and the declared unit are compared. Older reports keep the rows of their own schema.</summary>
    public const int CurrentSchema=3;
    public const string LocalBasis="Cadoryx export and Cadoryx/OCCT re-import; no external CAD result is implied";
    public static ImmutableArray<ExchangeComparison> Compare(ExchangeModelObservation source,ExchangeModelObservation reopened,string format,CadExportOptions options,string? unit=null)
        =>Compare(source,reopened,format,options,CurrentSchema,unit);
    /// <summary>The length unit a STEP or IGES file declares; null when the file does not say it plainly.</summary>
    public static string? DeclaredUnit(string format,string path)=>format is "STEP" or "IGES"?DeclaredUnit(format,File.ReadLines(path)):null;
    internal static string? DeclaredUnit(string format,IEnumerable<string> lines)
    {
        if(format=="STEP")
        {
            // LENGTH_UNIT in SI_UNIT(.MILLI.,.METRE.) form, or a conversion based unit by name.
            foreach(var line in lines)
                if(line.Contains("LENGTH_UNIT()",StringComparison.Ordinal))
                {
                    var si=System.Text.RegularExpressions.Regex.Match(line,@"SI_UNIT\s*\(\s*(\.\w+\.|\$)\s*,\s*\.METRE\.\s*\)");
                    if(si.Success)return si.Groups[1].Value switch{".MILLI."=>"millimetre",".CENTI."=>"centimetre","$"=>"metre",var prefix=>prefix.Trim('.').ToLowerInvariant()+"metre"};
                    var named=System.Text.RegularExpressions.Regex.Match(line,@"CONVERSION_BASED_UNIT\s*\(\s*'(\w+)'");
                    if(named.Success)return named.Groups[1].Value.ToLowerInvariant();
                }
            return null;
        }
        if(format=="IGES")
        {
            // Global parameter 15 is the units name, after 14 comma separated fields (Hollerith strings may hold commas).
            var text=string.Concat(lines.Where(l=>l.Length>=73&&l[72]=='G').Select(l=>l[..72].TrimEnd()));
            var fields=new List<string>();int at=0;
            while(at<text.Length&&fields.Count<15)
            {
                int digits=at;while(digits<text.Length&&char.IsAsciiDigit(text[digits]))digits++;
                if(digits>at&&digits<text.Length&&text[digits]=='H'&&int.TryParse(text[at..digits],out int length)&&digits+1+length<=text.Length)
                {fields.Add(text.Substring(digits+1,length));at=digits+1+length;}
                else{int end=text.IndexOfAny([',',';'],at);if(end<0)break;fields.Add(text[at..end].Trim());at=end;}
                if(at<text.Length&&text[at] is ',' or ';')at++;
            }
            return fields.Count==15?fields[14] switch{"MM"=>"millimetre","IN" or "INCH"=>"inch","M"=>"metre","CM"=>"centimetre",""=>null,var other=>other}:null;
        }
        return null;
    }
    /// <summary>The rows of one report schema, so that an older report is checked against its own.</summary>
    public static ImmutableArray<ExchangeComparison> Compare(ExchangeModelObservation source,ExchangeModelObservation reopened,string format,CadExportOptions options,int schema,string? unit=null)
    {
        bool occurrenceSemantics=schema>=2;var rows=ImmutableArray.CreateBuilder<ExchangeComparison>();
        void Count(string name,bool same,string note)=>rows.Add(new(name,same?"Same":"Different",note));
        double delta=new[]{Math.Abs(source.BoundsMm.Min.X-reopened.BoundsMm.Min.X),Math.Abs(source.BoundsMm.Min.Y-reopened.BoundsMm.Min.Y),
            Math.Abs(source.BoundsMm.Min.Z-reopened.BoundsMm.Min.Z),Math.Abs(source.BoundsMm.Max.X-reopened.BoundsMm.Max.X),
            Math.Abs(source.BoundsMm.Max.Y-reopened.BoundsMm.Max.Y),Math.Abs(source.BoundsMm.Max.Z-reopened.BoundsMm.Max.Z)}.Max();
        double boundsTolerance=format=="STL"?Math.Max(.00001,options.LinearDeflectionMm):.00001;
        rows.Add(new("WorldBoundsMm",delta<=boundsTolerance?"WithinTolerance":"Different",
            $"Maximum coordinate difference; tolerance {boundsTolerance:R} mm. Bounds do not prove complete geometric equivalence or maximum mesh error.",delta));
        double areaDelta=Math.Abs(source.SurfaceAreaMm2-reopened.SurfaceAreaMm2);
        rows.Add(new("SurfaceAreaMm2",areaDelta<=Math.Max(.00001,source.SurfaceAreaMm2*1e-6)?"WithinTolerance":"Different",
            "Sum counts each instance independently; no overlap subtraction. Mesh area can change with tessellation.",areaDelta));
        if(source.OtherBodies==0&&reopened.OtherBodies==0)
        {
            double volumeDelta=Math.Abs(source.KnownSolidVolumeMm3-reopened.KnownSolidVolumeMm3);
            rows.Add(new("SolidVolumeMm3",volumeDelta<=Math.Max(.00001,source.KnownSolidVolumeMm3*1e-6)?"WithinTolerance":"Different",
                "Native volume of single-solid bodies, summed per instance; no geometric equivalence claim.",volumeDelta));
        }
        else rows.Add(new("SolidVolumeMm3","NotComparable","One or both observations contain sheets, meshes, wires or mixed compounds; no inferred closed-solid volume."));
        Count("BodyInstances",source.BodyInstances==reopened.BodyInstances,"Observed body instances; flattening can change this count.");
        Count("PartDefinitionSharing",source.PartDefinitions==reopened.PartDefinitions&&source.PartReuseCounts.SequenceEqual(reopened.PartReuseCounts),
            "Sorted definition reuse counts; matching counts do not prove that the same parts share identity.");
        var sourceNames=source.Occurrences.Select(o=>(o.Name,o.DefinitionName,o.Assembly,o.Depth)).ToArray();
        var resultNames=reopened.Occurrences.Select(o=>(o.Name,o.DefinitionName,o.Assembly,o.Depth)).ToArray();
        bool sameHierarchy=sourceNames.SequenceEqual(resultNames);
        Count("HierarchyAndNames",sameHierarchy,"Ordered occurrence depth, names and assembly/part kinds; reader-created wrapper nodes are included.");
        if(occurrenceSemantics)
        {
            const string pairing="Ordered occurrence graph with identical depth, names and kinds; no inferred topology or persistent identity mapping.";
            if(!sameHierarchy)
            {
                foreach(string aspect in new[]{"OccurrenceDefinitionSharing","OccurrenceTranslationsMm","OccurrenceOrientations"})
                    rows.Add(new(aspect,"NotComparable","Ordered occurrence graphs differ; no correspondence was guessed."));
            }
            else
            {
                Count("OccurrenceDefinitionSharing",source.Occurrences.Select(o=>o.DefinitionGroup).SequenceEqual(reopened.Occurrences.Select(o=>o.DefinitionGroup)),
                    "Canonical first-appearance definition groups compare the actual sharing partition, including assembly definitions. "+pairing);
                double translationDifference=0,orientationDifference=0;
                for(int index=0;index<source.Occurrences.Length;index++)
                {
                    var first=source.Occurrences[index].WorldTransform;var second=reopened.Occurrences[index].WorldTransform;
                    first.Validate();second.Validate();
                    static double MaximumCoordinate(Vector3d v)=>Math.Max(Math.Abs(v.X),Math.Max(Math.Abs(v.Y),Math.Abs(v.Z)));
                    translationDifference=Math.Max(translationDifference,MaximumCoordinate(first.Translation-second.Translation));
                    foreach(var axis in new[]{new Vector3d(1,0,0),new Vector3d(0,1,0),Vector3d.UnitZ})
                        orientationDifference=Math.Max(orientationDifference,MaximumCoordinate(first.Rotation.Rotate(axis)-second.Rotation.Rotate(axis)));
                }
                rows.Add(new("OccurrenceTranslationsMm",translationDifference<=.00001?"WithinTolerance":"Different",
                    "Maximum world translation coordinate difference; tolerance1e-5mm. "+pairing,translationDifference));
                rows.Add(new("OccurrenceOrientations",orientationDifference<=1e-7?"WithinTolerance":"Different",
                    "Maximum rotated unit-axis coordinate difference; tolerance1e-7, dimensionless. Quaternion sign alone does not change orientation. "+pairing,orientationDifference));
            }
        }
        Count("EffectiveColorPalette",source.EffectiveColorPalette.SequenceEqual(reopened.EffectiveColorPalette),
            "Observed effective RGB palette; matching colors do not prove per-face assignment, transparency or full style retention.");
        if(schema<3)
        {
            rows.Add(new("PMI","NotMeasured","No source PMI inventory or semantic PMI transfer proof is available."));
            rows.Add(new("IntrinsicUnitDeclaration",format=="STL"?"Absent":"NotMeasured",
                format=="STL"?"STL has no intrinsic unit declaration; coordinates are explicitly interpreted as millimeters.":
                    "Reader geometry is in millimeters; unit declaration itself is not parsed by this measurement. Independent inch/meter fixtures are separate evidence."));
            return rows.ToImmutable();
        }
        // Body by body only when the ordered occurrence graph is the same; nothing is paired by guess.
        void Bodies(string aspect,bool comparable,bool same,string note)=>rows.Add(new(aspect,!comparable||!sameHierarchy?"NotComparable":same?"Same":"Different",note));
        Bodies("BodyColors",!source.BodyColors.IsEmpty&&!reopened.BodyColors.IsEmpty,source.BodyColors.SequenceEqual(reopened.BodyColors),"Overall or uniform colour of each body instance in order; a body with several face colours compares as one mark, not face by face.");
        Bodies("BodyMaterials",!source.BodyMaterials.IsEmpty&&!reopened.BodyMaterials.IsEmpty,source.BodyMaterials.SequenceEqual(reopened.BodyMaterials),"Material name, density and engineering text of each body instance in order.");
        rows.Add(source.Pmi.IsEmpty&&reopened.Pmi.IsEmpty?new("PMI","Absent","Neither side has semantic PMI."):
            new("PMI",source.Pmi.SequenceEqual(reopened.Pmi)?"Same":"Different",$"Sorted inventory of semantic dimensions, tolerances and datums: {source.Pmi.Length} authored, {reopened.Pmi.Length} reopened"+
                (source.Pmi.SequenceEqual(reopened.Pmi)?".":"; missing: "+string.Join("; ",source.Pmi.Except(reopened.Pmi).Take(20))+"; extra: "+string.Join("; ",reopened.Pmi.Except(source.Pmi).Take(20)))));
        rows.Add(new("IntrinsicUnitDeclaration",format=="STL"?"Absent":unit is null?"NotMeasured":"Declared",format=="STL"?"STL has no intrinsic unit declaration; coordinates are explicitly interpreted as millimeters.":
            unit is null?"The unit declaration was not read.":"The file declares its length unit: "+unit));
        return rows.ToImmutable();
    }
}
