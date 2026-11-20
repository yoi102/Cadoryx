using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>A Handle_Graphic3d_ClipPlane registered on exactly one viewer. Capping is edited on <see cref="Native"/>.</summary>
public sealed class ViewerClipPlane : IDisposable
{
    internal ViewerClipPlane(NativeViewer viewer, Handle_Graphic3d_ClipPlane native) { Viewer = viewer; Native = native; }
    internal NativeViewer Viewer { get; }
    /// <summary>The live native plane. Equation, on/off and capping use the original OCCT setters.</summary>
    public Handle_Graphic3d_ClipPlane Native { get; }
    internal bool IsRemoved { get; private set; }

    public bool IsOn() { Ensure(); return Native.IsOn(); }
    public void SetOn(bool enabled) { Ensure(); Native.SetOn(enabled); }

    public ViewerPlaneEquation GetEquation()
    {
        Ensure();
        using var value = Native.GetEquation();
        return new(value.x(), value.y(), value.z(), value.w());
    }

    public void SetEquation(ViewerPlaneEquation equation)
    {
        equation.Validate(); Ensure();
        using var value = new NCollection_Vec4_double_(equation.A, equation.B, equation.C, equation.D);
        Native.SetEquation(value);
    }

    private void Ensure() { Viewer.EnsureThread(); ObjectDisposedException.ThrowIf(IsRemoved, this); }

    public void Dispose()
    {
        if (IsRemoved) return;
        Viewer.RemoveClipPlane(this);
    }

    internal void MarkRemoved()
    {
        if (IsRemoved) return;
        IsRemoved = true;
        Native.Dispose();
    }
}
