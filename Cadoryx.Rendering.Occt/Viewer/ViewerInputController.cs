namespace Cadoryx.Rendering.Occt;

/// <summary>
/// Parent-bound state machine forwarding application mouse and wheel input to the viewer:
/// right drag rotates, middle drag pans, an undragged left release selects, the wheel zooms.
/// </summary>
public sealed class ViewerInputController
{
    private readonly NativeViewer viewer;
    private ViewerPointerButton? pressedButton;
    private int pressX, pressY, lastX, lastY;
    private bool dragged, rectangleSelectionEnabled, invertOrbitVertical, invertZoom;
    private double orbitSensitivity = 1;

    internal ViewerInputController(NativeViewer viewer) => this.viewer = viewer;

    /// <summary>Multiplies the right-drag orbit angle (0.1 to 5; 1 is half a turn across the view).</summary>
    public double OrbitSensitivity
    {
        get { viewer.EnsureThread(); return orbitSensitivity; }
        set { if (!double.IsFinite(value) || value < 0.1 || value > 5) throw new ArgumentOutOfRangeException(nameof(value)); viewer.EnsureThread(); orbitSensitivity = value; }
    }

    /// <summary>Dragging up turns the view the other way round its horizontal axis.</summary>
    public bool InvertOrbitVertical
    {
        get { viewer.EnsureThread(); return invertOrbitVertical; }
        set { viewer.EnsureThread(); invertOrbitVertical = value; }
    }

    /// <summary>The wheel zooms the other way.</summary>
    public bool InvertZoom
    {
        get { viewer.EnsureThread(); return invertZoom; }
        set { viewer.EnsureThread(); invertZoom = value; }
    }

    /// <summary>Enables left-drag rectangle selection; the default retains click-only selection.</summary>
    public bool RectangleSelectionEnabled
    {
        get { viewer.EnsureThread(); return rectangleSelectionEnabled; }
        set { viewer.EnsureThread(); rectangleSelectionEnabled = value; }
    }

    public void PointerPressed(ViewerPointerButton button, int x, int y, ViewerModifierKeys modifiers = ViewerModifierKeys.None)
    {
        viewer.EnsureThread(); ValidateButton(button); ValidateModifiers(modifiers);
        pressedButton = button;
        pressX = lastX = x; pressY = lastY = y;
        dragged = false;
        if (button == ViewerPointerButton.Right) viewer.StartRotation(x, y);
        else viewer.MoveTo(x, y);
    }

    public bool PointerMoved(int x, int y, ViewerPointerButtons buttons = ViewerPointerButtons.None, ViewerModifierKeys modifiers = ViewerModifierKeys.None)
    {
        viewer.EnsureThread(); ValidateButtons(buttons); ValidateModifiers(modifiers);
        if (pressedButton is not null && (Math.Abs((long)x - pressX) > 2 || Math.Abs((long)y - pressY) > 2)) dragged = true;
        if (pressedButton == ViewerPointerButton.Right && (buttons & ViewerPointerButtons.Right) != 0)
        { viewer.Rotate(Orbit(x, pressX, orbitSensitivity), Orbit(y, pressY, invertOrbitVertical ? -orbitSensitivity : orbitSensitivity)); lastX = x; lastY = y; return false; }
        if (pressedButton == ViewerPointerButton.Middle && (buttons & ViewerPointerButtons.Middle) != 0)
        { viewer.Pan(x - lastX, lastY - y); lastX = x; lastY = y; return false; }
        lastX = x; lastY = y;
        return viewer.MoveTo(x, y);
    }

    public void CancelPointerGesture()
    {
        viewer.EnsureThread();
        pressedButton = null; dragged = false; pressX = lastX; pressY = lastY;
    }

    public IReadOnlyList<ViewerPresentation> PointerReleased(ViewerPointerButton button, int x, int y, ViewerModifierKeys modifiers = ViewerModifierKeys.None)
    {
        viewer.EnsureThread(); ValidateButton(button); ValidateModifiers(modifiers);
        bool shouldRectangle = rectangleSelectionEnabled && dragged && pressedButton == ViewerPointerButton.Left
            && button == ViewerPointerButton.Left && pressX != x && pressY != y;
        bool shouldSelect = pressedButton == ViewerPointerButton.Left && button == ViewerPointerButton.Left && !dragged;
        pressedButton = null; lastX = x; lastY = y;
        if (shouldRectangle) return viewer.SelectRectangle(pressX, pressY, x, y, SelectionMode(modifiers));
        if (!shouldSelect) { viewer.MoveTo(x, y); return viewer.GetSelection(); }
        return viewer.SelectAt(x, y, SelectionMode(modifiers));
    }

    /// <summary>Applies a conventional 120-unit wheel notch zoom about the point under the cursor.</summary>
    public void MouseWheel(int delta, int x, int y, ViewerModifierKeys modifiers = ViewerModifierKeys.None)
    {
        viewer.EnsureThread(); ValidateModifiers(modifiers);
        if (delta == 0) return;
        viewer.MoveTo(x, y);
        viewer.ZoomAt(x, y, Math.Pow(1.1, (invertZoom ? -delta : delta) / 120.0));
    }

    // The orbit follows the distance dragged from the press point, so scaling that distance scales the angle.
    private static int Orbit(int value, int start, double factor) =>
        (int)Math.Clamp(Math.Round(start + ((long)value - start) * factor), -1_000_000, 1_000_000);

    private static ViewerSelectionMode SelectionMode(ViewerModifierKeys modifiers) =>
        (modifiers & ViewerModifierKeys.Control) != 0 ? ViewerSelectionMode.Toggle
        : (modifiers & ViewerModifierKeys.Alt) != 0 ? ViewerSelectionMode.Remove
        : (modifiers & ViewerModifierKeys.Shift) != 0 ? ViewerSelectionMode.Add
        : ViewerSelectionMode.Replace;

    private static void ValidateButton(ViewerPointerButton button)
    { if (!Enum.IsDefined(button)) throw new ArgumentOutOfRangeException(nameof(button)); }
    private static void ValidateButtons(ViewerPointerButtons buttons)
    {
        if ((buttons & ~(ViewerPointerButtons.Left | ViewerPointerButtons.Middle | ViewerPointerButtons.Right)) != 0)
            throw new ArgumentOutOfRangeException(nameof(buttons));
    }
    private static void ValidateModifiers(ViewerModifierKeys modifiers)
    {
        if ((modifiers & ~(ViewerModifierKeys.Shift | ViewerModifierKeys.Control | ViewerModifierKeys.Alt)) != 0)
            throw new ArgumentOutOfRangeException(nameof(modifiers));
    }
}
