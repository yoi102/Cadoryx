using OCCT;
using Cadoryx.NativeOcct.Exchange;

namespace Cadoryx.NativeOcct.Xde;

internal static class XdeTreeCopy
{
    private const int ItemLimit = 1000000;

    internal static string Entry(TDF_Label label)
    {
        using var text = new TCollection_AsciiString();
        TDF_Tool.Entry(label, text);
        return text.ToCString()!;
    }

    private static List<TDF_Label> DocumentLabels(Handle_TDocStd_Document document)
    {
        using var data = document.GetData();
        var result = new List<TDF_Label>();
        var root = data.Root();
        try { result.Add(root); }
        catch { root?.Dispose(); throw; }
        try
        {
            using var children = new TDF_ChildIterator(root, true);
            while (children.More())
            {
                if (result.Count >= ItemLimit) throw new GeometryInspectionException("Exact XDE document label budget exceeded.");
                var label = children.Value();
                try { result.Add(label); }
                catch { label?.Dispose(); throw; }
                children.Next();
            }
            return result;
        }
        catch { foreach (var label in result) label?.Dispose(); throw; }
    }

    internal static string[] AttributeSignature(Handle_TDocStd_Document document)
    {
        var labels = DocumentLabels(document);
        var result = new List<string>();
        using var ownerId = Handle_TDocStd_Owner.GetID();
        try
        {
            foreach (var label in labels)
            {
                using var attributes = new TDF_AttributeIterator(label);
                while (attributes.More())
                {
                    using var attribute = attributes.Value();
                    using var id = attribute.ID();
                    if (!id.IsSame(ownerId))
                    {
                        if (result.Count >= ItemLimit) throw new GeometryInspectionException("Exact XDE document attribute budget exceeded.");
                        using var type = attribute.DynamicType();
                        result.Add(Entry(label) + " " + id.ShallowDump() + " " + type.Name());
                    }
                    attributes.Next();
                }
            }
            result.Sort(StringComparer.Ordinal);
            return result.ToArray();
        }
        finally { foreach (var label in labels) label?.Dispose(); }
    }

    internal static string[] TreeLinkSignature(Handle_TDocStd_Document document)
    {
        using var data = document.GetData();
        var labels = DocumentLabels(document);
        var result = new List<string>();
        try
        {
            foreach (var label in labels)
            {
                using var attributes = new TDF_AttributeIterator(label);
                while (attributes.More())
                {
                    using var attribute = attributes.Value();
                    // Attribute proxies must be released while their document is alive: a finalizer
                    // releasing the last reference after Close runs ~Handle_TNaming_NamedShape/Clear on a
                    // detached attribute and throws out of a destructor.
                    using var node = Handle_TDataStd_TreeNode.DownCast(attribute);
                    if (!node.IsNull())
                    {
                        using var id = node.ID();
                        using var father = node.Father();
                        using var first = node.First();
                        using var next = node.Next();
                        using var previous = node.Previous();
                        result.Add(Entry(label) + " " + id.ShallowDump() + Link(father, data) +
                            Link(first, data) + Link(next, data) + Link(previous, data));
                    }
                    attributes.Next();
                }
            }
            result.Sort(StringComparer.Ordinal);
            return result.ToArray();
        }
        finally { foreach (var label in labels) label?.Dispose(); }
    }

    private static string Link(Handle_TDataStd_TreeNode link, Handle_TDF_Data data)
    {
        if (link.IsNull()) return " -";
        using var label = link.Label();
        if (label.IsNull()) throw new GeometryInspectionException("Exact XDE tree node has an unattached link.");
        using var owner = label.Data();
        if (!owner.IsSameHandle(data)) throw new GeometryInspectionException("Exact XDE tree node has an external link.");
        using var id = link.ID();
        return " " + Entry(label) + ":" + id.ShallowDump();
    }

