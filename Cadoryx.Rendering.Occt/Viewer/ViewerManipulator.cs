using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>An Handle_AIS_Manipulator attached to one presentation of one viewer.</summary>
public sealed class ViewerManipulator : IDisposable
{
    internal static readonly (ViewerManipulatorModes Flag, ViewerManipulatorMode Mode)[] ModeFlags =
    [
        (ViewerManipulatorModes.Translation, ViewerManipulatorMode.Translation),
        (ViewerManipulatorModes.Rotation, ViewerManipulatorMode.Rotation),
        (ViewerManipulatorModes.Scaling, ViewerManipulatorMode.Scaling),
        (ViewerManipulatorModes.TranslationPlane, ViewerManipulatorMode.TranslationPlane)
    ];

    private readonly Handle_AIS_Manipulator native;
    private readonly Handle_AIS_InteractiveObject interactive;
    private bool activationOnDetection, zoomPersistence, hasActiveTransformation;
    private int enabledModes;
    private double size, gap;
    private gp_Trsf? startTransformation;

    private ViewerManipulator(NativeViewer viewer, ViewerPresentation presentation, Handle_AIS_Manipulator native)
    {
        Viewer = viewer; Presentation = presentation; this.native = native;
        interactive = native.Share().AsAIS_InteractiveObject();
    }

    internal NativeViewer Viewer { get; }
    internal ViewerPresentation Presentation { get; }
    internal ViewerManipulatorSkin Skin { get; private set; }
    internal bool IsDetached { get; private set; }

    internal static ViewerManipulator Attach(NativeViewer viewer, ViewerPresentation presentation, bool adjustPosition, bool adjustSize)
    {
        var native = Handle_AIS_Manipulator.Create();
        ViewerManipulator? result = null;
        try
        {
            using var options = new AIS_Manipulator_OptionsForAttach();
            options.SetField_AdjustPosition(adjustPosition);
            options.SetField_AdjustSize(adjustSize);
            options.SetField_EnableModes(false);
            native.Attach(presentation.Interactive, options);
            result = new ViewerManipulator(viewer, presentation, native);
            viewer.Context.SetZLayer(result.interactive, NativeViewer.ZLayerTopmost);
            return result;
        }
        catch
        {
            if (native.IsAttached()) native.Detach();
            result?.interactive.Dispose();
            native?.Dispose();
            throw;
        }
    }

    public ViewerManipulatorState State
    {
        get
        {
            Ensure();
            using var position = native.Position();
            return new(native.IsAttached(), (ViewerManipulatorMode)(int)native.ActiveMode(), native.ActiveAxisIndex(),
                hasActiveTransformation, activationOnDetection, zoomPersistence, Skin, size, gap, ViewerAxis2.FromNative(position));
        }
    }

