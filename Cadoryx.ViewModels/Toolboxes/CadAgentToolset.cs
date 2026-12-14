using System.Text.Json;
using Cadoryx.Agent;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Editor;
using static Cadoryx.ViewModels.Toolboxes.CadAgentJsonShapes;

namespace Cadoryx.ViewModels.Toolboxes;

internal sealed class CadAgentToolset : IAgentToolset
{
    private readonly ICadCommandLineService commands;
    private readonly CadDocumentViewModel? document;
    private readonly CadWorkspaceAuthoring? workspace;
    private readonly SynchronizationContext? uiContext;
    private static readonly IReadOnlyList<AiToolDefinition> Definitions =
    [
        Define("cad_status", "Document IDs/state/size/selection/commands.",
            "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}"),
        Define("cad_workspace", "list:{\"action\":\"list\"}, NO expected; edits:list.expected IDs/nulls; target separate.", CadAgentWorkspaceTools.Schema),
        Define("cad_command", "cad_status.commands, exact document/state. HISTORY:cad_history. Pre-commit cancel rolls back; committed succeeds.",
            "{\"type\":\"object\",\"properties\":{\"command\":{\"type\":\"string\"},\"documentId\":{\"type\":\"string\",\"format\":\"uuid\"},\"stateId\":{\"type\":\"string\",\"format\":\"uuid\"}},\"required\":[\"command\"],\"additionalProperties\":false}"),
        Define("cad_inspect", "IDs/authors mm/rad; id=object ID, not documentId; model_contract id=type. drawings:sheet IDs; drawing_views/dimensions:sheetId; timeline:partId; recipes:inputs; sketch_geometry:entities/rank.",
            "{\"type\":\"object\",\"properties\":{\"area\":{\"type\":\"string\",\"enum\":[\"document\",\"parts\",\"bodies\",\"features\",\"layers\",\"materials\",\"selection\",\"sketches\",\"occurrences\",\"assembly\",\"drawings\",\"drawing_views\",\"drawing_dimensions\",\"parameters\",\"parameter_bindings\",\"parameter_targets\",\"datums\",\"datum_associations\",\"timeline\",\"recipes\",\"sketch_geometry\",\"model_contract\",\"assembly_patterns\"]},\"id\":{\"type\":\"string\"},\"partId\":{\"type\":\"string\"},\"sheetId\":{\"type\":\"string\"},\"offset\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":100000},\"limit\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":50}},\"required\":[\"area\"],\"additionalProperties\":false}"),
        Define("cad_parameter", "Atomic mm/rad/scalar. Read state/parameter_targets; full IDs. New expression/reference:omit id; edits keep id. References cannot drive; bind rejects drivers; unbind:binding id; delete guards users. Returns IDs/state.", CadAgentParameterTools.Schema),
        Define("cad_history", "Exact documentId/stateId+cursor(null=end); reject stale. timeline; suppress:result revision. Reorder:IDs/dependencies/operands at history end. Rollback:session only. Preview:changed=false, previewChanged/cursor.", CadAgentHistoryTools.Schema),
        Define("cad_datum", "Planes/axes/points, part-local mm/rad. Read contract/datums edit input. New:omit id/revision; edit:keep owner/type. inspect_sources:native slots. Exact revisions/full path; no caches. Delete guards users; detach keeps values; no-op:no history.", CadAgentDatumTools.Schema),
        Define("cad_select", "Read cad_inspect occurrences/bodies. Exact documentId/stateId/full path; bodyId/revision for bodies; reject stale/ambiguous.",
            "{\"type\":\"object\",\"properties\":{\"documentId\":{\"type\":\"string\"},\"stateId\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"},\"bodyId\":{\"type\":\"string\"},\"revision\":{\"type\":\"string\"}},\"required\":[\"documentId\",\"stateId\",\"path\"],\"additionalProperties\":false}"),
        Define("cad_model", "Recipes:model_contract(type), recipes(edit), sketch_geometry(entities). Exact state/revisions; part-local mm/rad. inspect_contours:native chains; cad_datum inspect_sources:seeds. Keep type/operands. set_assembly:full path. New:omit id. Explicit reselect/detach; returns IDs.",CadAgentModelTools.Schema),
        Define("cad_file", "save/export/report/pdf/template_export: read contract; exact documentId/stateId, absolute path, explicit overwrite, template id. Receipt:bytes/hash/source/diagnostics. Non-save:history end. PDF rejects stale references; no undo. Report actual path/hash; never claim a rejected or failed file write succeeded.", CadAgentFileTools.Schema),
        Define("cad_drawing", "contract: only action/type, no IDs. Schema ONLY. inspect/create:type+documentId+stateId; authorJson string; sheetId; no id/cache.",CadAgentDrawingTools.Schema),
        Define("cad_edit", "Exact document/state,mm. Contact/G2:sketch_geometry contract,id/revision. Offset:sketchId/revision,seeds(loop=1),distanceMm,join(default Miter).No guessed topology.",
            "{\"type\":\"object\",\"properties\":{\"action\":{\"type\":\"string\",\"enum\":[\"create_box\",\"create_cylinder\",\"create_sketch_rectangle\",\"rename_sketch\",\"set_sketch_contact\",\"delete_sketch_contact\",\"set_sketch_curvature\",\"delete_sketch_curvature\",\"set_sketch_finite_contact\",\"delete_sketch_finite_contact\",\"set_relation\",\"delete_relation\",\"offset_sketch_loop\",\"offset_sketch_regions\",\"reselect_region_sources\",\"fix_assembly_instance\",\"set_assembly_constraint_enabled\",\"set_assembly_distance\",\"create_drawing_sheet\",\"rename_drawing_sheet\",\"add_drawing_view\",\"delete\"]},\"documentId\":{\"type\":\"string\"},\"stateId\":{\"type\":\"string\"},\"id\":{\"type\":\"string\"},\"revision\":{\"type\":\"string\"},\"sketchId\":{\"type\":\"string\"},\"sources\":{\"type\":\"array\",\"items\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"seeds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"maxItems\":256},\"join\":{\"type\":\"string\",\"enum\":[\"Miter\",\"Round\",\"Bevel\"]},\"corners\":{\"type\":\"array\"},\"constraintId\":{\"type\":\"string\"},\"relation\":{\"type\":\"string\"},\"curveA\":{\"type\":\"string\"},\"curveB\":{\"type\":\"string\"},\"parameterA\":{\"type\":\"number\"},\"parameterB\":{\"type\":\"number\"},\"parameterMode\":{\"type\":\"string\",\"enum\":[\"Fixed\",\"SolveA\",\"SolveB\",\"SolveBoth\"]},\"seedA\":{\"type\":\"number\"},\"lowerA\":{\"type\":\"number\"},\"upperA\":{\"type\":\"number\"},\"seedB\":{\"type\":\"number\"},\"lowerB\":{\"type\":\"number\"},\"upperB\":{\"type\":\"number\"},\"direction\":{\"type\":\"string\",\"enum\":[\"SameDirection\",\"OppositeDirection\"]},\"continuity\":{\"type\":\"string\",\"enum\":[\"G1\",\"G2\"]},\"branch\":{\"type\":\"string\",\"enum\":[\"LineLeft\",\"LineRight\",\"External\",\"AContainsB\",\"BContainsA\"]},\"name\":{\"type\":\"string\"},\"partId\":{\"type\":\"string\"},\"layerId\":{\"type\":\"string\"},\"materialId\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"},\"sheetId\":{\"type\":\"string\"},\"kind\":{\"type\":\"string\",\"enum\":[\"Front\",\"Top\",\"Right\",\"Isometric\"]},\"enabled\":{\"type\":\"boolean\"},\"distanceMm\":{\"type\":\"number\"},\"x\":{\"type\":\"number\"},\"y\":{\"type\":\"number\"},\"z\":{\"type\":\"number\"},\"width\":{\"type\":\"number\"},\"depth\":{\"type\":\"number\"},\"radius\":{\"type\":\"number\"},\"height\":{\"type\":\"number\"},\"scale\":{\"type\":\"number\"},\"centerX\":{\"type\":\"number\"},\"centerY\":{\"type\":\"number\"}},\"required\":[\"action\",\"documentId\",\"stateId\"],\"additionalProperties\":false}")
    ];

    // Optional authoring keeps the original default catalog and its context contract.
    private static readonly AiToolDefinition MaterialDefinition = Define("cad_material",
        "Inspect/set complete material profiles and owned texture descriptors. Read contract; exact document/state. assign also needs body/revision. Imported styles require explicit override; pixel imports never persist paths.", CadMaterialAuthoring.Schema);

    private readonly CadHistoryAuthor? author;
    /// <param name="author">Marks the undo steps the tools commit (the assistant's turn), so they can be undone by identity later.</param>
    public CadAgentToolset(ICadCommandLineService commands, CadDocumentViewModel? document, CadWorkspaceAuthoring? workspace = null, CadHistoryAuthor? author = null)
    {
        this.commands = commands; this.document = document;
        this.workspace = workspace; this.author = author;
        uiContext = SynchronizationContext.Current;
    }

    public IReadOnlyList<AiToolDefinition> ToolDefinitions => Definitions;
    /// <summary>Every tool, the optional material tool included: MCP clients choose tools themselves.</summary>
    internal static IReadOnlyList<AiToolDefinition> AllDefinitions { get; } = [.. Definitions, MaterialDefinition];
    public IReadOnlyList<AiToolDefinition> SelectTools(string prompt, bool aggressive = false) =>
        (Priority(MaterialDefinition.Name, prompt) == 0 ? Definitions.Append(MaterialDefinition) : Definitions)
        .OrderBy(tool => Priority(tool.Name, prompt))
        .ThenBy(tool => tool.Parameters.GetRawText().Length + tool.Description.Length).ToArray();

    private static int Priority(string name, string prompt)
    {
        if (prompt.Contains(name, StringComparison.OrdinalIgnoreCase)) return 0;
        string[] hints = name switch
        {
            "cad_workspace" => ["新建文档", "打开文件", "切换文档", "激活文档", "workspace", "open document", "new document", "activate document"],
            "cad_material" => ["材质", "纹理", "金属度", "粗糙度", "material", "texture", "metallic", "roughness", "PBR", "マテリアル", "テクスチャ"],
            "cad_file" => ["保存", "导出", "报告", "save", "export", "report"],
            "cad_drawing" => ["工程图", "图纸", "剖切", "局部视图", "尺寸", "公差", "孔表", "drawing", "dimension", "tolerance", "hatching", "balloon"],
            "cad_datum" => ["基准", "datum"], "cad_parameter" => ["参数", "表达式", "parameter", "expression"],
            "cad_history" => ["回滚", "抑制", "重排", "rollback", "suppress", "reorder"],
            "cad_edit" => ["草图", "接触", "相切", "曲率", "偏移", "sketch", "contact", "curvature", "offset", "G1", "G2"],
            "cad_model" => ["拉伸", "旋转", "扫掠", "放样", "抽壳", "拔模", "阵列", "镜像", "孔", "extrude", "revolve", "sweep", "loft", "shell", "draft", "pattern", "mirror", "hole"],
            _ => []
        };
        if (hints.Any(hint => prompt.Contains(hint, StringComparison.OrdinalIgnoreCase))) return 0;
        return name is "cad_status" or "cad_inspect" ? 1 : 2;
    }

    public Task<string> ExecuteAsync(AiToolCall call, CancellationToken cancellationToken)
    {
        if (uiContext is null || ReferenceEquals(SynchronizationContext.Current, uiContext))
            return ExecuteCoreAsync(call, cancellationToken);
        return ExecuteOnUiThreadAsync(call, cancellationToken);
    }

    private async Task<string> ExecuteOnUiThreadAsync(AiToolCall call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        // 0 = queued, 1 = started on UI thread (ExecuteCoreAsync owns cancellation semantics so post-commit receipts survive), 2 = cancelled before starting
        int state = 0;
        using var registration = cancellationToken.Register(() =>
        {
            if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
                completion.TrySetCanceled(cancellationToken);
        });
        uiContext!.Post(async _ =>
        {
            if (Interlocked.CompareExchange(ref state, 1, 0) != 0)
            {
                completion.TrySetCanceled(cancellationToken);
                return;
            }
            try { completion.TrySetResult(await ExecuteCoreAsync(call, cancellationToken)); }
            catch (OperationCanceledException) { completion.TrySetCanceled(cancellationToken); }
            catch (Exception e) { completion.TrySetException(e); }
        }, null);
        return await completion.Task.ConfigureAwait(false);
    }

    private async Task<string> ExecuteCoreAsync(AiToolCall call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Set here, on the flow that runs the tool, so it reaches the session whichever thread or context the call came from.
        using var authored = author is null ? default : author.Enter();
        var document = workspace is null ? this.document : workspace.ActiveDocument;
        if (call.Name == "cad_workspace") return await CadAgentWorkspaceTools.ExecuteAsync(call, workspace, cancellationToken);
        if (call.Name == "cad_status")
        {
            var snapshot = document is null || document.IsDetached ? null : document.Session.Snapshot;
            return CadAgentJson.Serialize(document is null || document.IsDetached
                ? new StatusReply(active:false, name:"", documentId:"", stateId:"",
                    bodies:0, parts:0, features:0, sketches:0, drawings:0, selected:0,
                    commands:commands.Commands.Where(x => DedicatedCommandTool(x.Name) is null).Select(x => x.Syntax).ToArray(),
                    commandTools:new CommandToolNames(HISTORY:"cad_history", WORKSPACE:"cad_workspace", WS:"cad_workspace"))
                : new StatusReply(active:true, name:snapshot!.Name, documentId:snapshot.Id.ToString(),
                    stateId:snapshot.StateId.ToString(), bodies:snapshot.Bodies.Count,
                    parts:snapshot.Definitions.Values.OfType<Cadoryx.Db.PartDefinition>().Count(),
                    features:snapshot.Features.Count, sketches:snapshot.Sketches.Count,
                    drawings:snapshot.DrawingSheets.Count, selected:new CadCommandContext(document).SelectionCount,
                    commands:commands.Commands.Where(x => DedicatedCommandTool(x.Name) is null).Select(x => x.Syntax).ToArray(),
                    commandTools:new CommandToolNames(HISTORY:"cad_history", WORKSPACE:"cad_workspace", WS:"cad_workspace")),CadAgentJson.Plain);
        }
        if (call.Name is "cad_inspect" or "cad_select" or "cad_edit")
            return await CadAgentDocumentTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_material")
            return await CadMaterialAuthoring.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_parameter")
            return await CadAgentParameterTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_history")
            return await CadAgentHistoryTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_datum")
            return await CadAgentDatumTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_model")
            return await CadAgentModelTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_file")
            return await CadAgentFileTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name == "cad_drawing")
            return await CadAgentDrawingTools.ExecuteAsync(call, document, cancellationToken);
        if (call.Name != "cad_command") return CadAgentJson.Serialize(new MessageReply(success:false, message:"Unknown tool."),CadAgentJson.Plain);
        string input;
        CadCommandContext? context = null;
        try
        {
            using var arguments = JsonDocument.Parse(call.ArgumentsJson);
            if (arguments.RootElement.ValueKind != JsonValueKind.Object ||
                !arguments.RootElement.TryGetProperty("command", out var value) || value.ValueKind != JsonValueKind.String)
                return CadAgentJson.Serialize(new MessageReply(success:false, message:"Missing command."),CadAgentJson.Plain);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in arguments.RootElement.EnumerateObject())
                if (property.Name is not ("command" or "documentId" or "stateId") || !names.Add(property.Name))
                    throw new ArgumentException("Unknown or duplicate command argument.");
            input = value.GetString() ?? "";
            if (document is not null && !document.IsDetached)
            {
                Guid ExactGuid(string name)
                {
                    if (!arguments.RootElement.TryGetProperty(name, out var item) || item.ValueKind != JsonValueKind.String ||
                        !Guid.TryParse(item.GetString(), out var id) || id == Guid.Empty)
                        throw new ArgumentException("An active document requires exact documentId and stateId. Inspect again before running commands.");
                    return id;
                }
                context = new CadCommandContext(document, new(new DocumentId(ExactGuid("documentId")), new DocumentStateId(ExactGuid("stateId"))));
            }
            else if (names.Contains("documentId") || names.Contains("stateId"))
                throw new ArgumentException("The requested document is no longer active.");
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return CadAgentJson.Serialize(new MessageReply(success:false, message:error is JsonException ? "Invalid tool arguments." : error.Message),CadAgentJson.Plain);
        }
        if (input.Length > 4096) return CadAgentJson.Serialize(new MessageReply(success:false, message:"Command too long."),CadAgentJson.Plain);
        try
        {
            var first = CadCommandLineService.Tokenize(input).FirstOrDefault();
            if (DedicatedCommandTool(first) == "cad_history")
                return CadAgentJson.Serialize(new MessageReply(success:false, message:"Use cad_history with the exact inspected cursor for history commands."),CadAgentJson.Plain);
            if (DedicatedCommandTool(first) == "cad_workspace")
                return CadAgentJson.Serialize(new MessageReply(success:false, message:"Use cad_workspace with the exact inspected workspace identity."),CadAgentJson.Plain);
        }
        catch (FormatException error) { return CadAgentJson.Serialize(new MessageReply(success:false, message:error.Message),CadAgentJson.Plain); }
        var result = await commands.ExecuteAsync(input, context, cancellationToken);
        if (result.IsCancelled) throw new OperationCanceledException(cancellationToken);
        return CadAgentJson.Serialize(new CommandReply(success:result.Success, message:result.Message,
            documentId:context is null ? null : document!.Session.Snapshot.Id.ToString(),
            stateId:context is null ? null : document!.Session.Snapshot.StateId.ToString()),CadAgentJson.Plain);
    }

    // Keep the advertised cad_command catalog consistent with the execution guard.
    private static string? DedicatedCommandTool(string? command) => command?.ToUpperInvariant() switch
    {
        "HISTORY" => "cad_history",
        "WORKSPACE" or "WS" => "cad_workspace",
        _ => null
    };

    private static AiToolDefinition Define(string name, string description, string schema) =>
        // The transport emits compact JSON. Store that representation so context budgeting
        // does not charge formatting whitespace and silently drop an otherwise fitting tool.
        new(name, description, CadAgentJson.SerializeToElement(JsonDocument.Parse(schema).RootElement,CadAgentJson.Plain));
    internal sealed record StatusReply(bool active,string name,string documentId,string stateId,int bodies,int parts,int features,int sketches,int drawings,int selected,string[] commands,CommandToolNames commandTools);
    internal sealed record CommandToolNames(string HISTORY,string WORKSPACE,string WS);
    internal sealed record CommandReply(bool success,string message,string? documentId,string? stateId);
}
