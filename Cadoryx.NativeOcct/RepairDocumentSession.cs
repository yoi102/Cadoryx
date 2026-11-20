using OCCT;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;

namespace Cadoryx.NativeOcct;

/// <summary>Snapshot-bound access to simple-definition subshape metadata.</summary>
public sealed class RepairDocumentSession : IDisposable
{
    private readonly XdeDocument document;
    private readonly XdeLabel definition;
    private readonly string originalFingerprint;
    private bool disposed;
    public TopologySnapshot Source { get; }
    public string DefinitionEntry => definition.Entry;

    public RepairDocumentSession(XdeDocument document, XdeLabel definition, string unit = "mm", long revision = 0,
        TopologyInspectionOptions? inspection = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.EnsureOwns(definition);
        if (definition.IsAssembly) throw new ArgumentException("Subshape metadata requires a simple definition.", nameof(definition));
        this.document = document;
        this.definition = definition;
        using var shape = definition.Shape;
        originalFingerprint = TopologySnapshot.ComputeFingerprint(shape);
        Source = TopologySnapshot.Create(shape, unit, revision, inspection);
    }

    public XdeLabel GetOrCreateSubshapeLabel(TopologySelection selection)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Source.Validate(selection);
        document.RequireCommand();
        using var shape = definition.Shape;
        if (TopologySnapshot.ComputeFingerprint(shape) != originalFingerprint)
            throw new InvalidOperationException("The shared definition changed after the metadata snapshot.");
        using var label = document.Resolve(definition.Entry);
        if (!Handle_XCAFDoc_ShapeTool.IsSimpleShape(label))
            throw new ArgumentException("Subshape metadata requires a simple definition.");
        using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, members);
        if (selection.Index <= 0 || selection.Index >= members.Extent())
            throw new ArgumentOutOfRangeException(nameof(selection));
        using var member = members.FindKey(selection.Index + 1);
        using var tool = document.ShapeTool();
        using var child = tool.AddSubShape(label, member);
        if (child.IsNull()) throw new GeometryInspectionException("XDE rejected the subshape metadata label.");
        return document.Bind(child);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Source.Dispose();
    }
}