    private static AIS_ManipulatorMode ToNative(ViewerManipulatorMode mode) => mode switch
    {
        ViewerManipulatorMode.Translation => AIS_ManipulatorMode.AIS_MM_Translation,
        ViewerManipulatorMode.Rotation => AIS_ManipulatorMode.AIS_MM_Rotation,
        ViewerManipulatorMode.Scaling => AIS_ManipulatorMode.AIS_MM_Scaling,
        ViewerManipulatorMode.TranslationPlane => AIS_ManipulatorMode.AIS_MM_TranslationPlane,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), "The manipulator mode is outside the supported range.")
    };
    private static int ModeBit(ViewerManipulatorMode mode) => 1 << ((int)mode - 1);

    public void EnableMode(ViewerManipulatorMode mode)
    {
        Ensure();
        native.EnableMode(ToNative(mode));
        enabledModes |= ModeBit(mode);
    }

    public void SetPart(ViewerManipulatorAxis axis, ViewerManipulatorMode mode, bool enabled)
    {
        if (!Enum.IsDefined(axis)) throw new ArgumentOutOfRangeException(nameof(axis), "Manipulator axes are zero-based from 0 through 2.");
        Ensure();
        native.SetPart((int)axis, ToNative(mode), enabled);
        // SetPart changes axis flags; OCCT keeps old groups until presentation and selection are recomputed.
        Viewer.Context.Redisplay(interactive, false);
    }

    public void SetActivationOnDetection(bool enabled)
    { Ensure(); native.SetModeActivationOnDetection(enabled); activationOnDetection = enabled; }

    public void SetPosition(ViewerAxis2 position)
    { Ensure(); using var axis = position.ToNative(); native.SetPosition(axis); }

    public void SetAppearance(double size, double gap, ViewerManipulatorSkin skin = ViewerManipulatorSkin.Shaded)
    {
        if (!double.IsFinite(size) || size <= 0 || size > 1_000_000 || !double.IsFinite(gap) || gap < 0 || gap > size || !Enum.IsDefined(skin))
            throw new ArgumentOutOfRangeException(nameof(size));
        Ensure();
        var nativeSkin = (AIS_Manipulator_ManipulatorSkin)(int)skin;
        bool reattach = native.IsAttached() && native.SkinMode() != nativeSkin;
        if (reattach) native.Detach();
        native.SetSkinMode(nativeSkin);
        native.SetSize((float)size);
        native.SetGap((float)gap);
        if (reattach) Reattach();
        this.size = size; this.gap = gap; Skin = skin;
    }

    private void Reattach()
    {
        using var options = new AIS_Manipulator_OptionsForAttach();
        options.SetField_AdjustPosition(false); options.SetField_AdjustSize(false); options.SetField_EnableModes(false);
        native.Attach(Presentation.Interactive, options);
        native.SetModeActivationOnDetection(activationOnDetection);
        native.SetZoomPersistence(zoomPersistence);
        foreach (var (_, mode) in ModeFlags)
            if ((enabledModes & ModeBit(mode)) != 0) native.EnableMode(ToNative(mode));
    }

    public void SetZoomPersistence(bool enabled)
    { Ensure(); native.SetZoomPersistence(enabled); zoomPersistence = enabled; }

    public void Start(int x, int y)
    {
        Ensure();
        using (var location = Viewer.Context.Location(Presentation.Interactive))
        {
            startTransformation?.Dispose();
            startTransformation = location.Transformation();
        }
        native.StartTransform(x, y, Viewer.View);
        hasActiveTransformation = true;
    }

    public gp_Trsf Transform(int x, int y) { Ensure(); return native.Transform(x, y, Viewer.View); }

    public void Preview(gp_Trsf transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        Ensure();
        if (!hasActiveTransformation || startTransformation is null)
            throw new InvalidOperationException("A custom manipulator preview requires StartTransform first.");
        native.Transform(transform);
        using var moved = startTransformation.Multiplied(transform);
        using var location = new TopLoc_Location(moved);
        Viewer.Context.SetLocation(Presentation.Interactive, location);
    }

    public void Stop(bool apply = true)
    {
        Ensure();
        native.StopTransform(apply);
        if (!apply && startTransformation is not null)
        {
            using var location = new TopLoc_Location(startTransformation);
            Viewer.Context.SetLocation(Presentation.Interactive, location);
        }
        hasActiveTransformation = false;
    }

    private void Ensure() { Viewer.EnsureThread(); ObjectDisposedException.ThrowIf(IsDetached, this); }

    public void Dispose()
    {
        if (IsDetached) return;
        if (!Viewer.IsDisposed) Viewer.EnsureThread();
        DetachForRemoval();
    }

    internal void DetachForRemoval()
    {
        if (IsDetached) return;
        IsDetached = true;
        try { if (native.IsAttached()) native.Detach(); }
        finally
        {
            Viewer.ForgetManipulator(this);
            startTransformation?.Dispose();
            interactive?.Dispose();
            native?.Dispose();
        }
    }
}
