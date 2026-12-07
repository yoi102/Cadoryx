using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Sketching;
using Cadoryx.Editor.Sketches;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Sketches;
using Cadoryx.Commands.History;
using static Cadoryx.ViewModels.Toolboxes.CadAgentJsonShapes;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>Small, identity-bound surface for structured CAD agent calls.</summary>
internal static class CadAgentDocumentTools
{
    private static readonly JsonSerializerOptions InspectJsonOptions = CadJsonMetadata.UseReflection ? CadJsonMetadata.Reflection(new(JsonSerializerDefaults.Web)) : CadAgentWebJsonContext.Default.Options;

    public static async Task<string> ExecuteAsync(AiToolCall call, CadDocumentViewModel? document,
        CancellationToken cancellationToken)
    {
        try
        {
            using var parsed = JsonDocument.Parse(call.ArgumentsJson);
            var args = parsed.RootElement;
            if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("Expected an object.");
            if (document is null || document.IsDetached) throw new InvalidOperationException("No active document.");
            if (document.IsClosingRequested || document.Session.IsClosing) throw new InvalidOperationException("The document is closing or closed.");
            return call.Name switch
            {
                "cad_inspect" => Inspect(args, document, cancellationToken),
                "cad_select" => Select(args, document),
                _ => await EditAsync(args, document, cancellationToken)
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or
            CadValidationException or KeyNotFoundException or SketchSolveException or StaleDocumentException)
        {
            return CadAgentJson.Serialize(new MessageReply(success:false, message:e.Message),CadAgentJson.Plain);
        }
    }

    private static string Select(JsonElement args, CadDocumentViewModel document)
    {
        var snapshot = document.Session.Snapshot;
        if (RequiredGuid(args, "documentId") != snapshot.Id.Value ||
            RequiredGuid(args, "stateId") != snapshot.StateId.Value)
            throw new InvalidOperationException("Document or state changed. Inspect again before selecting.");
        OccurrencePath path;
        try { path = ExactPath(args, "path", snapshot); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return CadAgentJson.Serialize(new SelectPathRejection(success:false, rejection:"invalid_selection_path", message:error.Message,
                requestNote:"Display names and tree labels are not occurrence paths. Read occurrences for the exact document-rooted path and bodies for bodyId/revision, then choose the requested target. Do not create or edit geometry to recover a selection. No path, target or identity was supplied automatically; selection and author state are unchanged.",
                readRequests:new[] {
                    new ReadRequest(tool:"cad_inspect", arguments:new InspectArguments(area:"occurrences", offset:0, limit:50)),
                    new ReadRequest(tool:"cad_inspect", arguments:new InspectArguments(area:"bodies", offset:0, limit:50)) },
                occurrenceRequiredArguments:new[] { "documentId", "stateId", "path" },
                bodyRequiredArguments:new[] { "documentId", "stateId", "path", "bodyId", "revision" }),CadAgentJson.Plain);
        }
        var occurrence = snapshot.EnumerateOccurrences().Single(x => x.Path.Equals(path));
        var bodyId = OptionalGuid(args, "bodyId");
        if (bodyId is null)
        {
            if (args.TryGetProperty("revision", out _))
                throw new ArgumentException("A geometry revision requires a bodyId.");
            document.Selection.SelectOccurrence(path);
            return CadAgentJson.Serialize(new SelectedOccurrenceReply(success:true, documentId:snapshot.Id.ToString(),
                stateId:snapshot.StateId.ToString(), path:path.ToString(), bodyId:(string?)null),CadAgentJson.Plain);
        }

        var selected = new BodyId(bodyId.Value);
        var revision = new GeometryRevisionId(RequiredGuid(args, "revision"));
        if (!snapshot.Bodies.TryGetValue(selected, out var body) ||
            body.PartId != occurrence.DefinitionId || body.Geometry.Revision != revision)
            throw new InvalidOperationException("Body, instance path or geometry revision changed. Inspect again.");
        document.Selection.Replace([new SelectionTarget(path, selected, revision)]);
        return CadAgentJson.Serialize(new SelectedBodyReply(success:true, documentId:snapshot.Id.ToString(),
            stateId:snapshot.StateId.ToString(), path:path.ToString(),
            bodyId:selected.ToString(), revision:revision.ToString()),CadAgentJson.Plain);
    }

    private static string Inspect(JsonElement args, CadDocumentViewModel document, CancellationToken cancellationToken)
    {
        var snapshot = document.Session.Snapshot;
        var area = RequiredString(args, "area");
        if(area=="model_contract")
        {
            CadAgentParameterTools.RequireFields(args,["area","id","offset","limit"]);
            if (!args.TryGetProperty("id", out var typeId) || typeId.ValueKind != JsonValueKind.String ||
                typeId.GetString() is not { Length: > 0 and <= 256 } type || !CadModelContract.Types.Contains(type, StringComparer.Ordinal))
                throw new ArgumentException("model_contract requires id=<model type>, not a document, part or feature GUID. " +
                    "Query cad_inspect with area=model_contract and id set to one exact type: " + string.Join(", ", CadModelContract.Types) +
                    ". Do not add partId or documentId; this is a read-only author contract.");
            return CadModelContract.Read(type,OptionalInt(args,"offset",0,0,100000),OptionalInt(args,"limit",1,1,50));
        }
        var id = OptionalGuid(args, "id");
        var partId = OptionalGuid(args, "partId");
        var offset = OptionalInt(args, "offset", 0, 0, 100000);
        var limit = OptionalInt(args, "limit", 50, 1, 50);
        CadAgentParameterTools.RequireFields(args, ["area", "id", "partId", "sheetId", "offset", "limit"]);
        if (CadAuthoringInspection.Supports(area))
        {
            if (args.TryGetProperty("sheetId", out _)) throw new ArgumentException("Authoring inspection has no sheetId filter.");
            var inspected = CadAuthoringInspection.Read(document.Session, area, id, partId, offset, limit, cancellationToken);
            return CadInspectionDocumentIdentityFeedback.Read(snapshot, area, id, partId, offset, limit) ?? inspected;
        }
        // Typed namespaces may share a GUID. Refuse a mistaken document filter
        // only after checking that the actual requested drawing object is absent.
        if (area == "drawings" && id is {} filterId && filterId == snapshot.Id.Value && !snapshot.DrawingSheets.ContainsKey(filterId))
            throw new ArgumentException("id selects a drawing sheet, not documentId. Query cad_inspect with area=drawings and no id; copy items[].id as sheetId.");
        object result = area switch
        {
            "document" => Page(snapshot, area, new[] { new DocumentItem
(
                rootAssemblyId:snapshot.RootAssemblyId.ToString(),
                displayUnit:snapshot.Settings.DisplayUnit.ToString(),
                grid:new GridItem(Visible:snapshot.Settings.Grid.Visible, SpacingMm:snapshot.Settings.Grid.SpacingMm,
                    Snap:snapshot.Settings.Grid.Snap),
                workPlane:snapshot.Settings.WorkPlane.Kind.ToString(),
                counts:new DocumentCounts(parts:snapshot.Definitions.Values.OfType<PartDefinition>().Count(),
                    bodies:snapshot.Bodies.Count, features:snapshot.Features.Count,
                    sketches:snapshot.Sketches.Count, layers:snapshot.Layers.Count,
                    materials:snapshot.Materials.Count, drawings:snapshot.DrawingSheets.Count,
                    assemblyConstraints:snapshot.AssemblyConstraints.Count)
) }, offset, limit),
            "parts" => Page(snapshot, area, snapshot.Definitions.Values.OfType<PartDefinition>()
                .Where(x => id is null || x.Id.Value == id)
                .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
                .Select(x => new PartItem(id:x.Id.ToString(), Name:x.Name, bodies:x.Bodies.Length,
                    features:x.Features.Length, external:snapshot.ExternalParts.ContainsKey(x.Id))), offset, limit),
            "bodies" => Page(snapshot, area, snapshot.Bodies.Values
                .Where(x => (id is null || x.Id.Value == id) && (partId is null || x.PartId.Value == partId))
                .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
                .Select(x => new BodyItem(id:x.Id.ToString(), Name:x.Name, partId:x.PartId.ToString(),
                    featureId:x.Producer?.ToString(), kind:x.Geometry.Kind.ToString(),
                    revision:x.Geometry.Revision.ToString(), VolumeMm3:x.Geometry.VolumeMm3,
                    bounds:x.Geometry.Bounds, layerId:x.LayerId.ToString(),
                    materialId:x.MaterialId?.ToString(), IsVisible:x.IsVisible)), offset, limit),
            "features" => Page(snapshot, area, snapshot.Features.Values
                .Where(x => (id is null || x.Id.Value == id) && (partId is null || x.PartId.Value == partId))
                .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
                .Select(x => new FeatureItem(id:x.Id.ToString(), Name:x.Name, partId:x.PartId.ToString(),
                    recipe:x.Recipe.GetType().Name, outputBodyId:x.OutputBodyId.ToString(),
                    inputs:x.Inputs.Select(input => input.ToString()).ToArray(),
                    IsStale:x.IsStale, IsSuppressed:x.IsSuppressed)), offset, limit),
            "layers" => Page(snapshot, area, snapshot.Layers.Values
                .Where(x => id is null || x.Id.Value == id)
                .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
                .Select(x => new LayerItem(id:x.Id.ToString(), Name:x.Name, Argb:x.Argb, IsVisible:x.IsVisible, IsLocked:x.IsLocked)),
                offset, limit),
            "materials" => Page(snapshot, area, snapshot.Materials.Values
                .Where(x => id is null || x.Id.Value == id)
                .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
                .Select(x => new MaterialItem(id:x.Id.ToString(), Name:x.Name, DensityKgPerMm3:x.DensityKgPerMm3, appearance:x.Appearance)), offset, limit),
            "selection" => Page(snapshot, area, document.Selection.Items
                .Where(x => id is null || x.BodyId.Value == id)
                .Select(x => new SelectionItem(path:x.Path.ToString(), bodyId:x.BodyId.ToString(),
                    revision:x.GeometryRevision.ToString(),
                    name:snapshot.Bodies.TryGetValue(x.BodyId, out var body) ? body.Name : null,
                    current:snapshot.Bodies.TryGetValue(x.BodyId, out var current) &&
                        current.Geometry.Revision == x.GeometryRevision))
                .Cast<object>().Concat(document.Selection.Items.IsEmpty && document.Selection.Occurrence is { } path
                    ? new object[] { new SelectionItem(path:path.ToString(), bodyId:(string?)null,
                        revision:(string?)null, name:(string?)null,
                        current:snapshot.EnumerateOccurrences().Any(x => x.Path.Equals(path))) }
                    : []), offset, limit),
            "sketches" => Page(snapshot, area, snapshot.Sketches.Values
                .Where(x => (id is null || x.Id.Value == id) &&
                    (partId is null || x.PartId.Value == partId))
                .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
                .Select(x => new SketchItem(id:x.Id.ToString(), Name:x.Name, partId:x.PartId.ToString(),
                    revision:x.Revision.ToString("D"), points:x.Points.Length, lines:x.Lines.Length,
                    circles:x.Circles.Length, arcs:x.Arcs.Length, beziers:x.Beziers.Length,
                    splines:x.Splines.Length, constraints:x.Constraints.Length)), offset, limit),
            "occurrences" => Page(snapshot, area, snapshot.EnumerateOccurrences()
                .Where(x => id is null || x.Path.Slots.Contains(new ComponentSlotId(id.Value)))
                .Select(x => new OccurrenceItem(path:x.Path.ToString(), Name:x.Name,
                    definitionId:x.DefinitionId.ToString(), IsVisible:x.IsVisible,
                    translation:x.WorldTransform.Translation)), offset, limit),
            "assembly" => InspectAssembly(snapshot, id, offset, limit),
            "drawings" => Page(snapshot, area, snapshot.DrawingSheets.Values
                .Where(x => id is null || x.Id == id)
                .OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new DrawingItem(id:x.Id.ToString("D"), Name:x.Name, WidthMm:x.WidthMm, HeightMm:x.HeightMm,
                    unit:x.Unit.ToString(), viewTotal:x.Views.Length,
                    dimensionTotal:x.Dimensions.Length,
                    views:x.Views.Take(128).Select(v => new DrawingViewSummary
(id:v.Id.ToString("D"), Name:v.Name, kind:v.Kind.ToString(), Scale:v.Scale,
                        center:new SheetPoint(X:v.CenterMm.X, Y:v.CenterMm.Y), StaleReason:v.StaleReason,
                        sourceCount:v.Sources.Length)).ToArray(),
                    dimensions:x.Dimensions.Take(50).Select(d => new DrawingDimensionSummary
(id:d.Id.ToString("D"), viewId:d.ViewId.ToString("D"),
                        kind:d.Kind.ToString(), Value:d.Value, StaleReason:d.StaleReason)).ToArray())), offset, limit),
            "drawing_views" or "drawing_dimensions" => InspectDrawingItems(snapshot, args, area,
                id, offset, limit),
            _ => throw new ArgumentException("Unknown inspection area.")
        };
        return CadInspectionDocumentIdentityFeedback.Read(snapshot, area, id, partId, offset, limit) ?? CadAgentJson.Serialize(result, InspectJsonOptions);
    }

