using OCCT;

namespace Cadoryx.NativeOcct.Xde;

public enum XdeColorChannel { General, Surface, Curve }
public sealed record XdePresentationColors(XdeColor? General, XdeColor? Surface, XdeColor? Curve, bool IsVisible);

public sealed partial class XdeDocument
{
    internal XdePresentationColors GetPresentationColors(string entry)
    {
        using var label = Resolve(entry);
        using var color = new Quantity_ColorRGBA();
        XdeColor? Read(XCAFDoc_ColorType channel) =>
            Handle_XCAFDoc_ColorTool.GetColor(label, channel, color) ? CopyColor(color) : null;
        return new(Read(XCAFDoc_ColorType.XCAFDoc_ColorGen), Read(XCAFDoc_ColorType.XCAFDoc_ColorSurf),
            Read(XCAFDoc_ColorType.XCAFDoc_ColorCurv), Handle_XCAFDoc_ColorTool.IsVisible(label));
    }

    internal void SetColor(string entry, XdeColorChannel channel, XdeColor? value)
    {
        if (!Enum.IsDefined(channel)) throw new ArgumentOutOfRangeException(nameof(channel));
        value?.Validate();
        RequireCommand();
        using var label = Resolve(entry);
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.ColorTool(main);
        var kind = (XCAFDoc_ColorType)(int)channel;
        if (value is { } color)
        {
            using var native = NativeColor(color);
            tool.SetColor(label, native, kind);
        }
        else tool.UnSetColor(label, kind);
    }

    internal void SetVisibility(string entry, bool visible)
    {
        RequireCommand();
        using var label = Resolve(entry);
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.ColorTool(main);
        tool.SetVisibility(label, visible);
    }

    internal string[] GetLayers(string entry)
    {
        using var label = Resolve(entry);
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.LayerTool(main);
        using var layers = tool.GetLayers(label);
        if (layers.IsNull()) return [];
        var result = new string[layers.Length()];
        for (int index = 0; index < result.Length; index++)
        {
            using var text = layers.Value(index + 1);
            result[index] = text.ToExtString() ?? string.Empty;
        }
        return result;
    }

    internal void AddLayer(string entry, string layer, bool replace)
    {
        ArgumentNullException.ThrowIfNull(layer);
        RequireCommand();
        using var label = Resolve(entry);
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.LayerTool(main);
        using var text = new TCollection_ExtendedString(layer, true);
        tool.SetLayer(label, text, replace);
    }

    internal XdeMaterial? GetMaterial(string entry)
    {
        using var label = Resolve(entry);
        using var id = XCAFDoc.MaterialRefGUID();
        var found = new Handle_TDF_Attribute();
        bool present = label.FindAttribute(id, found);
        using var held = found;
        if (!present) return null;
        using var reference = Handle_TDataStd_TreeNode.DownCast(found);
        if (reference.IsNull() || !reference.HasFather()) return null;
        using var father = reference.Father();
        using var materialLabel = father.Label();
        var name = new Handle_TCollection_HAsciiString();
        var description = new Handle_TCollection_HAsciiString();
        var densityName = new Handle_TCollection_HAsciiString();
        var densityType = new Handle_TCollection_HAsciiString();
        double density = 0;
        if (!Handle_XCAFDoc_MaterialTool.GetMaterial(materialLabel, name, description, ref density, densityName, densityType))
            return null;
        return new(Text(name), Text(description), density, Text(densityName), Text(densityType));
    }

    internal void SetMaterial(string entry, XdeMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (!double.IsFinite(material.Density) || material.Density < 0) throw new ArgumentOutOfRangeException(nameof(material));
        RequireCommand();
        using var label = Resolve(entry);
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.MaterialTool(main);
        using var name = Handle_TCollection_HAsciiString.Create(material.Name);
        using var description = Handle_TCollection_HAsciiString.Create(material.Description);
        using var densityName = Handle_TCollection_HAsciiString.Create(material.DensityName);
        using var densityType = Handle_TCollection_HAsciiString.Create(material.DensityType);
        tool.SetMaterial(label, name, description, material.Density, densityName, densityType);
    }

    internal XdeVisualMaterial? GetVisualMaterial(string entry)
    {
        using var label = Resolve(entry);
        using var material = Handle_XCAFDoc_VisMaterialTool.GetShapeMaterial(label);
        if (material.IsNull()) return null;
        using var pbr = material.HasPbrMaterial() ? material.PbrMaterial() : material.ConvertToPbrMaterial();
        if (!pbr.GetField_IsDefined()) return null;
        using var color = pbr.GetField_BaseColor();
        using var emissive = pbr.GetField_EmissiveFactor();
        using var materialLabel = new TDF_Label();
        string name = Handle_XCAFDoc_VisMaterialTool.GetShapeMaterial(label, materialLabel)
            ? GetName(materialLabel) ?? string.Empty : string.Empty;
        return new(name, CopyColor(color), pbr.GetField_Metallic(), pbr.GetField_Roughness(),
            new(emissive.r(), emissive.g(), emissive.b()), pbr.GetField_RefractionIndex(),
            (XdeAlphaMode)(int)material.AlphaMode(), material.AlphaCutOff());
    }

