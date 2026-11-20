using OCCT;

namespace Cadoryx.NativeOcct.Xde;

/// <summary>A stable entry resolved against its owning document for every operation.</summary>
public sealed class XdeLabel
{
    internal XdeLabel(XdeDocument document, string entry) { Document = document; Entry = entry; }
    internal XdeDocument Document { get; }
    public string Entry { get; }
    public string? Name { get => Document.GetName(Entry); set => Document.SetName(Entry, value); }
    public string? Comment { get => Document.GetComment(Entry); set => Document.SetComment(Entry, value); }
    public TopoDS_Shape Shape => Document.GetShape(Entry);
    public bool IsAssembly => Document.IsAssembly(Entry);
    public int ComponentCount => GetComponents().Count;
    public IReadOnlyList<XdeLabel> GetComponents() => Document.GetComponents(Entry);
    public XdeLabel ReferredShape => Document.GetReferredLabel(Entry);
    public TopLoc_Location Location => Document.GetLocation(Entry);
    public XdeColor? Color
    {
        // Original OcctSharp contract: the first of the generic, surface and curve assignments.
        get { var colors = GetPresentationColors(); return colors.General ?? colors.Surface ?? colors.Curve; }
        set => SetPresentationColor(XdeColorChannel.General, value ?? throw new ArgumentNullException(nameof(value)));
    }
    public bool IsVisible { get => GetPresentationColors().IsVisible; set => Document.SetVisibility(Entry, value); }
    public XdePresentationColors GetPresentationColors() => Document.GetPresentationColors(Entry);
    public void SetPresentationColor(XdeColorChannel channel, XdeColor? color) => Document.SetColor(Entry, channel, color);
    public IReadOnlyList<string> Layers => Document.GetLayers(Entry);
    public void SetLayer(string layer) => Document.AddLayer(Entry, layer, true);
    public void AddLayer(string layer) => Document.AddLayer(Entry, layer, false);
    public XdeMaterial? Material
    {
        get => Document.GetMaterial(Entry);
        set => Document.SetMaterial(Entry, value ?? throw new ArgumentNullException(nameof(value)));
    }
    public XdeVisualMaterial? VisualMaterial
    {
        get => Document.GetVisualMaterial(Entry);
        set => Document.SetVisualMaterial(Entry, value ?? throw new ArgumentNullException(nameof(value)));
    }
    public XdeValidationProperties ValidationProperties
    {
        get => Document.GetValidationProperties(Entry);
        set => Document.SetValidationProperties(Entry, value);
    }
    public XdeValidationProperties UpdateValidationPropertiesFromShape() => Document.UpdateValidationPropertiesFromShape(Entry);
    public IReadOnlyList<XdePresentationStyle> GetPresentationStyles() => Document.GetPresentationStyles(Entry);
    public IReadOnlyList<XdeOccurrence> GetOccurrences(bool recursive = true) => Document.GetOccurrences(Entry, recursive);
}
