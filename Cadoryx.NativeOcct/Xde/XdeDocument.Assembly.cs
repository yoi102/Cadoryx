using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Xde;

public sealed partial class XdeDocument
{
    internal IReadOnlyList<XdeOccurrence> GetOccurrences(string entry, bool recursive)
    {
        XdeLabel root = GetLabel(entry);
        if (!root.IsAssembly) return [];
        var results = new List<XdeOccurrence>();
        var activeAssemblies = new HashSet<string>(StringComparer.Ordinal) { root.Entry };
        try
        {
            using var identity = new TopLoc_Location();
            Walk(root, identity, []);
            return results;
        }
        catch
        {
            foreach (var occurrence in results) occurrence?.Dispose();
            throw;
        }

        void Walk(XdeLabel assembly, TopLoc_Location parentLocation, IReadOnlyList<string> parentPath)
        {
            foreach (var label in assembly.GetComponents())
            {
                using var localLocation = label.Location;
                var worldLocation = parentLocation.Multiplied(localLocation);
                XdeLabel referred;
                string[] path = [.. parentPath, label.Entry];
                try
                {
                    referred = label.ReferredShape;
                    results.Add(new(label, referred, path, worldLocation));
                }
                catch { worldLocation?.Dispose(); throw; }
                if (!recursive || !referred.IsAssembly) continue;
                if (!activeAssemblies.Add(referred.Entry))
                    throw new InvalidOperationException("The XDE assembly graph contains a component cycle.");
                try { Walk(referred, worldLocation, path); }
                finally { activeAssemblies.Remove(referred.Entry); }
            }
        }
    }

    public void UpdateDefinitionShape(XdeLabel definition, TopoDS_Shape shape)
    {
        EnsureOwns(definition);
        NativeTopology.RequireShape(shape);
        RequireCommand();
        using var label = Resolve(definition.Entry);
        if (Handle_XCAFDoc_ShapeTool.IsReference(label))
            throw new ArgumentException("A component occurrence cannot own a replacement definition shape.", nameof(definition));
        using var tool = ShapeTool();
        tool.SetShape(label, shape);
        tool.UpdateAssemblies();
    }

    public XdeLabel RelocateOccurrence(XdeLabel occurrence, TopLoc_Location location)
    {
        EnsureOwns(occurrence);
        ArgumentNullException.ThrowIfNull(location);
        RequireCommand();
        using var label = Resolve(occurrence.Entry);
        using var result = new TDF_Label();
        using var tool = ShapeTool();
        if (!tool.SetLocation(label, location, result) || result.IsNull())
            throw new ArgumentException("The XDE label location could not be changed.", nameof(occurrence));
        tool.UpdateAssemblies();
        return Bind(result);
    }

    public void RemoveOccurrence(XdeLabel occurrence)
    {
        EnsureOwns(occurrence);
        RequireCommand();
        using var label = Resolve(occurrence.Entry);
        if (!Handle_XCAFDoc_ShapeTool.IsComponent(label))
            throw new ArgumentException("The XDE label is not a component occurrence.", nameof(occurrence));
        using var tool = ShapeTool();
        tool.RemoveComponent(label);
        tool.UpdateAssemblies();
    }

    internal string? GetComment(string entry)
    {
        using var label = Resolve(entry);
        using var id = Handle_TDataStd_Comment.GetID();
        var found = new Handle_TDF_Attribute();
        bool present = label.FindAttribute(id, found);
        using var held = found;
        if (!present) return null;
        using var comment = Handle_TDataStd_Comment.DownCast(found);
        using var text = comment.Get();
        return text.ToExtString();
    }

    internal void SetComment(string entry, string? value)
    {
        RequireCommand();
        using var label = Resolve(entry);
        if (value is null)
        {
            using var id = Handle_TDataStd_Comment.GetID();
            label.ForgetAttribute(id);
        }
        else
        {
            using var text = new TCollection_ExtendedString(value, true);
            using var comment = Handle_TDataStd_Comment.Set(label, text);
        }
    }
}