    internal void SetVisualMaterial(string entry, XdeVisualMaterial value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        RequireCommand();
        using var label = Resolve(entry);
        using var material = Handle_XCAFDoc_VisMaterial.Create();
        using var pbr = new XCAFDoc_VisMaterialPBR();
        using var color = NativeColor(value.BaseColor);
        using var emissive = new NCollection_Vec3_float_((float)value.EmissiveFactor.X,
            (float)value.EmissiveFactor.Y, (float)value.EmissiveFactor.Z);
        pbr.SetField_BaseColor(color);
        pbr.SetField_Metallic((float)value.Metallic);
        pbr.SetField_Roughness((float)value.Roughness);
        pbr.SetField_EmissiveFactor(emissive);
        pbr.SetField_RefractionIndex((float)value.RefractionIndex);
        material.SetPbrMaterial(pbr);
        material.SetAlphaMode((Graphic3d_AlphaMode)(int)value.AlphaMode, (float)value.AlphaCutoff);
        using var name = new TCollection_AsciiString(value.Name);
        using var rawName = Handle_TCollection_HAsciiString.Create(name);
        material.SetRawName(rawName);
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.VisMaterialTool(main);
        using var materialLabel = tool.AddMaterial(material, name);
        tool.SetShapeMaterial(label, materialLabel);
    }

    internal XdeValidationProperties GetValidationProperties(string entry)
    {
        using var label = Resolve(entry);
        double area = 0, volume = 0;
        using var point = new gp_Pnt();
        return new(Handle_XCAFDoc_Area.Get(label, ref area) ? area : null,
            Handle_XCAFDoc_Volume.Get(label, ref volume) ? volume : null,
            Handle_XCAFDoc_Centroid.Get(label, point) ? new ModelPoint(point.X(), point.Y(), point.Z()) : null);
    }

    internal void SetValidationProperties(string entry, XdeValidationProperties value)
    {
        RequireCommand();
        using var label = Resolve(entry);
        if (value.Area is { } area)
        {
            using var attribute = Handle_XCAFDoc_Area.Set(label, area);
        }
        else
        {
            using var id = Handle_XCAFDoc_Area.GetID();
            label.ForgetAttribute(id);
        }
        if (value.Volume is { } volume)
        {
            using var attribute = Handle_XCAFDoc_Volume.Set(label, volume);
        }
        else
        {
            using var id = Handle_XCAFDoc_Volume.GetID();
            label.ForgetAttribute(id);
        }
        if (value.Centroid is { } centroid)
        {
            using var point = new gp_Pnt(centroid.X, centroid.Y, centroid.Z);
            using var attribute = Handle_XCAFDoc_Centroid.Set(label, point);
        }
        else
        {
            using var id = Handle_XCAFDoc_Centroid.GetID();
            label.ForgetAttribute(id);
        }
    }

    internal XdeValidationProperties UpdateValidationPropertiesFromShape(string entry)
    {
        RequireCommand();
        using var shape = GetShape(entry);
        using var surface = new GProp_GProps();
        using var volume = new GProp_GProps();
        BRepGProp.SurfaceProperties(shape, surface);
        BRepGProp.VolumeProperties(shape, volume, true);
        double areaValue = Math.Abs(surface.Mass()), volumeValue = Math.Abs(volume.Mass());
        using var centroid = volumeValue > 1e-12 ? volume.CentreOfMass() : surface.CentreOfMass();
        var result = new XdeValidationProperties(areaValue, volumeValue,
            new ModelPoint(centroid.X(), centroid.Y(), centroid.Z()));
        SetValidationProperties(entry, result);
        return result;
    }

    internal IReadOnlyList<XdePresentationStyle> GetPresentationStyles(string entry)
    {
        using var label = Resolve(entry);
        using var location = new TopLoc_Location();
        using var styles = new NCollection_IndexedDataMap_TopoDS_Shape_XCAFPrs_Style_TopTools_ShapeMapHasher();
        XCAFPrs.CollectStyleSettings(label, location, styles);
        var result = new List<XdePresentationStyle>(styles.Extent());
        try
        {
            for (int index = 1; index <= styles.Extent(); index++)
            {
                using var style = styles.FindFromIndex(index);
                using var member = styles.FindKey(index);
                XdeColor? surface = null, curve = null, materialColor = null;
                if (style.IsSetColorSurf())
                {
                    using var color = style.GetColorSurfRGBA();
                    surface = CopyColor(color);
                }
                if (style.IsSetColorCurv())
                {
                    using var color = style.GetColorCurv();
                    curve = CopyColor(color);
                }
                using var material = style.Material();
                if (!material.IsNull() && material.HasPbrMaterial())
                {
                    using var pbr = material.PbrMaterial();
                    using var color = pbr.GetField_BaseColor();
                    materialColor = CopyColor(color);
                }
                else if (!material.IsNull() && material.HasCommonMaterial())
                {
                    using var common = material.CommonMaterial();
                    using var color = common.GetField_DiffuseColor();
                    materialColor = CopyColor(color, 1 - common.GetField_Transparency());
                }
                var copy = new TopoDS_Shape(member);
                try { result.Add(new(copy, style.IsVisible(), surface, curve, materialColor)); }
                catch { copy?.Dispose(); throw; }
            }
            return result;
        }
        catch
        {
            foreach (var style in result) style?.Dispose();
            throw;
        }
    }

    private static string Text(Handle_TCollection_HAsciiString text) => text.IsNull() ? string.Empty : text.ToCString() ?? string.Empty;
    private static Quantity_ColorRGBA NativeColor(XdeColor value) =>
        new((float)value.Red, (float)value.Green, (float)value.Blue, (float)value.Alpha);
    private static XdeColor CopyColor(Quantity_ColorRGBA value)
    {
        using var rgb = value.GetRGB();
        return CopyColor(rgb, value.Alpha());
    }
    private static XdeColor CopyColor(Quantity_Color value, double alpha = 1) =>
        new(value.Red(), value.Green(), value.Blue(), alpha);
}
