using System.Collections.Immutable;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Commands;

/// <summary>
/// Where a bolt, a nut or a washer goes in (2026-12-09, A5): the round wall of a hole clicked in the view, and the clicked point on it in
/// its body's coordinates (a hole open at both ends is entered from the end nearer the click).
/// </summary>
public sealed record StandardPartHole(OccurrencePath Path,BodyId Body,int Face,string Fingerprint,Vector3d LocalClick);

/// <summary>
/// Places one instance of a library part in the root assembly. 2026-12-09 (A5): a part of the same specification and name that the
/// document has already, unchanged, is shared (one more instance of its definition, counted together in the bill of materials) instead of
/// being made again. Put in a hole, a bolt, a nut or a washer is placed on the hole's axis against the face round it and mated there
/// (coaxial and face to face), in the same step.
/// </summary>
public sealed class InsertStandardPartCommand(StandardPartSpec spec,RigidTransform3d placement,string? name=null,StandardPartHole? hole=null,
    string? coaxialName=null,string? seatName=null):ICadDocumentCommand
{
    public string Name=>name??StandardPartCommands.StepName(spec);
    /// <summary>The definition the new instance is of, after the command has run.</summary>
    public DefinitionId? Definition {get;private set;}
    /// <summary>Whether the instance shares a definition the document had already.</summary>
    public bool Shared {get;private set;}
    public OccurrencePath? Instance {get;private set;}
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        placement.Validate();var recipes=StandardParts.Recipes(spec);var title=(name??spec.DisplayName).Trim();CadGuard.Name(title);
        var doc=context.Snapshot;var at=placement;AssemblyHole? seat=null;
        if(hole is not null)
        {
            if(!StandardPartCommands.GoesInAHole(spec.Kind))
                throw CadMessage.Failure("Commands.StandardPartHoleFastenersOnly","Only a bolt, a nut or a washer is put in a hole.");
            var reader=context.Kernel as IAssemblyHoleReader??
                throw CadMessage.Failure("Commands.AssemblyHoleKernelMissing","The geometry kernel cannot read holes.");
            seat=await reader.ReadAssemblyHoleAsync(doc,hole.Path,hole.Body,hole.Face,hole.Fingerprint,hole.LocalClick,context.Assets,token).ConfigureAwait(false);
            at=StandardPartCommands.PlacementIn(AssemblyComponentCommands.WorldOf(doc,hole.Path),seat);
        }
        var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        var shared=StandardPartCommands.FindShared(doc,spec,title);
        var definition=shared??DefinitionId.New();
        var slot=new ComponentSlot(ComponentSlotId.New(),definition,title,at);
        var leases=new List<IDisposable>();
        try
        {
            if(shared is not null)doc=doc with{Definitions=doc.Definitions.SetItem(root.Id,root with{Children=root.Children.Add(slot)})};
            else
            {
                // A part with no instance would be invisible; a fresh document's first body creates "Part 1" itself, so keep that part.
                var part=new PartDefinition(definition,title,[],[]);
                // 2026-12-10: a library part comes with its part number and description as custom properties.
                var properties=doc.CustomProperties.With(definition,StandardPartCommands.Properties(spec));properties.Validate();
                doc=doc with{Definitions=doc.Definitions.Add(part.Id,part).SetItem(root.Id,root with{Children=root.Children.Add(slot)}),CustomProperties=properties};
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
            }
            var instance=new OccurrencePath(doc.Id,[slot.Id]);
            if(hole is not null&&seat is not null)doc=await MateAsync(context with{Snapshot=doc},instance,definition,hole,seat,leases,token).ConfigureAwait(false);
            doc.Validate();
            Definition=definition;Shared=shared is not null;Instance=instance;
            return new(doc.WithNewState(),leases);
        }
        catch{foreach(var lease in leases)lease.Dispose();throw;}
    }

    /// <summary>
    /// The part's round face (a bolt's shank, the bore of a nut or a washer) goes on the hole's axis and its underside on the face round
    /// the hole; the assembly is solved with both, which the placement already meets.
    /// </summary>
    private async Task<DocumentSnapshot> MateAsync(DocumentCommandContext context,OccurrencePath instance,DefinitionId definition,StandardPartHole target,
        AssemblyHole seat,List<IDisposable> leases,CancellationToken token)
    {
        var doc=context.Snapshot;
        if(context.Kernel is not (IAssemblyDatumResolver resolver and IAssemblyHoleReader reader))
            throw CadMessage.Failure("Commands.AssemblyHoleKernelMissing","The geometry kernel cannot read holes.");
        var body=doc.Bodies[((PartDefinition)doc.Definitions[definition]).Bodies.Single()];
        var size=StandardParts.Fastener(spec.Size);double radius=spec.Kind==StandardPartKind.Washer?size.WasherInner/2:size.D/2;
        var own=await reader.ReadFastenerSeatAsync(body.Geometry,radius,context.Assets,token).ConfigureAwait(false);
        var underside=await resolver.ResolveAssemblyDatumAsync(doc,instance,body.Id,own.Underside,own.Fingerprint,context.Assets,token).ConfigureAwait(false);
        var round=await resolver.ResolveAssemblyDatumAsync(doc,instance,body.Id,own.Round,own.Fingerprint,context.Assets,token).ConfigureAwait(false);
        var wall=await resolver.ResolveAssemblyDatumAsync(doc,target.Path,target.Body,seat.WallFace,target.Fingerprint,context.Assets,token).ConfigureAwait(false);
        var face=await resolver.ResolveAssemblyDatumAsync(doc,target.Path,target.Body,seat.SeatFace,target.Fingerprint,context.Assets,token).ConfigureAwait(false);
        int count=doc.AssemblyConstraints.Count;
        ICadDocumentCommand[] steps=[
            AssemblyConstraintCommands.AddDatumPair(AssemblyConstraintId.New(),coaxialName??CommandText.Of("AssemblyCoaxialName","Coaxial")+" "+(count+1),AssemblyConstraintKind.Coaxial,wall,round),
            AssemblyConstraintCommands.AddDatumPair(AssemblyConstraintId.New(),seatName??CommandText.Of("AssemblyPlaneName","Plane")+" "+(count+2),AssemblyConstraintKind.PlanarMate,face,underside),
            AssemblySolveCommands.Solve()];
        foreach(var step in steps)
        {
            token.ThrowIfCancellationRequested();
            var prepared=await step.PrepareAsync(context with{Snapshot=doc},token).ConfigureAwait(false);
            leases.Add(prepared);doc=prepared.Snapshot;
        }
        return doc;
    }
}

