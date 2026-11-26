using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Analysis;

// Persisted values: append new values; never reorder or reuse a number.
public enum StudyLoadKind { Force=0, Pressure=1, Gravity=2 }

/// <summary>Faces whose displacement is zero in the chosen directions of the part.</summary>
public sealed record StudyFixture(Guid Id,ImmutableArray<ExactTopologySelection> Faces,bool X=true,bool Y=true,bool Z=true)
{
    public bool Equals(StudyFixture? other)=>other is not null&&Id==other.Id&&X==other.X&&Y==other.Y&&Z==other.Z&&Faces.SequenceEqual(other.Faces);
    public override int GetHashCode()=>HashCode.Combine(Id,X,Y,Z,Faces.Length);
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty)throw CadMessage.Failure("Db.InvalidStudyFixture","Invalid study fixture.");
        if(!X&&!Y&&!Z)throw CadMessage.Failure("StudyFixtureDirection","A fixture holds at least one direction.");
        StaticStudy.ValidateFaces(Faces,document);
    }
}

/// <summary>
/// A total force in N spread evenly over faces, a pressure in MPa pushing on faces (negative pulls), or the acceleration of gravity in
/// m/s² acting on the mass of the body. Vectors are in the coordinates of the part.
/// </summary>
public sealed record StudyLoad(Guid Id,StudyLoadKind Kind,ImmutableArray<ExactTopologySelection> Faces,Vector3d Vector,double PressureMPa=0)
{
    public bool Equals(StudyLoad? other)=>other is not null&&Id==other.Id&&Kind==other.Kind&&Vector==other.Vector&&PressureMPa.Equals(other.PressureMPa)&&Faces.SequenceEqual(other.Faces);
    public override int GetHashCode()=>HashCode.Combine(Id,Kind,Vector,PressureMPa,Faces.Length);
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||!Enum.IsDefined(Kind)||Faces.IsDefault)throw CadMessage.Failure("Db.InvalidStudyLoad","Invalid study load.");
        Vector.Validate();CadGuard.Finite(PressureMPa);
        if(Kind==StudyLoadKind.Gravity)
        {
            if(!Faces.IsEmpty||PressureMPa!=0||Vector.Length is <=0 or >1e6)throw CadMessage.Failure("StudyGravityRange","Gravity needs an acceleration that is not zero and at most 1e6 m/s², and no faces.");
            return;
        }
        StaticStudy.ValidateFaces(Faces,document);
        if(Kind==StudyLoadKind.Force&&(PressureMPa!=0||Vector.Length is <=0 or >1e12))throw CadMessage.Failure("StudyForceRange","A force needs a vector that is not zero and at most 1e12 N.");
        if(Kind==StudyLoadKind.Pressure&&(Vector!=Vector3d.Zero||PressureMPa==0||Math.Abs(PressureMPa)>1e7))throw CadMessage.Failure("StudyPressureRange","A pressure needs a value that is not zero and at most 1e7 MPa.");
    }
}