    private static object InspectDrawingItems(DocumentSnapshot snapshot, JsonElement args, string area,
        Guid? id, int offset, int limit)
    {
        if (!args.TryGetProperty("sheetId", out _))
            throw new ArgumentException("sheetId is required for drawing_views/drawing_dimensions. Query cad_inspect area=drawings first; copy the drawing sheet's items[].id, not documentId.");
        var sheetId = RequiredGuid(args, "sheetId");
        if (!snapshot.DrawingSheets.TryGetValue(sheetId, out var sheet))
        {
            if (sheetId == snapshot.Id.Value)
                throw new InvalidOperationException("sheetId selects a drawing sheet, not documentId. Query cad_inspect area=drawings and copy items[].id.");
            throw new InvalidOperationException("Exact drawing sheet ID is missing. Inspect drawings again.");
        }
        if (id == snapshot.Id.Value && !(area == "drawing_views" ? sheet.Views.Any(v => v.Id == id) : sheet.Dimensions.Any(d => d.Id == id)))
            throw new ArgumentException("id selects an object inside the exact sheet, not documentId. Omit id to list objects using the same sheetId; copy the returned items[].id.");
        if (area == "drawing_views")
            return Page(snapshot, area, sheet.Views
                .Where(view => id is null || view.Id == id)
                .OrderBy(view => view.Name).ThenBy(view => view.Id)
                .Select(view => new DrawingViewItem
(
                    sheetId:sheetId.ToString("D"), id:view.Id.ToString("D"), Name:view.Name,
                    kind:view.Kind.ToString(), parentView:view.ParentView?.ToString("D"),
                    Scale:view.Scale, center:new SheetPoint(X:view.CenterMm.X, Y:view.CenterMm.Y),
                    StaleReason:view.StaleReason, sourceCount:view.Sources.Length,
                    sources:view.Sources.Select(source => new DrawingSourceItem
(
                        path:source.Path.ToString(), bodyId:source.Body.ToString(),
                        featureId:source.Feature?.ToString(), revision:source.Revision.ToString(),
                        asset:source.Asset.Sha256
)).ToArray()
)), offset, limit);

        return Page(snapshot, area, sheet.Dimensions
            .Where(dimension => id is null || dimension.Id == id)
            .OrderBy(dimension => dimension.Id)
            .Select(dimension => new DrawingDimensionItem
(
                sheetId:sheetId.ToString("D"), id:dimension.Id.ToString("D"),
                viewId:dimension.ViewId.ToString("D"), kind:dimension.Kind.ToString(),
                Value:dimension.Value, UpperTolerance:dimension.UpperTolerance, LowerTolerance:dimension.LowerTolerance,
                StaleReason:dimension.StaleReason, first:DatumIdentity(dimension.First),
                second:dimension.Second is { } second ? DatumIdentity(second) : null
)), offset, limit);
    }

