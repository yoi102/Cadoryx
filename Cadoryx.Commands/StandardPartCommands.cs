using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands;

/// <summary>Creates a new part from the standard-part library and places one instance of it in the root assembly.</summary>
public sealed class InsertStandardPartCommand(StandardPartSpec spec,RigidTransform3d placement,string? name=null):ICadDocumentCommand
{
    public string Name=>name??spec.DisplayName;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        placement.Validate();var recipes=StandardParts.Recipes(spec);var title=Name.Trim();CadGuard.Name(title);
        var doc=context.Snapshot;
        // A part with no instance would be invisible; a fresh document's first body creates "Part 1" itself, so keep that part.
        var part=new PartDefinition(DefinitionId.New(),title,[],[]);var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        var slot=new ComponentSlot(ComponentSlotId.New(),part.Id,title,placement);
        doc=doc with{Definitions=doc.Definitions.Add(part.Id,part).SetItem(root.Id,root with{Children=root.Children.Add(slot)})};
        var leases=new List<IDisposable>();
        try
        {
            foreach(var (recipe,index) in recipes.Select((r,i)=>(r,i)))
            {
                token.ThrowIfCancellationRequested();
                var step=await new AddBodyCommand(recipe,recipes.Length==1?title:$"{title} ({index+1})",part.Id).PrepareAsync(context with{Snapshot=doc},token).ConfigureAwait(false);
                leases.Add(step);doc=step.Snapshot;
            }
            if(recipes.Length>1)
            {
                var bodies=((PartDefinition)doc.Definitions[part.Id]).Bodies;
                var fused=await new BooleanCommand(BooleanOperation.Fuse,bodies).PrepareAsync(context with{Snapshot=doc},token).ConfigureAwait(false);
                leases.Add(fused);doc=fused.Snapshot;
                var body=doc.Bodies[((PartDefinition)doc.Definitions[part.Id]).Bodies.Single()];
                doc=doc with{Bodies=doc.Bodies.SetItem(body.Id,body with{Name=title})};
                if(body.Producer is {} producer)doc=doc with{Features=doc.Features.SetItem(producer,doc.Features[producer] with{Name=title,
                    OutputMetadata=doc.Features[producer].OutputMetadata is {} meta?meta with{Name=title}:null})};
            }
            doc.Validate();
            return new(doc.WithNewState(),leases);
        }
        catch{foreach(var lease in leases)lease.Dispose();throw;}
    }
}
