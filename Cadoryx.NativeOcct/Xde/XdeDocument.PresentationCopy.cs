using OCCT;

namespace Cadoryx.NativeOcct.Xde;

public sealed partial class XdeDocument
{
    /// <summary>Copies direct presentation into an unassigned destination in its current transaction.</summary>
    public void CopyPresentationMetadata(XdeLabel source, XdeLabel destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        EnsureOwns(destination);
        RequireCommand();
        using var from = source.Document.Resolve(source.Entry);
        using var to = Resolve(destination.Entry);
        if (from.IsEqual(to)) throw new ArgumentException("Presentation metadata requires distinct labels.");
        var colors = destination.GetPresentationColors();
        using var materialId = XCAFDoc.MaterialRefGUID();
        using var main = document.Main();
        using var materials = Handle_XCAFDoc_DocumentTool.MaterialTool(main);
        using var visual = Handle_XCAFDoc_VisMaterialTool.GetShapeMaterial(to);
        if (colors.General.HasValue || colors.Surface.HasValue || colors.Curve.HasValue || !colors.IsVisible ||
            destination.Layers.Count > 0 || materials.IsMaterial(to) || to.IsAttribute(materialId) || !visual.IsNull())
            throw new ArgumentException("Destination label already has presentation assignments.", nameof(destination));
        CopyDirectPresentation(source, destination, new(StringComparer.Ordinal));
    }

    // These are the presentation-only branches of XCAFDoc_Editor::CloneMetaData.
    // Keep full native Common/PBR values, textures and face culling when cloning materials.
    private void CopyDirectPresentation(XdeLabel source, XdeLabel destination,
        Dictionary<string, XdeLabel> visualMaterials)
    {
        var colors = source.GetPresentationColors();
        if (colors.General is { } general) destination.SetPresentationColor(XdeColorChannel.General, general);
        if (colors.Surface is { } surface) destination.SetPresentationColor(XdeColorChannel.Surface, surface);
        if (colors.Curve is { } curve) destination.SetPresentationColor(XdeColorChannel.Curve, curve);
        destination.IsVisible = colors.IsVisible;
        foreach (string layer in source.Layers) destination.AddLayer(layer);
        if (source.Material is { Name.Length: > 0 } material) destination.Material = material;
        using var from = source.Document.Resolve(source.Entry);
        using var sourceMaterialLabel = new TDF_Label();
        if (!Handle_XCAFDoc_VisMaterialTool.GetShapeMaterial(from, sourceMaterialLabel)) return;
        string sourceEntry = source.Document.Bind(sourceMaterialLabel).Entry;
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.VisMaterialTool(main);
        if (!visualMaterials.TryGetValue(sourceEntry, out var copyLabel))
        {
            using var original = Handle_XCAFDoc_VisMaterialTool.GetMaterial(sourceMaterialLabel);
            using var copy = Handle_XCAFDoc_VisMaterial.Create();
            using var common = original.CommonMaterial();
            using var pbr = original.PbrMaterial();
            copy.SetCommonMaterial(common);
            copy.SetPbrMaterial(pbr);
            copy.SetAlphaMode(original.AlphaMode(), original.AlphaCutOff());
            copy.SetFaceCulling(original.FaceCulling());
            using var name = new TCollection_ExtendedString(GetName(sourceMaterialLabel) ?? string.Empty, true);
            using var asciiName = new TCollection_AsciiString(name);
            using var added = tool.AddMaterial(copy, asciiName);
            copyLabel = Bind(added);
            visualMaterials.Add(sourceEntry, copyLabel);
        }
        using var target = Resolve(destination.Entry);
        using var materialLabel = Resolve(copyLabel.Entry);
        tool.SetShapeMaterial(target, materialLabel);
    }

    /// <summary>Copies a simple definition through the native transform history, preserving direct presentation.</summary>
    public XdeLabel CopyTransformedDefinition(XdeLabel source, gp_Trsf transform, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        RequireCommand();
        if (name is not null) ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var sourceLabel = source.Document.Resolve(source.Entry);
        if (!Handle_XCAFDoc_ShapeTool.IsSimpleShape(sourceLabel) || Handle_XCAFDoc_ShapeTool.IsReference(sourceLabel))
            throw new ArgumentException("Transformed copy requires a simple reusable definition.", nameof(source));
        if (Math.Abs(Math.Abs(transform.ScaleFactor()) - 1) > 1e-12)
            throw new ArgumentException("Transformed copy requires a rigid placement or an exact reflection.", nameof(transform));
        using var original = source.Shape;
        using var placement = original.Location();
        using var inverse = placement.Inverted();
        using var local = original.Moved(inverse);
        using var placementTransform = placement.Transformation();
        using var effective = transform.Multiplied(placementTransform);
        using var operation = new BRepBuilderAPI_Transform(local, effective, true, false);
        if (!operation.IsDone()) throw new GeometryInspectionException("Exact definition transformation failed.");
        using var result = operation.Shape();
        using var resultShapes = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var used = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(result, resultShapes);
        using var subshapes = new NCollection_Sequence_TDF_Label();
        Handle_XCAFDoc_ShapeTool.GetSubShapes(sourceLabel, subshapes);
        var mappings = new List<(XdeLabel Label, TopoDS_Shape Shape)>();
        try
        {
            for (int index = 1; index <= subshapes.Length(); index++)
            {
                using var label = subshapes.Value(index);
                using var shape = Handle_XCAFDoc_ShapeTool.GetShape(label);
                using var before = shape.Moved(inverse);
                var after = operation.ModifiedShape(before);
                try
                {
                    if (after.IsNull() || before.ShapeType() != after.ShapeType() ||
                        !resultShapes.Contains(after) || used.Contains(after))
                        throw new GeometryInspectionException("The transformation has no unique metadata correspondence.");
                    used.Add(after);
                    mappings.Add((source.Document.Bind(label), after));
                }
                catch { after?.Dispose(); throw; }
            }
            using var tool = ShapeTool();
            using var labelCopy = tool.NewShape();
            tool.SetShape(labelCopy, result);
            RequireLabel(labelCopy);
            if (labelCopy.IsEqual(sourceLabel)) throw new GeometryInspectionException("XDE reused the source definition.");
            XdeLabel copy = Bind(labelCopy);
            var materials = new Dictionary<string, XdeLabel>(StringComparer.Ordinal);
            CopyDirectPresentation(source, copy, materials);
            if (source.Name is { } sourceName) copy.Name = sourceName;
            foreach (var mapping in mappings)
            {
                using var target = tool.AddSubShape(labelCopy, mapping.Shape);
                RequireLabel(target);
                XdeLabel child = Bind(target);
                CopyDirectPresentation(mapping.Label, child, materials);
                if (mapping.Label.Name is { } childName) child.Name = childName;
            }
            tool.UpdateAssemblies();
            if (name is not null) copy.Name = name;
            return copy;
        }
        finally { foreach (var mapping in mappings) mapping.Shape.Dispose(); }
    }
}