/// <summary>
/// A linear elastic static study of one solid body in part coordinates. The material is the one the body has when the study runs.
/// Faces are exact selections: after the body changes they are stale and have to be selected again.
/// </summary>
public sealed record StaticStudy(Guid Id,string Name,BodyId Body,ImmutableArray<StudyFixture> Fixtures,ImmutableArray<StudyLoad> Loads,double MeshSizeMm)
{
    public const int MaximumStudies=64,MaximumItems=64,MaximumFaces=500;
    public bool Equals(StaticStudy? other)=>other is not null&&Id==other.Id&&Name==other.Name&&Body==other.Body&&MeshSizeMm.Equals(other.MeshSizeMm)&&
        Fixtures.SequenceEqual(other.Fixtures)&&Loads.SequenceEqual(other.Loads);
    public override int GetHashCode()=>HashCode.Combine(Id,Name,Body,MeshSizeMm,Fixtures.Length,Loads.Length);
    /// <summary>The structure only; whether the study still fits the document is listed by <see cref="Problems"/>.</summary>
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||Fixtures.IsDefault||Loads.IsDefault||Fixtures.Length>MaximumItems||Loads.Length>MaximumItems)throw CadMessage.Failure("Db.InvalidStaticStudy","Invalid static study.");
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>512)throw CadMessage.Failure("StudyNameLength","A study name has 1 to 512 characters.");
        CadGuard.Id(Body);
        if(!double.IsFinite(MeshSizeMm)||MeshSizeMm is <1e-4 or >1e6)throw CadMessage.Failure("StudyMeshSizeRange","The mesh size of a study must lie between 0.0001 and 1e6 mm.");
        foreach(var f in Fixtures)(f??throw CadMessage.Failure("Db.InvalidStaticStudy","Invalid static study.")).Validate(document);
        foreach(var l in Loads)(l??throw CadMessage.Failure("Db.InvalidStaticStudy","Invalid static study.")).Validate(document);
        if(Fixtures.Select(f=>f.Id).Concat(Loads.Select(l=>l.Id)).Distinct().Count()!=Fixtures.Length+Loads.Length)throw CadMessage.Failure("Db.StudyItemsNeedTheirOwn","Study items need their own identities.");
    }
    internal static void ValidateFaces(ImmutableArray<ExactTopologySelection> faces,DocumentId document)
    {
        if(faces.IsDefaultOrEmpty||faces.Length>MaximumFaces)throw CadMessage.Failure("StudyFaceCountFormat",$"Choose between 1 and {MaximumFaces} faces.",MaximumFaces);
        foreach(var face in faces)
        {
            (face??throw CadMessage.Failure("Db.InvalidStudyFace","Invalid study face.")).Validate();
            if(face.Kind!=HistoryShapeKind.Face||face.DocumentId!=document)throw CadMessage.Failure("Db.StudyAppliedFacesOwnDocument","A study is applied to faces of its own document.");
        }
        if(faces.Distinct().Count()!=faces.Length)throw CadMessage.Failure("Db.FaceListedTwice","A face is listed twice.");
    }
    public IEnumerable<ExactTopologySelection> Faces=>Fixtures.SelectMany(f=>f.Faces).Concat(Loads.SelectMany(l=>l.Faces));
    /// <summary>Whether a face belongs to the current geometry of a body.</summary>
    public static bool IsCurrent(CadBody body,ExactTopologySelection face)=>body.Producer==face.FeatureId&&body.Geometry.AssetId==face.Asset&&body.Geometry.Revision==face.Revision;

    /// <summary>Everything that keeps the study from running, one line each in English; empty when it can run.</summary>
    public IReadOnlyList<string> Problems(DocumentSnapshot document)=>[..ProblemMessages(document).Select(m=>m.Text)];
    /// <summary>The same as <see cref="Problems"/>, as messages that the window shows in its own language.</summary>
    public IReadOnlyList<CadMessage> ProblemMessages(DocumentSnapshot document)
    {
        var list=new List<CadMessage>();
        if(!document.Bodies.TryGetValue(Body,out var body))return [new("StudyProblemBodyMissing","The body of the study no longer exists.")];
        if(body.Geometry.Kind!=BodyKind.Solid)list.Add(new("StudyProblemNotSolid","The body is not a single solid."));
        if(body.Producer is not {} producer)list.Add(new("StudyProblemExternal","The body has no feature in this document (an external part, for example): study it in its own document."));
        else if(!document.Features.TryGetValue(producer,out var feature)||feature.IsStale||feature.IsSuppressed)list.Add(new("StudyProblemNotUpToDate","The body is not up to date: recompute the model first."));
        if(body.MaterialId is not {} id||!document.Materials.TryGetValue(id,out var material))list.Add(new("StudyProblemNoMaterial","The body has no material."));
        else
        {
            var e=material.Engineering;var missing=new List<CadMessage>();
            if(e?.YoungsModulusMPa is null)missing.Add(new("StudyMaterialYoungsModulus","Young's modulus"));
            if(e?.PoissonRatio is null)missing.Add(new("StudyMaterialPoissonRatio","Poisson's ratio"));
            if(e?.YieldStrengthMPa is null)missing.Add(new("StudyMaterialYieldStrength","yield strength"));
            if(!(material.DensityKgPerMm3>0))missing.Add(new("StudyMaterialDensity","density"));
            if(missing.Count>0)list.Add(new("StudyProblemMaterialMissingFormat",$"The material \"{material.Name}\" has no {string.Join(", ",missing.Select(m=>m.Text))}.",material.Name,missing.ToArray()));
            else if(e!.PoissonRatio!.Value is <0 or >.495)
            {
                var ratio=e.PoissonRatio.Value.ToString(CultureInfo.InvariantCulture);
                list.Add(new("StudyProblemPoissonFormat",$"Poisson's ratio {ratio} is outside 0 to 0.495: these elements cannot represent it.",ratio));
            }
        }
        if(Fixtures.IsEmpty)list.Add(new("StudyProblemNoFixture","No face is fixed."));
        if(Loads.IsEmpty)list.Add(new("StudyProblemNoLoad","There is no load."));
        for(int i=0;i<Fixtures.Length;i++)foreach(var face in Fixtures[i].Faces)if(!IsCurrent(body,face))
            list.Add(new("StudyProblemFixtureFaceStaleFormat",$"Fixture {i+1}: face #{face.FullTopologyIndex} belongs to an earlier state of the body; select it again.",i+1,face.FullTopologyIndex));
        for(int i=0;i<Loads.Length;i++)foreach(var face in Loads[i].Faces)if(!IsCurrent(body,face))
            list.Add(new("StudyProblemLoadFaceStaleFormat",$"Load {i+1}: face #{face.FullTopologyIndex} belongs to an earlier state of the body; select it again.",i+1,face.FullTopologyIndex));
        return list;
    }
    /// <summary>Identifies everything a result depends on: the study, the exact geometry and the material values.</summary>
    public string Fingerprint(DocumentSnapshot document)
    {
        var text=new StringBuilder("static-study-1;");
        string N(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
        void Faces(IEnumerable<ExactTopologySelection> faces){foreach(var f in faces)text.Append(f.Revision).Append(',').Append(f.Asset).Append(',').Append(f.Fingerprint).Append(',').Append(f.FullTopologyIndex).Append(';');}
        text.Append(Body).Append(';').Append(N(MeshSizeMm)).Append(';');
        if(document.Bodies.TryGetValue(Body,out var body))
        {
            text.Append(body.Geometry.AssetId).Append(',').Append(body.Geometry.Revision).Append(';');
            if(body.MaterialId is {} id&&document.Materials.TryGetValue(id,out var m))
                text.Append(N(m.DensityKgPerMm3)).Append(',').Append(m.Engineering is {} e?N(e.YoungsModulusMPa??double.NaN)+","+N(e.PoissonRatio??double.NaN)+","+N(e.YieldStrengthMPa??double.NaN):"none").Append(';');
        }
        foreach(var f in Fixtures){text.Append(f.Id).Append("fix").Append(f.X).Append(f.Y).Append(f.Z);Faces(f.Faces);}
        foreach(var l in Loads){text.Append(l.Id).Append("load").Append((int)l.Kind).Append(N(l.Vector.X)).Append(',').Append(N(l.Vector.Y)).Append(',').Append(N(l.Vector.Z)).Append(',').Append(N(l.PressureMPa));Faces(l.Faces);}
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
    public static void ValidateAll(ImmutableDictionary<Guid,StaticStudy> studies,DocumentId document)
    {
        if(studies is null||studies.Count>MaximumStudies)throw CadMessage.Failure("Db.DocumentHoldsMostStaticStudies",$"A document holds at most {MaximumStudies} static studies.",MaximumStudies);
        foreach(var (id,study) in studies)
        {
            if(study is null||study.Id!=id)throw CadMessage.Failure("Db.StaticStudyKeyMismatch","Static study key mismatch.");
            study.Validate(document);
        }
        if(studies.Values.Select(s=>s.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=studies.Count)throw CadMessage.Failure("Db.StaticStudyNamesUniqueIgnoring","Static study names must be unique, ignoring case and outer spaces.");
    }
}
