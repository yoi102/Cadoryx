using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.Analysis;

/// <summary>Adds, changes or (null) removes a static study; geometry is untouched and results are never stored.</summary>
public sealed class SetStaticStudyCommand(Guid id,StaticStudy? study):ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("StaticStudy",Strings.Culture)??"Static study";
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();var doc=context.Snapshot;
        if(study is null)
        {
            if(!doc.StaticStudies.ContainsKey(id))throw CadMessage.Failure("Commands.StaticStudyLongerExists","The static study no longer exists.");
            return Task.FromResult(new PreparedDocumentEdit((doc with{StaticStudies=doc.StaticStudies.Remove(id)}).WithNewState()));
        }
        if(study.Id!=id)throw new CadValidationException("Static study identity mismatch.");
        study.Validate(doc.Id);
        if(!doc.Bodies.TryGetValue(study.Body,out var body)||body.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Commands.StaticStudyNeedsExisting","A static study needs an existing solid body.");
        // Faces that became stale may stay until they are selected again, but none may be added stale.
        var known=doc.StaticStudies.TryGetValue(id,out var before)&&before.Body==study.Body?before.Faces.ToHashSet():[];
        foreach(var face in study.Faces)
            if(!known.Contains(face)&&!StaticStudy.IsCurrent(body,face))throw CadMessage.Failure("Commands.FaceBelongCurrentGeometry",$"Face #{face.FullTopologyIndex} does not belong to the current geometry of the body; select it again.",face.FullTopologyIndex);
        var next=doc with{StaticStudies=doc.StaticStudies.SetItem(id,study)};StaticStudy.ValidateAll(next.StaticStudies,doc.Id);
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}
