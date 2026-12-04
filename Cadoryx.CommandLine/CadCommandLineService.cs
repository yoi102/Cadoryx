using System.Text;
using Cadoryx.Db;

namespace Cadoryx.CommandLine;

public sealed record CadCommandDescriptor(string Name, string Aliases, string Syntax, string Description);
public sealed record CadCommandResult(bool Success, string Message, bool ClearOutput = false, bool IsCancelled = false)
{
    /// <summary>A refusal as a message the window shows in its own language; <see cref="Message"/> keeps the English text that agents and logs read.</summary>
    public CadMessage? Refusal { get; init; }
    /// <summary>The commands a HELP answer describes, so that the window can show their descriptions in its own language; <see cref="Message"/> stays English.</summary>
    public IReadOnlyList<CadCommandDescriptor>? Help { get; init; }
}
public sealed record CadGridState(bool Visible, double SpacingMm, bool Snap);

public interface ICadCommandContext
{
    Task<CadCommandResult> ReselectSketchRegionSourcesAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.WholeRegionReselectionUnavailable","Whole-region source reselection is unavailable in this context.")));
    Task<CadCommandResult> OffsetSketchAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.SketchOffsetUnavailable","Sketch offset is unavailable in this context.")));
    Task<CadCommandResult> EditMaterialAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.MaterialAuthoringUnavailable","Material authoring is unavailable in this context.")));
    void ValidateInvocation() { }
    CadCommandResult InspectAuthoring(string area, int offset, int limit, Guid? partId = null) =>
        CadCommandLineService.Refused(new CadMessage("Commands.AuthoringInspectionUnavailable", "Authoring inspection is unavailable in this context."));
    Task<CadCommandResult> EditParameterAsync(CadParameterEditRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.ParameterEditingUnavailable", "Parameter editing is unavailable in this context.")));
    Task<CadCommandResult> EditTimelineAsync(CadTimelineEditRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.HistoryEditingUnavailable", "History editing is unavailable in this context.")));
    Task<CadCommandResult> EditDatumAsync(string requestJson, CancellationToken cancellationToken = default) =>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.DatumAuthoringUnavailable", "Datum authoring is unavailable in this context.")));
    Task<CadCommandResult> EditModelAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.ModelAuthoringUnavailable","Model authoring is unavailable in this context.")));
    Task<CadCommandResult> EditSketchContactAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.SketchContactAuthoringUnavailable","Sketch contact authoring is unavailable in this context.")));
    Task<CadCommandResult> EditSketchRelationAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.SketchRelationAuthoringUnavailable","Sketch relation authoring is unavailable in this context.")));
    Task<CadCommandResult> EditSketchCurvatureAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.SketchCurvatureAuthoringUnavailable","Sketch curvature authoring is unavailable in this context.")));
    Task<CadCommandResult> EditSketchFiniteContactAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.FiniteContactAuthoringUnavailable","Finite contact authoring is unavailable in this context.")));
    CadCommandResult InspectModelContract(string type,int offset=0,int limit=1)=>CadCommandLineService.Refused(new CadMessage("Commands.ModelContractsUnavailable","Model contracts are unavailable in this context."));
    Task<CadCommandResult> WriteFileAsync(string requestJson, CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.FileOutputUnavailable","File output is unavailable in this context.")));
    CadCommandResult InspectFileContract()=>CadCommandLineService.Refused(new CadMessage("Commands.FileContractsUnavailable","File contracts are unavailable in this context."));
    Task<CadCommandResult> EditDrawingAsync(string requestJson,CancellationToken cancellationToken=default)=>
        Task.FromResult(CadCommandLineService.Refused(new CadMessage("Commands.DrawingAuthoringUnavailable","Drawing authoring is unavailable in this context.")));
    string DocumentName { get; }
    int BodyCount { get; }
    int SelectionCount { get; }
    bool CanUndo { get; }
    bool CanRedo { get; }
    IReadOnlyList<string> ListBodies(int limit);
    IReadOnlyList<string> FindBodies(string query, int limit);
    IReadOnlyList<string> ListSelection(int limit);
    IReadOnlyList<string> ListParts(int limit);
    IReadOnlyList<string> ListFeatures(int limit);
    IReadOnlyList<string> ListLayers(int limit);
    IReadOnlyList<string> ListMaterials(int limit);
    IReadOnlyList<string> ListSketches(int limit);
    IReadOnlyList<string> ListDrawings(int limit);
    IReadOnlyList<string> ListOccurrences(int limit);
    string ScaleSummary { get; }
    CadGridState Grid { get; }
    Task SetGridAsync(bool? visible = null, double? spacingMm = null, bool? snap = null, CancellationToken cancellationToken = default);
    string DisplayMode { get; }
    void SetDisplayMode(string mode);
    CadCommandResult IsolateSelection();
    CadCommandResult HideSelection();
    CadCommandResult ShowAll();
    CadCommandResult FocusSelection();
    CadCommandResult SelectBody(string exactName);
    Task UndoAsync(CancellationToken cancellationToken = default);
    Task RedoAsync(CancellationToken cancellationToken = default);
    void Fit();
    void SetView(string direction);
    void ClearSelection();
    void StartInteractiveTool(string kind);
    bool CancelInteractiveTool();
    Task CreateBoxAsync(string name, double width, double depth, double height, double x, double y, double z, CancellationToken cancellationToken = default);
    Task CreateCylinderAsync(string name, double radius, double height, double x, double y, double z, CancellationToken cancellationToken = default);
    Task CreateSphereAsync(string name, double radius, double x, double y, double z, CancellationToken cancellationToken = default) =>
        throw new CadMessage("Commands.ContextCannotCreateSpheres", "This command context cannot create spheres.").On(new NotSupportedException("This command context cannot create spheres."));
    Task CreateConeAsync(string name, double bottomRadius, double topRadius, double height, double x, double y, double z, CancellationToken cancellationToken = default) =>
        throw new CadMessage("Commands.ContextCannotCreateCones", "This command context cannot create cones.").On(new NotSupportedException("This command context cannot create cones."));
    Task CreateTorusAsync(string name, double majorRadius, double minorRadius, double x, double y, double z, CancellationToken cancellationToken = default) =>
        throw new CadMessage("Commands.ContextCannotCreateTori", "This command context cannot create tori.").On(new NotSupportedException("This command context cannot create tori."));
    Task CreateWedgeAsync(string name, double width, double depth, double height, double topWidth, double x, double y, double z, CancellationToken cancellationToken = default) =>
        throw new CadMessage("Commands.ContextCannotCreateWedges", "This command context cannot create wedges.").On(new NotSupportedException("This command context cannot create wedges."));
}

public interface ICadCommandLineService
{
    IReadOnlyList<CadCommandDescriptor> Commands { get; }
    IReadOnlyList<string> Complete(string prefix, int limit = 12);
    Task<CadCommandResult> ExecuteAsync(string input, ICadCommandContext? context, CancellationToken cancellationToken = default);
    Task<CadCommandResult> ExecuteAsync(string input, ICadCommandContext? context,
        ICadWorkspaceCommandContext? workspace, CancellationToken cancellationToken = default) => ExecuteAsync(input, context, cancellationToken);
}

public sealed partial class CadCommandLineService : ICadCommandLineService
{
    private readonly List<(CadCommandDescriptor Descriptor, Func<string[], ICadCommandContext?, CancellationToken, Task<CadCommandResult>> Run)> commands = [];
    private readonly Dictionary<string, int> lookup = new(StringComparer.OrdinalIgnoreCase);

    public CadCommandLineService()
    {
        RegisterAuthoringCommands();
        Register("HELP", "?", "HELP [command]", "List commands or show syntax.", (args, _) =>
        {
            if (args.Length > 1) return Refuse(UsageOf("HELP [command]"));
            if (args.Length == 1) return Task.FromResult(lookup.TryGetValue(args[0], out var index)
                ? new CadCommandResult(true, Describe(commands[index].Descriptor)) { Help = [commands[index].Descriptor] }
                : Refused(new CadMessage("Commands.UnknownCommand", $"Unknown command: {args[0]}", args[0])));
            return Task.FromResult(new CadCommandResult(true, string.Join(Environment.NewLine, Commands.Select(Describe))) { Help = Commands });
        });
        Register("CLEAR", "CLS", "CLEAR", "Clear terminal output.", (args, _) =>
            Task.FromResult(args.Length == 0 ? new CadCommandResult(true, "", true) : Refused(UsageOf("CLEAR"))));
        Register("STATUS", "ST", "STATUS", "Show the active document and selection.", (args, context) =>
            args.Length != 0 ? Refuse(UsageOf("STATUS")) : Done(true,
                $"{context!.DocumentName} | bodies: {context.BodyCount} | selected: {context.SelectionCount}"));
        Register("STATS", "", "STATS", "Show document definitions, instances, features and asset size.", (args, context) =>
            args.Length == 0 ? Done(true, context!.ScaleSummary) : Refuse(UsageOf("STATS")));
        Register("LIST", "LS", "LIST", "List the first 50 bodies in the active document.", (args, context) =>
            args.Length != 0 ? Refuse(UsageOf("LIST")) : Done(true,
                string.Join(Environment.NewLine, context!.ListBodies(50)) is { Length: > 0 } listing ? listing : "No bodies."));
        Register("FIND", "", "FIND name", "Find up to 30 matching body instances.", (args, context) =>
            args.Length != 1 || args[0].Length > 200 ? Refuse(UsageOf("FIND name")) : Done(true,
                string.Join(Environment.NewLine, context!.FindBodies(args[0], 30)) is { Length: > 0 } found ? found : "No matching bodies."));
        Register("SELECTION", "SEL", "SELECTION", "List selected body instances.", (args, context) =>
            args.Length != 0 ? Refuse(UsageOf("SELECTION")) : Done(true,
                string.Join(Environment.NewLine, context!.ListSelection(50)) is { Length: > 0 } selected ? selected : "Nothing selected."));
        RegisterList("PARTS", "", "List up to 50 part definitions.", context => context.ListParts(50));
        RegisterList("FEATURES", "", "List up to 50 modeling features.", context => context.ListFeatures(50));
        RegisterList("LAYERS", "", "List up to 50 document layers.", context => context.ListLayers(50));
        RegisterList("MATERIALS", "", "List up to 50 document materials.", context => context.ListMaterials(50));
        RegisterList("SKETCHES", "", "List up to 50 sketches.", context => context.ListSketches(50));
        RegisterList("DRAWINGS", "", "List up to 50 drawing sheets.", context => context.ListDrawings(50));
        RegisterList("OCCURRENCES", "INSTANCES", "List up to 50 assembly instances.", context => context.ListOccurrences(50));
        Register("SELECT", "", "SELECT exact-name", "Select a uniquely named body instance; ambiguous names are rejected.", (args, context) =>
        {
            if (args.Length != 1 || args[0].Length > 200) return Refuse(UsageOf("SELECT exact-name"));
            return Task.FromResult(context!.SelectBody(args[0]));
        });
        Register("UNDO", "U", "UNDO", "Undo the last document edit.", async (args, context, token) =>
        {
            if (args.Length != 0) return Refused(UsageOf("UNDO"));
            if (!context!.CanUndo) return Refused(new CadMessage("Commands.NothingToUndo", "Nothing to undo."));
            await context.UndoAsync(token); return new(true, "Undo completed.");
        });
        Register("REDO", "", "REDO", "Redo the last undone edit.", async (args, context, token) =>
        {
            if (args.Length != 0) return Refused(UsageOf("REDO"));
            if (!context!.CanRedo) return Refused(new CadMessage("Commands.NothingToRedo", "Nothing to redo."));
            await context.RedoAsync(token); return new(true, "Redo completed.");
        });
        Register("FIT", "ZE", "FIT", "Fit visible geometry to the viewport.", (args, context) =>
        {
            if (args.Length != 0) return Refuse(UsageOf("FIT"));
            context!.Fit(); return Done(true, "View fitted.");
        });
        Register("VIEW", "V", "VIEW TOP|FRONT|RIGHT|BACK|LEFT|BOTTOM|ISO|ISOFL|ISOBR|ISOBL", "Animate to a standard view (ISO looks from the front right; ISOFL, ISOBR and ISOBL from the front left, back right and back left).", (args, context) =>
        {
            if (args.Length != 1 || !Views.Contains(args[0], StringComparer.OrdinalIgnoreCase))
                return Refuse(UsageOf("VIEW TOP|FRONT|RIGHT|BACK|LEFT|BOTTOM|ISO|ISOFL|ISOBR|ISOBL"));
            context!.SetView(args[0]); return Done(true, $"View: {args[0].ToUpperInvariant()}");
        });
        Register("DESELECT", "DS", "DESELECT", "Clear the current selection.", (args, context) =>
        {
            if (args.Length != 0) return Refuse(UsageOf("DESELECT"));
            context!.ClearSelection(); return Done(true, "Selection cleared.");
        });
        Register("FOCUS", "", "FOCUS", "Focus the selected visible body or instance.", (args, context) =>
            args.Length == 0 ? Task.FromResult(context!.FocusSelection()) : Refuse(UsageOf("FOCUS")));
        Register("ISOLATE", "", "ISOLATE", "Show only the selected bodies or instance.", (args, context) =>
            args.Length == 0 ? Task.FromResult(context!.IsolateSelection()) : Refuse(UsageOf("ISOLATE")));
        Register("HIDE", "", "HIDE", "Temporarily hide the selected bodies or instance.", (args, context) =>
            args.Length == 0 ? Task.FromResult(context!.HideSelection()) : Refuse(UsageOf("HIDE")));
        Register("SHOWALL", "UNHIDE", "SHOWALL", "Restore temporarily hidden geometry.", (args, context) =>
            args.Length == 0 ? Task.FromResult(context!.ShowAll()) : Refuse(UsageOf("SHOWALL")));
        Register("DISPLAY", "", "DISPLAY [SHADED|WIREFRAME|HIDDENLINE|XRAY]", "Show or change viewport display mode.", (args, context) =>
        {
            if (args.Length == 0) return Done(true, $"Display: {context!.DisplayMode}");
            if (args.Length != 1 || !new[] { "SHADED", "WIREFRAME", "HIDDENLINE", "XRAY" }.Contains(args[0], StringComparer.OrdinalIgnoreCase))
                return Refuse(UsageOf("DISPLAY [SHADED|WIREFRAME|HIDDENLINE|XRAY]"));
            context!.SetDisplayMode(args[0]);
            return Done(true, $"Display: {context.DisplayMode}");
        });
        Register("GRID", "", "GRID [ON|OFF|SPACING mm|SNAP ON|OFF]", "Show or edit the current document grid.", async (args, context, token) =>
        {
            if (args.Length == 0) return new(true, GridMessage(context!.Grid));
            if (args.Length == 1 && TryOnOff(args[0], out var visible))
                await context!.SetGridAsync(visible: visible, cancellationToken: token);
            else if (args.Length == 2 && args[0].Equals("SNAP", StringComparison.OrdinalIgnoreCase) &&
                TryOnOff(args[1], out var snap))
                await context!.SetGridAsync(snap: snap, cancellationToken: token);
            else if (args.Length == 2 && args[0].Equals("SPACING", StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(args[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var spacing) &&
                double.IsFinite(spacing) && spacing is >= 0.1 and <= 1000)
                await context!.SetGridAsync(spacingMm: spacing, cancellationToken: token);
            else return Refused(new CadMessage("Commands.UsageGrid", "Usage: GRID [ON|OFF|SPACING mm|SNAP ON|OFF] (spacing 0.1–1000 mm)", "GRID [ON|OFF|SPACING mm|SNAP ON|OFF]"));
            return new(true, GridMessage(context!.Grid));
        });
        Register("TOOL", "", "TOOL BOX|CYLINDER|SPHERE|CONE|TORUS|WEDGE", "Start a mouse-driven solid construction in the viewport.", (args, context) =>
        {
            if (args.Length != 1 || !new[] { "BOX", "CYLINDER", "SPHERE", "CONE", "TORUS", "WEDGE" }.Contains(args[0], StringComparer.OrdinalIgnoreCase))
                return Refuse(UsageOf("TOOL BOX|CYLINDER|SPHERE|CONE|TORUS|WEDGE"));
            context!.StartInteractiveTool(args[0]);
            return Done(true, $"{args[0].ToUpperInvariant()} tool active. Set the shape with the mouse in the viewport.");
        });
        Register("CANCEL", "ESC", "CANCEL", "Cancel the active mouse-driven construction.", (args, context) =>
        {
            if (args.Length != 0) return Refuse(UsageOf("CANCEL"));
            return context!.CancelInteractiveTool()
                ? Done(true, "Construction cancelled.")
                : Refuse(new CadMessage("Commands.NoInteractiveConstruction", "No interactive construction is active."));
        });
        Register("BOX", "B", "BOX name width depth height [x y z]", "Create a box in the selected part, dimensions in mm.", async (args, context, token) =>
        {
            if (!TryPrimitive(args, 3, out var name, out var values)) return Refused(UsageOf("BOX name width depth height [x y z]"));
            await context!.CreateBoxAsync(name, values[0], values[1], values[2], values[3], values[4], values[5], token);
            return new(true, $"Box created: {name}");
        });
        Register("CYLINDER", "CYL", "CYLINDER name radius height [x y z]", "Create a cylinder in the selected part, dimensions in mm.", async (args, context, token) =>
        {
            if (!TryPrimitive(args, 2, out var name, out var values)) return Refused(UsageOf("CYLINDER name radius height [x y z]"));
            await context!.CreateCylinderAsync(name, values[0], values[1], values[3], values[4], values[5], token);
            return new(true, $"Cylinder created: {name}");
        });
        Register("SPHERE", "SPH", "SPHERE name radius [x y z]", "Create a sphere centred at x y z in the selected part, dimensions in mm.", async (args, context, token) =>
        {
            if (!TryPrimitive(args, 1, out var name, out var values)) return Refused(UsageOf("SPHERE name radius [x y z]"));
            await context!.CreateSphereAsync(name, values[0], values[3], values[4], values[5], token);
            return new(true, $"Sphere created: {name}");
        });
        Register("CONE", "", "CONE name bottomRadius topRadius height [x y z]", "Create a cone or frustum along +Z in the selected part; one radius may be 0.", async (args, context, token) =>
        {
            if (!TryPrimitive(args, 3, out var name, out var values, zeroAllowed: 0b011)) return Refused(UsageOf("CONE name bottomRadius topRadius height [x y z]"));
            await context!.CreateConeAsync(name, values[0], values[1], values[2], values[3], values[4], values[5], token);
            return new(true, $"Cone created: {name}");
        });
        Register("TORUS", "TOR", "TORUS name majorRadius tubeRadius [x y z]", "Create a torus around +Z in the selected part, dimensions in mm.", async (args, context, token) =>
        {
            if (!TryPrimitive(args, 2, out var name, out var values)) return Refused(UsageOf("TORUS name majorRadius tubeRadius [x y z]"));
            await context!.CreateTorusAsync(name, values[0], values[1], values[3], values[4], values[5], token);
            return new(true, $"Torus created: {name}");
        });
        Register("WEDGE", "", "WEDGE name width depth height topWidth [x y z]", "Create a wedge whose top face (at depth) has the given width; 0 gives a sharp edge.", async (args, context, token) =>
        {
            if (!TryPrimitive(args, 4, out var name, out var values, zeroAllowed: 0b1000)) return Refused(UsageOf("WEDGE name width depth height topWidth [x y z]"));
            await context!.CreateWedgeAsync(name, values[0], values[1], values[2], values[3], values[4], values[5], values[6], token);
            return new(true, $"Wedge created: {name}");
        });
    }

    private static readonly string[] Views = ["TOP", "FRONT", "RIGHT", "BACK", "LEFT", "BOTTOM", "ISO", "ISOFL", "ISOBR", "ISOBL"];
    private static bool TryOnOff(string input, out bool value)
    {
        value = input.Equals("ON", StringComparison.OrdinalIgnoreCase);
        return value || input.Equals("OFF", StringComparison.OrdinalIgnoreCase);
    }
    private static string GridMessage(CadGridState grid) =>
        $"Grid: {(grid.Visible ? "ON" : "OFF")} | spacing: {grid.SpacingMm.ToString(System.Globalization.CultureInfo.InvariantCulture)} mm | snap: {(grid.Snap ? "ON" : "OFF")}";
    public IReadOnlyList<CadCommandDescriptor> Commands => commands.Select(x => x.Descriptor).ToArray();
    public IReadOnlyList<string> Complete(string prefix, int limit = 12) => commands
        .Where(x => x.Descriptor.Name.StartsWith(prefix.Trim(), StringComparison.OrdinalIgnoreCase))
        .Select(x => x.Descriptor.Name).Take(Math.Clamp(limit, 1, 50)).ToArray();

    public async Task<CadCommandResult> ExecuteAsync(string input, ICadCommandContext? context, CancellationToken cancellationToken = default)
        => await ExecuteAsync(input, context, null, cancellationToken);

    public async Task<CadCommandResult> ExecuteAsync(string input, ICadCommandContext? context,
        ICadWorkspaceCommandContext? workspace, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return Cancelled();
        if (input is null || input.Length > 4096) return Refused(new CadMessage("Commands.CommandEmptyOrTooLong", "Command is empty or too long."));
        string[] tokens;
        try { tokens = Tokenize(input); }
        catch (FormatException e) { return Refused(e); }
        if (tokens.Length == 0) return Refused(new CadMessage("Commands.EnterCommand", "Enter a command. Type HELP for a list."));
        if (!lookup.TryGetValue(tokens[0], out var index)) return Refused(new CadMessage("Commands.UnknownCommandTypeHelp", $"Unknown command: {tokens[0]}. Type HELP.", tokens[0]));
        var command = commands[index];
        if (command.Descriptor.Name == "WORKSPACE")
        {
            if (workspace is null) return Refused(new CadMessage("Commands.WorkspaceAuthoringUnavailable", "Workspace authoring is unavailable in this context."));
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var args = tokens[1..];
                var request = args.Length == 1 ? args[0] : "";
                if (request.Equals("LIST", StringComparison.OrdinalIgnoreCase)) request = "{\"action\":\"list\"}";
                else if (request.Equals("CONTRACT", StringComparison.OrdinalIgnoreCase)) request = "{\"action\":\"contract\"}";
                if (!request.StartsWith('{')) return Refused(UsageOf("WORKSPACE LIST | CONTRACT | {action-specific JSON}"));
                return await workspace.ExecuteWorkspaceAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) { return Cancelled(); }
            catch (Exception e) { return Refused(e); }
        }
        if (context is null && command.Descriptor.Name is not ("HELP" or "CLEAR")) return Refused(new CadMessage("Commands.NoActiveDocument", "No active document."));
        try { cancellationToken.ThrowIfCancellationRequested(); context?.ValidateInvocation(); return await command.Run(tokens[1..], context, cancellationToken); }
        catch (OperationCanceledException) { return Cancelled(); }
        catch (Exception e) { return Refused(e); }
    }

    public static string[] Tokenize(string input)
    {
        // Author JSON is one argument. Preserve quotes, spaces and nested fields.
        var trimmed=input.TrimStart();var boundary=trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        if(boundary>0&&(trimmed[..boundary].Equals("MATERIAL",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("DATUM",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("MODEL",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("DRAWING",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("FILE",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("WORKSPACE",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("WS",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("SKETCH_CONTACT",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("SKETCH_CURVATURE",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("SKETCH_RELATION",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("SKETCH_FINITE_CONTACT",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("SKETCH_OFFSET",StringComparison.OrdinalIgnoreCase)||trimmed[..boundary].Equals("SKETCH_REGION_SOURCES",StringComparison.OrdinalIgnoreCase))&&
            trimmed[(boundary+1)..].TrimStart().StartsWith('{'))return [trimmed[..boundary],trimmed[(boundary+1)..].Trim()];
        var result = new List<string>(); var current = new StringBuilder(); bool quoted = false;
        foreach (char ch in input)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
            }
            else current.Append(ch);
        }
        if (quoted) throw new CadMessage("Commands.MissingClosingQuote", "Missing closing quote.").On(new FormatException("Missing closing quote."));
        if (current.Length > 0) result.Add(current.ToString());
        return result.ToArray();
    }

    private static bool TryPrimitive(string[] args, int dimensions, out string name, out double[] values, int zeroAllowed = 0)
    {
        // Dimensions occupy values[0..dimensions); the optional x y z position follows at max(3, dimensions).
        int at = Math.Max(3, dimensions);
        name = args.Length > 0 ? args[0] : ""; values = new double[at + 3];
        if (string.IsNullOrWhiteSpace(name) ||
            args.Length != dimensions + 1 && args.Length != dimensions + 4) return false;
        for (int i = 0; i < dimensions; i++)
        {
            if (!double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i])) return false;
        }
        if (args.Length == dimensions + 4)
            for (int i = 0; i < 3; i++)
                if (!double.TryParse(args[dimensions + 1 + i], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out values[at + i]) || !double.IsFinite(values[at + i])) return false;
        for (int i = 0; i < dimensions; i++)
        {
            bool zeroOk = (zeroAllowed & (1 << i)) != 0;
            if (values[i] > 1_000_000 || values[i] < 0 || values[i] == 0 && !zeroOk) return false;
        }
        return true;
    }

    private void Register(string name, string aliases, string syntax, string description,
        Func<string[], ICadCommandContext?, Task<CadCommandResult>> run) =>
        Register(name, aliases, syntax, description, (args, context, _) => run(args, context));

    private void Register(string name, string aliases, string syntax, string description,
        Func<string[], ICadCommandContext?, CancellationToken, Task<CadCommandResult>> run)
    {
        int index = commands.Count; var descriptor = new CadCommandDescriptor(name, aliases, syntax, description);
        foreach (var key in new[] { name }.Concat(aliases.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
        {
            if (!lookup.TryAdd(key, index)) throw new InvalidOperationException($"Duplicate command alias: {key}");
        }
        commands.Add((descriptor, run));
    }

    private void RegisterList(string name, string aliases, string description,
        Func<ICadCommandContext, IReadOnlyList<string>> read) =>
        Register(name, aliases, name, description, (args, context) =>
            args.Length != 0 ? Refuse(UsageOf(name)) : Done(true,
                string.Join(Environment.NewLine, read(context!)) is { Length: > 0 } lines ? lines : $"No {name.ToLowerInvariant()}."));

    private static string Describe(CadCommandDescriptor command) => $"{command.Syntax} — {command.Description}";
    private static Task<CadCommandResult> Done(bool success, string message) => Task.FromResult(new CadCommandResult(success, message));
    internal static CadCommandResult Refused(CadMessage message) => new(false, message.Text) { Refusal = message };
    private static Task<CadCommandResult> Refuse(CadMessage message) => Task.FromResult(Refused(message));
    /// <summary>A refused command with the English text of the exception and its message, when it carries one.</summary>
    private static CadCommandResult Refused(Exception error) => new(false, error.Message) { Refusal = error.Data[CadMessage.DataKey] as CadMessage };
    private static CadCommandResult Cancelled() => new(false, "Command cancelled.", IsCancelled: true) { Refusal = new CadMessage("Commands.CommandCancelled", "Command cancelled.") };
    private static CadMessage UsageOf(string syntax) => new("Commands.Usage", "Usage: " + syntax, syntax);
    private static ArgumentException UsageError(string syntax) => UsageOf(syntax).On(new ArgumentException("Usage: " + syntax));
}
