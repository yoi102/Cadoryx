using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Xde;

/// <summary>Owns a private OCAF application and document. Labels resolve through this owner.</summary>
public sealed partial class XdeDocument : IDisposable
{
    private readonly Handle_TDocStd_Application application;
    private readonly Handle_TDocStd_Document document;
    private bool disposed;

    private XdeDocument(Handle_TDocStd_Application application, Handle_TDocStd_Document document)
    {
        this.application = application;
        this.document = document;
    }

    // Do not close the OCAF document from a finalizer: SWIG handles finalize in arbitrary order on the GC thread without OCCT synchronization.

    public bool HasOpenTransaction { get { ThrowIfDisposed(); return document.HasOpenCommand(); } }
    public bool IsChanged { get { ThrowIfDisposed(); return document.IsChanged(); } }
    public int UndoLimit
    {
        get
        {
            ThrowIfDisposed();
            int limit = document.GetUndoLimit();
            return limit == int.MaxValue ? -1 : limit;
        }
        set
        {
            RequireClosedCommand();
            if (value < -1) throw new ArgumentOutOfRangeException(nameof(value));
            document.SetUndoLimit(value == -1 ? int.MaxValue : value);
        }
    }

    public XdeTransaction BeginTransaction() => BeginCommand(null);

    public XdeTransaction BeginTransaction(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return BeginCommand(name);
    }

    private XdeTransaction BeginCommand(string? name)
    {
        ThrowIfDisposed();
        if (document.HasOpenCommand()) throw new ArgumentException("An OCAF command is already open.");
        document.NewCommand();
        return new(this, name);
    }

    internal bool CommitTransaction(string? name)
    {
        RequireCommand();
        bool changed = document.CommitCommand();
        if (changed && !string.IsNullOrEmpty(name))
        {
            using var undos = document.GetUndos();
            if (!undos.IsEmpty())
            {
                using var delta = undos.First();
                using var text = new TCollection_ExtendedString(name, true);
                delta.SetName(text);
            }
        }
        return changed;
    }

    internal void AbortTransaction()
    {
        RequireCommand();
        document.AbortCommand();
    }

    public bool Undo() { RequireClosedCommand(); return document.Undo(); }
    public bool Redo() { RequireClosedCommand(); return document.Redo(); }
    public void ClearUndoHistory() { RequireClosedCommand(); document.ClearUndos(); }
    public void ClearRedoHistory() { RequireClosedCommand(); document.ClearRedos(); }
    public void MarkSaved() { RequireClosedCommand(); document.SetSaved(); }

    public XdeLabel AddShape(TopoDS_Shape shape, string name)
    {
        NativeTopology.RequireShape(shape);
        ArgumentNullException.ThrowIfNull(name);
        RequireCommand();
        using var tool = ShapeTool();
        using var label = tool.AddShape(shape, false, false);
        RequireLabel(label);
        SetName(label, name);
        return Bind(label);
    }