    internal static IReadOnlyList<TopoDS_Shape> DocumentNamedShapes(Handle_TDocStd_Document document)
    {
        var labels = DocumentLabels(document);
        var result = new List<TopoDS_Shape>();
        using var shapes = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var id = Handle_TNaming_NamedShape.GetID();
        try
        {
            foreach (var label in labels)
            {
                var attribute = new Handle_TDF_Attribute();
                bool found = label.FindAttribute(id, attribute);
                using var held = attribute;
                if (!found) continue;
                using var named = Handle_TNaming_NamedShape.DownCast(attribute);
                var shape = TNaming_Tool.GetShape(named);
                try
                {
                    if (shape.IsNull() || shapes.Contains(shape)) { shape?.Dispose(); continue; }
                    shapes.Add(shape);
                    result.Add(shape);
                }
                catch { shape?.Dispose(); throw; }
            }
            return result;
        }
        catch { foreach (var shape in result) shape?.Dispose(); throw; }
        finally { foreach (var label in labels) label?.Dispose(); }
    }

    internal static TopoDS_Compound DocumentGeometry(Handle_TDocStd_Document document)
    {
        var shapes = DocumentNamedShapes(document);
        var compound = new TopoDS_Compound();
        try
        {
            using var builder = new BRep_Builder();
            builder.MakeCompound(compound);
            foreach (var shape in shapes) builder.Add(compound, shape);
            return compound;
        }
        catch { compound?.Dispose(); throw; }
        finally { foreach (var shape in shapes) shape?.Dispose(); }
    }

    internal static bool GeometryHasOffsets(TopoDS_Shape shape)
    {
        using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        if (edges.Extent() > 100000) throw new GeometryInspectionException("Exact XDE offset edge budget exceeded.");
        for (int index = 1; index <= edges.Extent(); index++)
        {
            using var member = edges.FindKey(index);
            using var edge = TopoDSFunctions.Edge(member);
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(edge, ref first, ref last);
            if (!curve.IsNull() && ExactStepOffsets.HasOffset(curve)) return true;
        }
        return false;
    }

    internal static Handle_TDocStd_Document RelocateFullTree(Handle_TDocStd_Document source,
        Handle_TDocStd_Application application)
    {
        if (source.ToReferencesNumber() != 0)
            throw new GeometryInspectionException("Exact XDE private export has external document references.");
        var labels = DocumentLabels(source);
        using var data = Handle_TDF_DataSet.Create();
        using var ownerId = Handle_TDocStd_Owner.GetID();
        try
        {
            string[] signature = AttributeSignature(source), links = TreeLinkSignature(source);
            foreach (var label in labels)
            {
                data.AddLabel(label);
                using var attributes = new TDF_AttributeIterator(label);
                while (attributes.More())
                {
                    using var attribute = attributes.Value();
                    using var id = attribute.ID();
                    if (!id.IsSame(ownerId)) data.AddAttribute(attribute);
                    attributes.Next();
                }
            }
            data.AddRoot(labels[0]);
            RequireInternalReferences(data);
            var copy = new Handle_TDocStd_Document();
            try
            {
                using var format = new TCollection_ExtendedString("BinXCAF", true);
                application.NewDocument(format, copy);
                if (copy.IsNull()) throw new GeometryInspectionException("Exact XDE private tree creation failed.");
                using var relocation = Handle_TDF_RelocationTable.Create(false);
                relocation.AfterRelocate(true);
                using var targetData = copy.GetData();
                using var targetRoot = targetData.Root();
                relocation.SetRelocation(labels[0], targetRoot);
                TDF_CopyTool.Copy(data, relocation);
                if (!AttributeSignature(copy).SequenceEqual(signature))
                    throw new GeometryInspectionException("Exact XDE full attribute relocation lost a label/type/ID.");
                if (!TreeLinkSignature(copy).SequenceEqual(links))
                    throw new GeometryInspectionException("Exact XDE full relocation changed a tree link.");
                return copy;
            }
            catch
            {
                try { if (!copy.IsNull()) application.Close(copy); }
                finally { copy?.Dispose(); }
                throw;
            }
        }
        finally { foreach (var label in labels) label?.Dispose(); }
    }