public static class StandardPartCommands
{
    /// <summary>Bolts, nuts and washers go in a hole; gears and racks do not.</summary>
    public static bool GoesInAHole(StandardPartKind kind)=>kind is StandardPartKind.HexBolt or StandardPartKind.HexNut or StandardPartKind.Washer;
    /// <summary>
    /// What inserting the part is called in the undo list and the command log: a gear and a rack in the user's language (2026-12-16). The
    /// part itself keeps the specification's name, the same in every language, by which the document finds and shares it.
    /// </summary>
    internal static string StepName(StandardPartSpec spec)=>spec.Kind switch
    {
        StandardPartKind.SpurGear=>$"{CommandText.Of("StandardSpurGear","Spur gear")} m{spec.Module:0.###} z{spec.Teeth}",
        StandardPartKind.Rack=>$"{CommandText.Of("StandardRack","Gear rack")} m{spec.Module:0.###} ×{spec.Teeth}",
        _=>spec.DisplayName
    };
    /// <summary>2026-12-10: the custom properties a new library part comes with: its part number (the specification's name) and description.</summary>
    public static ImmutableArray<CustomProperty> Properties(StandardPartSpec spec)=>
    [
        new("Part number",CustomPropertyType.Text,spec.DisplayName),
        new("Description",CustomPropertyType.Text,CommandText.Of("Standard"+spec.Kind,spec.Kind switch
            {StandardPartKind.HexBolt=>"Hex bolt (ISO 4017)",StandardPartKind.HexNut=>"Hex nut (ISO 4032)",StandardPartKind.Washer=>"Plain washer (ISO 7089)",StandardPartKind.SpurGear=>"Spur gear",_=>"Gear rack"})),
    ];

