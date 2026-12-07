using System.Text.Json;
using Cadoryx.Db;

namespace Cadoryx.CommandLine;

public sealed partial class CadCommandLineService
{
    // The cad_datum requests the positional forms stand for, written with these names in this order.
    internal sealed record DatumTarget(string action,Guid id,Guid revision);
    internal sealed record DatumSketchBinding(string action,Guid sketchId,Guid sketchRevision,Guid datumId,Guid datumRevision);
    internal sealed record DatumWorkplaneBinding(string action,Guid datumId,Guid datumRevision,string path);
    internal sealed record DatumSourcesPage(string action,Guid featureId,Guid revision,int offset,int limit);
    private void RegisterDatumCommands()=>Register("DATUM","",
        "DATUM CONTRACT | {action-specific JSON} | DELETE|DETACH id revision | BIND_SKETCH|UNBIND_SKETCH sketch-id sketch-revision datum-id datum-revision | BIND_WORKPLANE|UNBIND_WORKPLANE datum-id datum-revision exact-path | SOURCES feature-id revision [offset limit]",
        "Create/edit exact planes, axes and points; bind/detach sketches and the workplane. JSON matches cad_datum author fields without documentId/stateId. mm/rad and part-local coordinates; source pages preserve original full-map indices.",
        async(args,context,token)=>
        {
            string json;
            if(args.Length==1&&args[0].Equals("CONTRACT",StringComparison.OrdinalIgnoreCase))json="{\"action\":\"contract\"}";
            else if(args.Length==1&&args[0].StartsWith('{'))json=args[0];
            else if(args.Length==3&&(args[0].Equals("DELETE",StringComparison.OrdinalIgnoreCase)||args[0].Equals("DETACH",StringComparison.OrdinalIgnoreCase)))
                json=JsonSerializer.Serialize(new DatumTarget(args[0].ToLowerInvariant(),ExactId(args[1]),ExactId(args[2])),CommandLineJson.Default.TypeInfo<DatumTarget>());
            else if(args.Length==5&&(args[0].Equals("BIND_SKETCH",StringComparison.OrdinalIgnoreCase)||args[0].Equals("UNBIND_SKETCH",StringComparison.OrdinalIgnoreCase)))
                json=JsonSerializer.Serialize(new DatumSketchBinding(args[0].ToLowerInvariant(),ExactId(args[1]),ExactId(args[2]),ExactId(args[3]),ExactId(args[4])),
                    CommandLineJson.Default.TypeInfo<DatumSketchBinding>());
            else if(args.Length==4&&(args[0].Equals("BIND_WORKPLANE",StringComparison.OrdinalIgnoreCase)||args[0].Equals("UNBIND_WORKPLANE",StringComparison.OrdinalIgnoreCase)))
                json=JsonSerializer.Serialize(new DatumWorkplaneBinding(args[0].ToLowerInvariant(),ExactId(args[1]),ExactId(args[2]),args[3]),CommandLineJson.Default.TypeInfo<DatumWorkplaneBinding>());
            else if(args.Length>=3&&args[0].Equals("SOURCES",StringComparison.OrdinalIgnoreCase)&&TryPage(args[3..],out var offset,out var limit))
                json=JsonSerializer.Serialize(new DatumSourcesPage("inspect_sources",ExactId(args[1]),ExactId(args[2]),offset,limit),CommandLineJson.Default.TypeInfo<DatumSourcesPage>());
            else throw new CadMessage("Commands.InvalidDatumSyntax","Invalid DATUM syntax. Type HELP DATUM. Read DATUMS and DATUM_BINDINGS for exact identities.").On(new ArgumentException("Invalid DATUM syntax. Type HELP DATUM. Read DATUMS and DATUM_BINDINGS for exact identities."));
            return await context!.EditDatumAsync(json,token);
        });
}