    private static void RequireInternalReferences(Handle_TDF_DataSet data)
    {
        using var attributes = data.Attributes();
        using var keys = attributes.KeysSnapshot();
        for (int index = 1; index <= keys.Length(); index++)
        {
            using var attribute = keys.Value(index);
            using var references = Handle_TDF_DataSet.Create();
            attribute.References(references);
            using var labels = references.Labels();
            using var labelKeys = labels.KeysSnapshot();
            for (int labelIndex = 1; labelIndex <= labelKeys.Length(); labelIndex++)
            {
                using var label = labelKeys.Value(labelIndex);
                if (!data.ContainsLabel(label))
                    throw new GeometryInspectionException("Exact XDE private export has an external attribute label reference.");
            }
            using var referencedAttributes = references.Attributes();
            using var attributeKeys = referencedAttributes.KeysSnapshot();
            for (int attributeIndex = 1; attributeIndex <= attributeKeys.Length(); attributeIndex++)
            {
                using var referenced = attributeKeys.Value(attributeIndex);
                if (!data.ContainsAttribute(referenced))
                    throw new GeometryInspectionException("Exact XDE private export has an external attribute reference.");
            }
        }
    }

    internal static void RestoreOmittedLabelsAndCaches(Handle_TDocStd_Document source, Handle_TDocStd_Document isolated)
    {
        var labels = DocumentLabels(source);
        using var data = isolated.GetData();
        using var cacheId = Handle_XCAFDoc_ShapeMapTool.GetID();
        try
        {
            foreach (var label in labels)
            {
                using var target = new TDF_Label();
                TDF_Tool.Label(data, Entry(label), target, true);
                var attribute = new Handle_TDF_Attribute();
                bool found = label.FindAttribute(cacheId, attribute);
                attribute?.Dispose();
                if (!found) continue;
                using var shape = Handle_XCAFDoc_ShapeTool.GetShape(target);
                if (shape.IsNull()) throw new GeometryInspectionException("Exact XDE shape-map cache label has no reloaded shape.");
                using var cache = Handle_XCAFDoc_ShapeMapTool.Set(target);
                cache.SetShape(shape);
            }
        }
        finally { foreach (var label in labels) label?.Dispose(); }
    }

    internal static void RequireMatchingAttributes(Handle_TDocStd_Document source, Handle_TDocStd_Document isolated)
    {
        string[] expected = AttributeSignature(source), actual = AttributeSignature(isolated);
        if (!actual.SequenceEqual(expected))
        {
            string message = "Exact XDE binary driver attribute mismatch.";
            foreach (string missing in expected.Except(actual, StringComparer.Ordinal)) message += " Missing[" + missing + "]";
            foreach (string extra in actual.Except(expected, StringComparer.Ordinal)) message += " Extra[" + extra + "]";
            throw new GeometryInspectionException(message);
        }
        if (!TreeLinkSignature(isolated).SequenceEqual(TreeLinkSignature(source)))
            throw new GeometryInspectionException("Exact XDE binary reload changed a tree link.");
    }

    internal static void RequireIndependentGeometry(IReadOnlyList<TopoDS_Shape> authorGeometry, TopoDS_Shape privateGeometry)
    {
        using var identity = new TopLoc_Location();
        using var authorMembers = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        foreach (var shape in authorGeometry) TopExp.MapShapes(shape, authorMembers);
        using var authorTShapes = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        for (int index = 1; index <= authorMembers.Extent(); index++)
        {
            using var member = authorMembers.FindKey(index);
            using var unlocated = member.Located(identity, false);
            authorTShapes.Add(unlocated);
        }
        using var privateMembers = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(privateGeometry, privateMembers);
        for (int index = 1; index <= privateMembers.Extent(); index++)
        {
            using var member = privateMembers.FindKey(index);
            using var unlocated = member.Located(identity, false);
            if (authorTShapes.Contains(unlocated))
                throw new GeometryInspectionException("Exact XDE binary clone still shares author TShape geometry.");
        }
    }
}