    private static object DatumIdentity(AssemblyDatumReference datum) => new DatumIdentityJson
(
        path:datum.Path.ToString(), definitionId:datum.DefinitionId.ToString(),
        bodyId:datum.BodyId.ToString(), featureId:datum.FeatureId?.ToString(),
        revision:datum.Revision.ToString(), asset:datum.Asset.Sha256,
        Fingerprint:datum.Fingerprint, FullTopologyIndex:datum.FullTopologyIndex, geometry:datum.Geometry.ToString()
);

    // Items are written by their runtime types (sealed records), as the former typed arrays wrote them.
    private static object Page(DocumentSnapshot snapshot, string area, IEnumerable<object> source,
        int offset, int limit)
    {
        var total = source.Count();
        var items = source.Skip(offset).Take(limit).ToArray();
        return new InspectionPage(success:true, documentId:snapshot.Id.ToString(),
            stateId:snapshot.StateId.ToString(), area:area, total:total, offset:offset, limit:limit,
            hasMore:offset + items.Length < total, items:items);
    }

    private static object InspectAssembly(DocumentSnapshot snapshot, Guid? id, int offset, int limit)
    {
        var instances = snapshot.EnumerateOccurrences()
            .Where(x => id is null || x.Path.Slots.Contains(new ComponentSlotId(id.Value)))
            .Select(x => new AssemblyInstanceItem(path:x.Path.ToString(), Name:x.Name,
                definitionId:x.DefinitionId.ToString()));
        var constraints = snapshot.AssemblyConstraints.Values
            .Where(x => id is null || x.Id.Value == id)
            .OrderBy(x => x.Name).ThenBy(x => x.Id.Value)
            .Select(x => new AssemblyConstraintItem(id:x.Id.ToString(), Name:x.Name, kind:x.Kind.ToString(),
                IsEnabled:x.IsEnabled, primaryPath:x.PrimaryPath.ToString(),
                secondaryPath:x.SecondaryPath?.ToString(), TargetDistanceMm:x.TargetDistanceMm,
                evaluation:x.Evaluate(snapshot).Status.ToString()));
        var instanceTotal = instances.Count();
        var constraintTotal = constraints.Count();
        return new AssemblyPage(success:true, documentId:snapshot.Id.ToString(),
            stateId:snapshot.StateId.ToString(), area:"assembly", offset:offset, limit:limit,
            total:constraintTotal, instanceTotal:instanceTotal,
            hasMoreInstances:offset + limit < instanceTotal,
            hasMoreConstraints:offset + limit < constraintTotal,
            items:new AssemblyPageItems(instances:instances.Skip(offset).Take(limit).ToArray(),
                constraints:constraints.Skip(offset).Take(limit).ToArray()));
    }

