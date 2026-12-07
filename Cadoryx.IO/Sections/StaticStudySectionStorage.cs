using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.History;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition holding the static studies; written only when there are any. Results are never written.</summary>
public static class StaticStudySectionStorage
{
    public const string Kind="static-studies",Capability="cadoryx.static-studies.1",Version=ExtendedModelingCapability.StaticStudiesVersion;
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.StaticStudies.IsEmpty)throw new CadMessage("IO.StaticStudyPartitionRequiresStudies","Static study partition requires studies.").Corrupt();
        return JsonSerializer.SerializeToUtf8Bytes(new StaticStudiesData([..snapshot.StaticStudies.Values.OrderBy(s=>s.Id).Select(s=>new StaticStudyData(s.Id,s.Name,s.Body.Value,s.MeshSizeMm,
            [..s.Fixtures.Select(f=>new StudyFixtureData(f.Id,f.X,f.Y,f.Z,Faces(f.Faces)))],
            [..s.Loads.Select(l=>new StudyLoadData(l.Id,(int)l.Kind,l.Vector.X,l.Vector.Y,l.Vector.Z,l.PressureMPa,Faces(l.Faces)))]))]),CadJson.Options.TypeInfo<StaticStudiesData>());
    }
    private static StudyFaceData[] Faces(ImmutableArray<ExactTopologySelection> faces)=>
        [..faces.Select(f=>new StudyFaceData(f.FeatureId.Value,f.Revision.Value,f.Asset.Sha256,f.Fingerprint,f.FullTopologyIndex,f.AdapterVersion))];
    public static ImmutableDictionary<Guid,StaticStudy> Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedStaticStudyPartition","Unsupported static study partition.").Unsupported();
        var data=JsonSerializer.Deserialize<StaticStudiesData>(bytes.Span,CadJson.Options.TypeInfo<StaticStudiesData>());
        if(data?.Studies is not {Length:>0 and <=StaticStudy.MaximumStudies} rows||rows.Any(s=>s?.Name is null||s.Fixtures is null||s.Loads is null||
            s.Fixtures.Any(f=>f?.Faces is null||f.Faces.Any(Bad))||s.Loads.Any(l=>l?.Faces is null||l.Faces.Any(Bad)))||rows.Select(s=>s.Id).Distinct().Count()!=rows.Length)
            throw new CadMessage("IO.MalformedStaticStudyPartition","Malformed static study partition.").Corrupt();
        var result=rows.Select(s=>new StaticStudy(s.Id,s.Name,new(s.Body),
            [..s.Fixtures.Select(f=>new StudyFixture(f.Id,Selections(f.Faces),f.X,f.Y,f.Z))],
            [..s.Loads.Select(l=>new StudyLoad(l.Id,(StudyLoadKind)l.Kind,Selections(l.Faces),new(l.VectorX,l.VectorY,l.VectorZ),l.PressureMPa))],s.MeshSizeMm)).ToImmutableDictionary(s=>s.Id);
        StaticStudy.ValidateAll(result,document);return result;
        static bool Bad(StudyFaceData f)=>f?.Asset is null||f.Fingerprint is null||f.Adapter is null;
        ImmutableArray<ExactTopologySelection> Selections(StudyFaceData[] faces)=>
            [..faces.Select(f=>new ExactTopologySelection(document,new(f.Feature),new(f.Revision),new(f.Asset),f.Fingerprint,f.Index,HistoryShapeKind.Face,f.Adapter))];
    }
}

internal sealed record StudyFaceData(Guid Feature,Guid Revision,string Asset,string Fingerprint,int Index,string Adapter);
internal sealed record StudyFixtureData(Guid Id,bool X,bool Y,bool Z,StudyFaceData[] Faces);
internal sealed record StudyLoadData(Guid Id,int Kind,double VectorX,double VectorY,double VectorZ,double PressureMPa,StudyFaceData[] Faces);
internal sealed record StaticStudyData(Guid Id,string Name,Guid Body,double MeshSizeMm,StudyFixtureData[] Fixtures,StudyLoadData[] Loads);
internal sealed record StaticStudiesData(StaticStudyData[] Studies);
