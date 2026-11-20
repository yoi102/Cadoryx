using OCCT;
using Cadoryx.NativeOcct.Surfaces;

namespace Cadoryx.NativeOcct.Features;

/// <summary>Owns a private copy of the complete sweep dependency graph.</summary>
public sealed partial class GuidedSweepPlan : IDisposable
{
    private readonly AuthoringInputCopy inputs;
    private readonly GuidedSectionDefinition[] sections;
    private readonly int secondaryIndex;
    private bool disposed;

    private GuidedSweepPlan(AuthoringInputCopy inputs, GuidedSectionDefinition[] sections,
        int secondary, GuidedSweepOptions options, ScalarLawDefinition? scaleLaw)
    {
        this.inputs = inputs;
        this.sections = sections;
        secondaryIndex = secondary;
        Options = options;
        ScaleLaw = scaleLaw;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public GuidedSweepOptions Options { get; }
    public ScalarLawDefinition? ScaleLaw { get; }
    public int SectionCount => sections.Length;
    public int InputCount => inputs.Inputs.Count;
    public AuthoringInputCopyReport InputCopy => inputs.Report;
    public int? GuideOrSupportInputIndex => secondaryIndex >= 0 ? secondaryIndex : null;
    public IReadOnlyList<GuidedSectionDefinition> Sections => Array.AsReadOnly(sections.ToArray());

    public static GuidedSweepPlan Create(TopoDS_Shape spine, IEnumerable<GuidedSweepSection> sections,
        GuidedSweepOptions? options = null, TopoDS_Shape? guideOrSupport = null,
        ScalarLawDefinition? scaleLaw = null)
    {
        ArgumentNullException.ThrowIfNull(spine);
        options ??= new();
        options.Validate();
        var copied = ScalarLawDefinition.Copy(sections, 128);
        if (copied.Length == 0) throw new ArgumentException("At least one section is required.", nameof(sections));
        bool needsSecondary = options.Frame is GuidedSweepFrame.AuxiliarySpine or GuidedSweepFrame.SupportSurface;
        if (needsSecondary != (guideOrSupport is not null))
            throw new ArgumentException("Provide a guide/support only for its selected frame mode.");
        if (options.Frame != GuidedSweepFrame.AuxiliarySpine && options.Contact != GuidedSweepContact.None)
            throw new ArgumentException("Auxiliary contact requires the auxiliary frame.");
        if (scaleLaw is not null && (copied.Length != 1 || options.Frame == GuidedSweepFrame.AuxiliarySpine))
            throw new ArgumentException("Scale laws require one section and cannot be combined with auxiliary guides.");
        var source = new List<TopoDS_Shape> { spine };
        int secondary = -1;
        if (guideOrSupport is not null)
        {
            secondary = source.Count;
            source.Add(guideOrSupport);
        }
        var definitions = new GuidedSectionDefinition[copied.Length];
        for (int index = 0; index < copied.Length; ++index)
        {
            var section = copied[index];
            ArgumentNullException.ThrowIfNull(section);
            ArgumentNullException.ThrowIfNull(section.Profile);
            int profile = source.Count;
            source.Add(section.Profile);
            int? location = null;
            if (section.SpineVertex is not null)
            {
                location = source.Count;
                source.Add(section.SpineVertex);
            }
            definitions[index] = new(profile, location, section.WithContact, section.WithCorrection);
        }
        var inputs = AuthoringInputCopy.Create(source);
        try { return new(inputs, definitions, secondary, options, scaleLaw); }
        catch { inputs?.Dispose(); throw; }
    }

    public TopoDS_Shape CopyInput(int index)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if ((uint)index >= (uint)InputCount) throw new ArgumentOutOfRangeException(nameof(index));
        using var copy = AuthoringInputCopy.Create([inputs.Inputs[index]]);
        return new TopoDS_Shape(copy.Inputs[0]);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        inputs?.Dispose();
    }
}