    /// <summary>
    /// Where a fastener stands in <paramref name="hole"/> of an instance placed at <paramref name="world"/>: its origin (the underside of a
    /// bolt's head, the base of a nut or a washer) at the centre of the hole on the face it sits on, its Z axis out of the material.
    /// </summary>
    public static RigidTransform3d PlacementIn(RigidTransform3d world,AssemblyHole hole)
    {
        var outward=world.Rotation.Rotate(hole.Inward*-1).Normalized();
        return DatumConstructions.Frame(world.Apply(hole.Seat),outward,Math.Abs(outward.X)<0.9?new Vector3d(1,0,0):new Vector3d(0,1,0));
    }

    /// <summary>
    /// A part of the document that is this library part as it was inserted (the same name, and the same recipes, with nothing changed
    /// since), which another instance shares instead of a new copy; null when there is none.
    /// </summary>
    public static DefinitionId? FindShared(DocumentSnapshot document,StandardPartSpec spec,string name)
    {
        var recipes=StandardParts.Recipes(spec);
        foreach(var part in document.Definitions.Values.OfType<PartDefinition>().Where(p=>p.Name==name&&p.Bodies.Length==1&&
                    p.Features.Length==(recipes.Length==1?1:recipes.Length+1)&&!document.ExternalParts.ContainsKey(p.Id)).OrderBy(p=>p.Id.Value))
        {
            if(!document.Bodies.TryGetValue(part.Bodies[0],out var body)||body.Producer is not {} producer||!document.Features.TryGetValue(producer,out var last)||
               part.Features.Any(f=>!document.Features.TryGetValue(f,out var feature)||feature.IsSuppressed||feature.IsStale))continue;
            bool same=recipes.Length==1?SameRecipe(last.Recipe,recipes[0]):
                last.Recipe is BooleanRecipe {Operation:BooleanOperation.Fuse}&&last.Inputs.Length==recipes.Length&&
                last.Inputs.Select((input,i)=>document.Features.TryGetValue(input,out var feature)&&SameRecipe(feature.Recipe,recipes[i])).All(s=>s);
            if(same)return part.Id;
        }
        return null;
    }

    /// <summary>The recipes a library part is made of, compared by their values (a record's arrays compare by reference).</summary>
    private static bool SameRecipe(GeometryRecipe made,GeometryRecipe wanted)=>(made,wanted) switch
    {
        (CylinderRecipe a,CylinderRecipe b)=>a==b,
        (ExtrudeRecipe a,ExtrudeRecipe b)=>a.Options is null&&b.Options is null&&a.Distance==b.Distance&&a.Placement==b.Placement&&SameProfile(a.Profile,b.Profile),
        _=>false
    };
    private static bool SameProfile(SketchProfile a,SketchProfile b)=>
        Same(a.Points,b.Points)&&a.Circle==b.Circle&&Same(a.Holes,b.Holes)&&a.PolygonHoles.IsEmpty&&b.PolygonHoles.IsEmpty&&
        a.Arc is null&&b.Arc is null&&a.Bezier is null&&b.Bezier is null&&a.Spline is null&&b.Spline is null&&a.BoundaryCurves.IsEmpty&&b.BoundaryCurves.IsEmpty&&
        a.MixedHoles.IsEmpty&&b.MixedHoles.IsEmpty&&a.SplineHoles.IsEmpty&&b.SplineHoles.IsEmpty&&a.Islands.IsEmpty&&b.Islands.IsEmpty;
    private static bool Same<T>(ImmutableArray<T> a,ImmutableArray<T> b)=>(a.IsDefault?[]:a).SequenceEqual(b.IsDefault?[]:b);
}