    public XdeLabel AddPart(TopoDS_Shape shape, XdePartMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.Name);
        XdeLabel part = AddShape(shape, metadata.Name);
        if (metadata.Color is { } color) part.Color = color;
        if (metadata.Layers is { } layers)
        {
            for (int index = 0; index < layers.Count; index++)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(layers[index]);
                if (index == 0) part.SetLayer(layers[index]);
                else part.AddLayer(layers[index]);
            }
        }
        if (metadata.Material is { } material) part.Material = material;
        return part;
    }

    public XdeLabel AddAssembly(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        RequireCommand();
        using var tool = ShapeTool();
        using var label = tool.NewShape();
        RequireLabel(label);
        SetName(label, name);
        return Bind(label);
    }

    public XdeLabel AddComponent(XdeLabel assembly, XdeLabel part, TopLoc_Location location)
    {
        EnsureOwns(assembly);
        EnsureOwns(part);
        ArgumentNullException.ThrowIfNull(location);
        RequireCommand();
        using var parent = Resolve(assembly.Entry);
        using var definition = Resolve(part.Entry);
        using var tool = ShapeTool();
        using var component = tool.AddComponent(parent, definition, location);
        RequireLabel(component);
        tool.UpdateAssemblies();
        return Bind(component);
    }

    public XdeLabel[] GetFreeShapes()
    {
        using var tool = ShapeTool();
        using var labels = new NCollection_Sequence_TDF_Label();
        tool.GetFreeShapes(labels);
        return Bind(labels);
    }

    public XdeLabel GetLabel(string entry)
    {
        using var label = Resolve(entry);
        return new(this, entry);
    }

    internal TDF_Label Resolve(string entry)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(entry);
        using var data = document.GetData();
        var label = new TDF_Label();
        try
        {
            TDF_Tool.Label(data, entry, label, false);
            if (label.IsNull()) throw new ArgumentException("The document label does not exist.", nameof(entry));
            return label;
        }
        catch { label?.Dispose(); throw; }
    }

    internal XdeLabel Bind(TDF_Label label)
    {
        RequireLabel(label);
        using var entry = new TCollection_AsciiString();
        TDF_Tool.Entry(label, entry);
        return new(this, entry.ToCString()!);
    }

    private XdeLabel[] Bind(NCollection_Sequence_TDF_Label labels)
    {
        var result = new XdeLabel[labels.Length()];
        for (int index = 0; index < result.Length; index++)
        {
            using var label = labels.Value(index + 1);
            result[index] = Bind(label);
        }
        return result;
    }

    internal Handle_XCAFDoc_ShapeTool ShapeTool()
    {
        ThrowIfDisposed();
        using var main = document.Main();
        return Handle_XCAFDoc_DocumentTool.ShapeTool(main);
    }

    internal TopoDS_Shape GetShape(string entry)
    {
        using var label = Resolve(entry);
        var shape = Handle_XCAFDoc_ShapeTool.GetShape(label);
        try { NativeTopology.RequireShape(shape); return shape; }
        catch { shape?.Dispose(); throw; }
    }

    internal bool IsAssembly(string entry)
    {
        using var label = Resolve(entry);
        return Handle_XCAFDoc_ShapeTool.IsAssembly(label);
    }

    internal XdeLabel[] GetComponents(string entry)
    {
        using var label = Resolve(entry);
        using var components = new NCollection_Sequence_TDF_Label();
        Handle_XCAFDoc_ShapeTool.GetComponents(label, components, false);
        return Bind(components);
    }

    internal XdeLabel GetReferredLabel(string entry)
    {
        using var label = Resolve(entry);
        using var definition = new TDF_Label();
        if (!Handle_XCAFDoc_ShapeTool.GetReferredShape(label, definition))
            throw new GeometryInspectionException("The label is not an XDE reference.");
        return Bind(definition);
    }

    internal TopLoc_Location GetLocation(string entry)
    {
        using var label = Resolve(entry);
        return Handle_XCAFDoc_ShapeTool.GetLocation(label);
    }

    internal string? GetName(string entry)
    {
        using var label = Resolve(entry);
        return GetName(label);
    }

    private static string? GetName(TDF_Label label)
    {
        using var id = Handle_TDataStd_Name.GetID();
        var attribute = new Handle_TDF_Attribute();
        bool present = label.FindAttribute(id, attribute);
        using var held = attribute;
        if (!present) return null;
        using var name = Handle_TDataStd_Name.DownCast(attribute);
        using var text = name.Get();
        return text.ToExtString();
    }

    internal void SetName(string entry, string? name)
    {
        RequireCommand();
        using var label = Resolve(entry);
        if (name is null)
        {
            using var id = Handle_TDataStd_Name.GetID();
            label.ForgetAttribute(id);
        }
        else SetName(label, name);
    }

    private static void SetName(TDF_Label label, string name)
    {
        using var text = new TCollection_ExtendedString(name, true);
        using var attribute = Handle_TDataStd_Name.Set(label, text);
    }

    internal void EnsureOwns(XdeLabel label)
    {
        ArgumentNullException.ThrowIfNull(label);
        ThrowIfDisposed();
        if (!ReferenceEquals(label.Document, this))
            throw new ArgumentException("The XDE label belongs to another document.", nameof(label));
    }

    internal void RequireCommand()
    {
        ThrowIfDisposed();
        if (!document.HasOpenCommand()) throw new ArgumentException("An open OCAF command is required.");
    }

    private void RequireClosedCommand()
    {
        ThrowIfDisposed();
        if (document.HasOpenCommand()) throw new ArgumentException("Close the OCAF command before this operation.");
    }

    private static void RequireLabel(TDF_Label label)
    {
        if (label.IsNull()) throw new GeometryInspectionException("OCCT returned a null XDE label.");
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { application.Close(document); }
        finally
        {
            try { document?.Dispose(); }
            finally { application?.Dispose(); GC.SuppressFinalize(this); }
        }
    }
}