    private static async Task<string> EditAsync(JsonElement args, CadDocumentViewModel document,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (document.IsReadOnly || document.IsClosingRequested)
            throw new InvalidOperationException("The active document cannot be edited.");
        var snapshot = document.Session.Snapshot;
        if (RequiredGuid(args, "documentId") != snapshot.Id.Value ||
            RequiredGuid(args, "stateId") != snapshot.StateId.Value)
            throw new InvalidOperationException("Document or state changed. Inspect again before editing.");
        var action = RequiredString(args, "action");
        if(action=="reselect_region_sources")return await CadSketchRegionReselectionAuthoring.ApplyAsync(document,args,cancellationToken);
        if(action is "offset_sketch_loop" or "offset_sketch_regions")return await CadSketchOffsetAuthoring.ApplyAsync(document,args,action,cancellationToken);
        if(action is "set_sketch_contact" or "delete_sketch_contact")return await CadSketchContactAuthoring.ApplyAsync(document,args,action,cancellationToken);
        if(action is "set_sketch_curvature" or "delete_sketch_curvature")return await CadSketchCurvatureAuthoring.ApplyAsync(document,args,action,cancellationToken);
        if(action is "set_relation" or "delete_relation")return await CadSketchRelationAuthoring.ApplyAsync(document,args,action,cancellationToken);
        if(action is "set_sketch_finite_contact" or "delete_sketch_finite_contact")return await CadSketchFiniteContactAuthoring.ApplyAsync(document,args,action,cancellationToken);
        ICadDocumentCommand command;
        Guid? createdId = null;
        switch (action)
        {
            case "create_box":
            case "create_cylinder":
            {
                var parts = snapshot.Definitions.Values.OfType<PartDefinition>().ToArray();
                var requestedPart = OptionalGuid(args, "partId");
                if (parts.Length > 0 && requestedPart is null)
                    throw new ArgumentException("Specify an exact partId before creating geometry.");
                DefinitionId? part = null;
                if (requestedPart is { } partGuid)
                {
                    part = new DefinitionId(partGuid);
                    if (!snapshot.Definitions.TryGetValue(part.Value, out var definition) ||
                        definition is not PartDefinition)
                        throw new InvalidOperationException("Exact part ID is missing.");
                }
                var layerGuid = OptionalGuid(args, "layerId");
                var materialGuid = OptionalGuid(args, "materialId");
                var layer = layerGuid is { } lg ? new LayerId(lg) : (LayerId?)null;
                var material = materialGuid is { } mg ? new MaterialId(mg) : (MaterialId?)null;
                var x = OptionalNumber(args, "x", 0);
                var y = OptionalNumber(args, "y", 0);
                var z = OptionalNumber(args, "z", 0);
                if (Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) > 1_000_000)
                    throw new ArgumentException("Placement is outside the supported range.");
                var height = PositiveDimension(args, "height");
                GeometryRecipe recipe = action == "create_box"
                    ? new BoxRecipe(PositiveDimension(args, "width"),
                        PositiveDimension(args, "depth"), height, RigidTransform3d.Translate(x, y, z))
                    : new CylinderRecipe(PositiveDimension(args, "radius"), height,
                        RigidTransform3d.Translate(x, y, z));
                command = new AddBodyCommand(recipe, RequiredString(args, "name"), part, layer, material);
                break;
            }
            case "create_sketch_rectangle":
            {
                var part = new DefinitionId(RequiredGuid(args, "partId"));
                if (!snapshot.Definitions.TryGetValue(part, out var definition) || definition is not PartDefinition)
                    throw new InvalidOperationException("Exact part ID is missing.");
                var x = RequiredNumber(args, "x");
                var y = RequiredNumber(args, "y");
                var width = RequiredNumber(args, "width");
                var height = RequiredNumber(args, "height");
                if (width is <= 0 or > 1_000_000 || height is <= 0 or > 1_000_000 ||
                    Math.Abs(x) > 1_000_000 || Math.Abs(y) > 1_000_000)
                    throw new ArgumentException("Rectangle coordinates or dimensions are outside the supported range.");
                var sketch = CadSketch.Create(part, RequiredString(args, "name"), RigidTransform3d.Identity);
                var draft = new SketchDraft(sketch);
                draft.AddRectangle(new Point2d(x, y), new Point2d(x + width, y + height));
                createdId = sketch.Id.Value;
                command = new UpsertSketchCommand(draft.Value, new ManagedSketchConstraintSolver());
                break;
            }
            case "rename_sketch":
            {
                var id = new SketchId(RequiredGuid(args, "id"));
                var revision = RequiredGuid(args, "revision");
                if (!snapshot.Sketches.TryGetValue(id, out var sketch) || sketch.Revision != revision)
                    throw new InvalidOperationException("Sketch identity or revision changed. Inspect again.");
                command = new UpsertSketchCommand(sketch with { Name = RequiredString(args, "name") },
                    new ManagedSketchConstraintSolver());
                break;
            }
            case "fix_assembly_instance":
            {
                var path = ExactPath(args, "path", snapshot);
                var id = AssemblyConstraintId.New();
                createdId = id.Value;
                command = AssemblyConstraintCommands.AddFixed(id, RequiredString(args, "name"), path);
                break;
            }
            case "set_assembly_constraint_enabled":
            {
                var id = new AssemblyConstraintId(RequiredGuid(args, "id"));
                if (!snapshot.AssemblyConstraints.ContainsKey(id)) throw new KeyNotFoundException("Assembly relation is missing.");
                command = AssemblyConstraintCommands.SetEnabled(id, RequiredBoolean(args, "enabled"));
                break;
            }
            case "set_assembly_distance":
            {
                var id = new AssemblyConstraintId(RequiredGuid(args, "id"));
                if (!snapshot.AssemblyConstraints.ContainsKey(id)) throw new KeyNotFoundException("Assembly relation is missing.");
                command = AssemblyConstraintCommands.SetDistance(id, RequiredNumber(args, "distanceMm"));
                break;
            }
            case "create_drawing_sheet":
            {
                var sheet = TechnicalDrawingSheet.A4Landscape(RequiredString(args, "name"));
                createdId = sheet.Id;
                command = TechnicalDrawingCommands.AddSheet(sheet);
                break;
            }
            case "rename_drawing_sheet":
            {
                var id = RequiredGuid(args, "id");
                if (!snapshot.DrawingSheets.TryGetValue(id, out var sheet))
                    throw new KeyNotFoundException("Drawing sheet is missing.");
                command = TechnicalDrawingCommands.EditSheet(id, RequiredString(args, "name"),
                    sheet.WidthMm, sheet.HeightMm, sheet.Unit, sheet.Title, sheet.Author);
                break;
            }
            case "add_drawing_view":
            {
                var sheetId = RequiredGuid(args, "sheetId");
                if (!snapshot.DrawingSheets.ContainsKey(sheetId))
                    throw new KeyNotFoundException("Drawing sheet is missing.");
                OccurrencePath path;
                try { path = ExactPath(args, "path", snapshot); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException)
                {
                    return CadAgentJson.Serialize(new EditRejection
(
                        success:false, action:action, rejection:"drawing_view_path_invalid",
                        message:error.Message + " add_drawing_view requires a complete occurrences.items[].path, including the document and every instance slot; a document ID, leaf slot or empty string is not a source path. Read cad_inspect occurrences without an id filter and explicitly choose the intended source. For the cad_drawing create/type=view entry, first read its view contract and place author fields in authorJson.",
                        sourceRead:new ToolRequest(toolName:"cad_inspect", arguments:new InspectArguments(area:"occurrences", offset:0, limit:8)),
                        contractRead:new ContractToolRequest(toolName:"cad_drawing", arguments:new ContractArguments(action:"contract", type:"view")),
                        nextStep:"Read the source list and current cad_status, then explicitly resubmit the intended view with the exact sheet and chosen source. These suggestions were not executed; no source or identity was inferred, supplied or repaired."
),CadAgentJson.Plain);
                }
                var kindName = RequiredString(args, "kind");
                if (!Enum.TryParse<DrawingViewKind>(kindName, false, out var kind) ||
                    kind is not (DrawingViewKind.Front or DrawingViewKind.Top or DrawingViewKind.Right or DrawingViewKind.Isometric))
                    throw new ArgumentException("Drawing view kind must be Front, Top, Right or Isometric.");
                var viewId = Guid.NewGuid();
                createdId = viewId;
                command = TechnicalDrawingCommands.AddView(sheetId, viewId, RequiredString(args, "name"),
                    kind, new Point2d(RequiredNumber(args, "centerX"), RequiredNumber(args, "centerY")),
                    RequiredNumber(args, "scale"), path);
                break;
            }
            case "delete":
            {
                // One action keeps the default tool catalog inside its context budget; the exact id names a feature or a body.
                var id = RequiredGuid(args, "id");
                if (snapshot.Features.ContainsKey(new FeatureId(id))) command = new DeleteFeatureCommand(new FeatureId(id));
                else if (snapshot.Bodies.ContainsKey(new BodyId(id))) command = new DeleteBodyCommand(new BodyId(id));
                else throw new KeyNotFoundException("No feature or body has this id. Inspect features or bodies again.");
                break;
            }
            default: throw new ArgumentException("Unknown edit action.");
        }
        await document.Session.ExecuteAsync(command, cancellationToken, DocumentCommandExpectation.Capture(snapshot));
        var after = document.Session.Snapshot;
        if (action is "create_box" or "create_cylinder")
        {
            var bodyId = after.Bodies.Keys.Except(snapshot.Bodies.Keys).Single();
            var body = after.Bodies[bodyId];
            return CadAgentJson.Serialize(new EditedBodyReply(success:true, action:action, id:bodyId.ToString(),
                bodyId:bodyId.ToString(), featureId:body.Producer?.ToString(),
                partId:body.PartId.ToString(), documentId:after.Id.ToString(),
                stateId:after.StateId.ToString()),CadAgentJson.Plain);
        }
        var resultId = createdId?.ToString("D") ??
            (args.TryGetProperty("id", out var inputId) && inputId.ValueKind == JsonValueKind.String
                ? inputId.GetString() : null);
        return CadAgentJson.Serialize(new EditReply(success:true, action:action, id:resultId,
            documentId:after.Id.ToString(), stateId:after.StateId.ToString()),CadAgentJson.Plain);
    }

    private static string RequiredString(JsonElement args, string key, int maxLength = 256) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is { Length: > 0 } text && text.Length <= maxLength && !string.IsNullOrWhiteSpace(text)
            ? text : throw new ArgumentException($"Missing or invalid {key}.");
    private static Guid RequiredGuid(JsonElement args, string key) =>
        Guid.TryParse(RequiredString(args, key), out var value) && value != Guid.Empty
            ? value : throw new ArgumentException($"Invalid {key}.");
    private static Guid? OptionalGuid(JsonElement args, string key) =>
        args.TryGetProperty(key, out _) ? RequiredGuid(args, key) : null;
    private static int OptionalInt(JsonElement args, string key, int fallback, int minimum, int maximum)
    {
        if (!args.TryGetProperty(key, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) ||
            number < minimum || number > maximum)
            throw new ArgumentException($"Invalid {key}; expected {minimum}–{maximum}.");
        return number;
    }
    private static double OptionalNumber(JsonElement args, string key, double fallback) =>
        args.TryGetProperty(key, out _) ? RequiredNumber(args, key) : fallback;
    private static double PositiveDimension(JsonElement args, string key)
    {
        var value = RequiredNumber(args, key);
        if (value is <= 0 or > 1_000_000)
            throw new ArgumentException($"Invalid {key}; expected a positive millimeter value up to 1,000,000.");
        return value;
    }
    private static bool RequiredBoolean(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : throw new ArgumentException($"Missing or invalid {key}.");
    private static double RequiredNumber(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number : throw new ArgumentException($"Missing or invalid {key}.");

    private static OccurrencePath ExactPath(JsonElement args, string key, DocumentSnapshot snapshot)
    {
        var tokens = RequiredString(args, key, 5000).Split('/');
        if (tokens.Length is < 2 or > 129 || !Guid.TryParse(tokens[0], out var documentId) ||
            documentId != snapshot.Id.Value)
            throw new ArgumentException("Instance path belongs to another document or is malformed.");
        var slots = new List<ComponentSlotId>();
        foreach (var token in tokens.Skip(1))
        {
            if (!Guid.TryParse(token, out var id) || id == Guid.Empty)
                throw new ArgumentException("Invalid instance slot ID.");
            slots.Add(new ComponentSlotId(id));
        }
        var path = new OccurrencePath(snapshot.Id, slots);
        if (!snapshot.EnumerateOccurrences().Any(x => x.Path.Equals(path)))
            throw new InvalidOperationException("Exact instance path is missing. Inspect again.");
        return path;
    }
    internal sealed record SelectPathRejection(bool success,string rejection,string message,string requestNote,ReadRequest[] readRequests,string[] occurrenceRequiredArguments,string[] bodyRequiredArguments);
    internal sealed record ReadRequest(string tool,InspectArguments arguments);
    internal sealed record SelectedOccurrenceReply(bool success,string documentId,string stateId,string path,string? bodyId);
    internal sealed record SelectedBodyReply(bool success,string documentId,string stateId,string path,string bodyId,string revision);
    internal sealed record DocumentItem(string rootAssemblyId,string displayUnit,GridItem grid,string workPlane,DocumentCounts counts);
    internal sealed record GridItem(bool Visible,double SpacingMm,bool Snap);
    internal sealed record DocumentCounts(int parts,int bodies,int features,int sketches,int layers,int materials,int drawings,int assemblyConstraints);
    internal sealed record PartItem(string id,string Name,int bodies,int features,bool external);
    internal sealed record BodyItem(string id,string Name,string partId,string? featureId,string kind,string revision,double VolumeMm3,Bounds3d bounds,string layerId,string? materialId,bool IsVisible);
    internal sealed record FeatureItem(string id,string Name,string partId,string recipe,string outputBodyId,string[] inputs,bool IsStale,bool IsSuppressed);
    internal sealed record LayerItem(string id,string Name,uint Argb,bool IsVisible,bool IsLocked);
    internal sealed record MaterialItem(string id,string Name,double DensityKgPerMm3,CadMaterialAppearance? appearance);
    internal sealed record SelectionItem(string path,string? bodyId,string? revision,string? name,bool current);
    internal sealed record SketchItem(string id,string Name,string partId,string revision,int points,int lines,int circles,int arcs,int beziers,int splines,int constraints);
    internal sealed record OccurrenceItem(string path,string Name,string definitionId,bool IsVisible,Vector3d translation);
    internal sealed record DrawingItem(string id,string Name,double WidthMm,double HeightMm,string unit,int viewTotal,int dimensionTotal,DrawingViewSummary[] views,DrawingDimensionSummary[] dimensions);
    internal sealed record DrawingViewSummary(string id,string Name,string kind,double Scale,SheetPoint center,string? StaleReason,int sourceCount);
    internal sealed record SheetPoint(double X,double Y);
    internal sealed record DrawingDimensionSummary(string id,string viewId,string kind,double Value,string? StaleReason);
    internal sealed record DrawingViewItem(string sheetId,string id,string Name,string kind,string? parentView,double Scale,SheetPoint center,string? StaleReason,int sourceCount,DrawingSourceItem[] sources);
    internal sealed record DrawingDimensionItem(string sheetId,string id,string viewId,string kind,double Value,double UpperTolerance,double LowerTolerance,string? StaleReason,object first,object? second);
    internal sealed record DatumIdentityJson(string path,string definitionId,string bodyId,string? featureId,string revision,string asset,string Fingerprint,int FullTopologyIndex,string geometry);
    internal sealed record InspectionPage(bool success,string documentId,string stateId,string area,int total,int offset,int limit,bool hasMore,object[] items);
    internal sealed record AssemblyInstanceItem(string path,string Name,string definitionId);
    internal sealed record AssemblyConstraintItem(string id,string Name,string kind,bool IsEnabled,string primaryPath,string? secondaryPath,double TargetDistanceMm,string evaluation);
    internal sealed record AssemblyPage(bool success,string documentId,string stateId,string area,int offset,int limit,int total,int instanceTotal,bool hasMoreInstances,bool hasMoreConstraints,AssemblyPageItems items);
    internal sealed record AssemblyPageItems(AssemblyInstanceItem[] instances,AssemblyConstraintItem[] constraints);
    internal sealed record EditRejection(bool success,string action,string rejection,string message,ToolRequest sourceRead,ContractToolRequest contractRead,string nextStep);
    internal sealed record ContractToolRequest(string toolName,ContractArguments arguments);
    internal sealed record EditedBodyReply(bool success,string action,string id,string bodyId,string? featureId,string partId,string documentId,string stateId);
    internal sealed record EditReply(bool success,string action,string? id,string documentId,string stateId);
}
