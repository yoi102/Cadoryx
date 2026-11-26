using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands;

/// <summary>One undoable, frozen world-space section in a new independent part. No inferred topology bindings.</summary>
public sealed class CreateSectionCommand(IReadOnlyList<GeometryInstance> inputs,CuttingPlane plane,string name,
    bool associative=false,SectionOutput outputKind=SectionOutput.Curves) : ICadDocumentCommand
{
    private readonly GeometryInstance[] instances=inputs.ToArray();
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        CadGuard.Name(name);plane.Validate();var doc=context.Snapshot;GeometryInstanceGuard.Validate(doc,instances);
        var layer=doc.Layers.Values.FirstOrDefault(l=>!l.IsLocked)??throw CadMessage.Failure("Commands.UnlockedDestinationLayer","No unlocked destination layer.");
        if(context.Kernel is not IGeometryReviewKernel review)throw new NotSupportedException("Section kernel is unavailable.");
        if(!Enum.IsDefined(outputKind))throw CadMessage.Failure("Commands.UnknownSectionOutput","Unknown section output.");
        if(associative&&instances.Any(i=>doc.Bodies[i.BodyId].Producer is {} p&&doc.AssociatedSections.ContainsKey(p)))
            throw CadMessage.Failure("Commands.DetachSourceSectionCreating","Detach the source section before creating another association.");
        var result=await (outputKind==SectionOutput.Faces?review.SectionFacesAsync(instances,plane,context.Assets,cancellationToken):
            review.SectionAsync(instances,plane,context.Assets,cancellationToken)).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if(result.Geometry.Kind==BodyKind.Empty)throw CadMessage.Failure("Commands.PlaneIntersectSelectedGeometry","The plane does not intersect the selected geometry.");
            var part=DefinitionId.New();var body=BodyId.New();var feature=FeatureId.New();
            var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
            var output=new CadBody(body,part,name,result.Geometry,feature,layer.Id,new(0xFFFFC247));
            doc=doc with
            {
                Definitions=doc.Definitions.Add(part,new PartDefinition(part,name,[body],[feature]))
                    .SetItem(root.Id,root with{Children=root.Children.Add(new(ComponentSlotId.New(),part,name,RigidTransform3d.Identity))}),
                Bodies=doc.Bodies.Add(body,output),Features=doc.Features.Add(feature,new(feature,part,name,
                    new ImportedRecipe(result.Geometry),[],body,result.Geometry,OutputMetadata:BodyOutputMetadata.FromBody(output)))
            };
            if(associative)doc=doc with{AssociatedSections=doc.AssociatedSections.Add(feature,new(feature,plane.Normal,plane.OffsetMm,outputKind,
                [..instances.Select(i=>new SectionSource(i.Path,i.BodyId,doc.Bodies[i.BodyId].Producer,i.Geometry.Revision,i.Geometry.AssetId,i.WorldTransform))]))};
            return new(doc.WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
