using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>One line of text shown at a model point, facing the screen, at a height in pixels (a markup's note).</summary>
public sealed class ViewerTextLabel : IDisposable
{
    internal ViewerTextLabel(NativeViewer viewer, Handle_AIS_TextLabel native, string text)
    { Viewer = viewer; Native = native; Interactive = native.Share().AsAIS_InteractiveObject(); Text = text; }
    internal NativeViewer Viewer { get; }
    internal Handle_AIS_TextLabel Native { get; }
    internal Handle_AIS_InteractiveObject Interactive { get; }
    internal bool IsRemoved { get; set; }
    public string Text { get; }
    /// <summary>How many characters the viewer holds for the label: the text's own count when it reached the viewer whole (a note read as
    /// single bytes would hold three for each Chinese character).</summary>
    public int ShownLength { get { using var held = Native.Text(); return held.Length(); } }
    public void Dispose() => Viewer.RemoveText(this);
}

public sealed partial class NativeViewer
{
    private readonly List<ViewerTextLabel> texts = [];
    /// <summary>The text labels shown now.</summary>
    public int TextLabelCount { get { EnsureThread(); return texts.Count; } }

    /// <summary>
    /// Shows text at a model point over the scene: it keeps its size on screen, is drawn above the model and cannot be picked.
    /// The font must have the text's characters (a Chinese or Japanese note needs a font that has them).
    /// </summary>
    public ViewerTextLabel DisplayText(ViewerXyz position, string text, ViewerColor color, double heightPixels, string font)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(font);
        if (!position.IsFinite) throw new ArgumentOutOfRangeException(nameof(position));
        if (!double.IsFinite(heightPixels) || heightPixels is < 6 or > 200) throw new ArgumentOutOfRangeException(nameof(heightPixels));
        color.Validate();
        EnsureThread();
        var native = Handle_AIS_TextLabel.Create();
        try
        {
            // As multi-byte (UTF-8) text: read as single bytes, every Chinese character became three wrong ones (2026-12-04).
            using (var value = new TCollection_ExtendedString(text, true)) native.SetText(value);
            using (var at = new gp_Pnt(position.X, position.Y, position.Z)) native.SetPosition(at);
            using (var paint = color.ToNative()) native.SetColor(paint);
            native.SetHeight(heightPixels);
            using (var name = new TCollection_AsciiString(font)) native.SetFont(name.ToCString());
            var label = new ViewerTextLabel(this, native, text);
            texts.Add(label);
            try
            {
                context.Display(label.Interactive, false);
                context.SetZLayer(label.Interactive, ZLayerTopmost);
                context.Deactivate(label.Interactive);
            }
            catch { texts.Remove(label); label.Interactive.Dispose(); throw; }
            return label;
        }
        catch { native?.Dispose(); throw; }
    }

    internal void RemoveText(ViewerTextLabel label)
    {
        if (label.IsRemoved) return;
        label.IsRemoved = true;
        if (disposed) return;
        EnsureThread();
        texts.Remove(label);
        try { context.Remove(label.Interactive, false); }
        finally { label.Interactive.Dispose(); label.Native.Dispose(); }
    }
}
