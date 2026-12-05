namespace Cadoryx.ViewModels.Services.Platform.Settings;

public enum CadoryxRadialPage { Middle, Shift, Control, Alt }

public enum CadoryxRadialAction
{
    None, Fit, FocusSelection, Top, Front, Right, Axonometric,
    Undo, Redo, Save, Isolate, Hide, ShowAll, NewSketch, Box, Cylinder,
    // 2026-12-05 (Blender's shading pie): the display modes. Appended: a saved number keeps its meaning.
    Shaded, Wireframe, HiddenLine, XRay
}

public sealed class CadoryxRadialMenuSettings
{
    public const int SectorCount = 8;
    public bool IsEnabled { get; set; } = true;
    public CadoryxRadialAction[] Middle { get; set; } =
        [CadoryxRadialAction.Fit, CadoryxRadialAction.Top, CadoryxRadialAction.Front,
         CadoryxRadialAction.Right, CadoryxRadialAction.Axonometric, CadoryxRadialAction.FocusSelection,
         CadoryxRadialAction.Isolate, CadoryxRadialAction.ShowAll];
    public CadoryxRadialAction[] Shift { get; set; } =
        [CadoryxRadialAction.Undo, CadoryxRadialAction.Redo, CadoryxRadialAction.Save,
         CadoryxRadialAction.Hide, CadoryxRadialAction.ShowAll, CadoryxRadialAction.FocusSelection,
         CadoryxRadialAction.Fit, CadoryxRadialAction.Isolate];
    public CadoryxRadialAction[] Control { get; set; } =
        [CadoryxRadialAction.Box, CadoryxRadialAction.Cylinder, CadoryxRadialAction.NewSketch,
         CadoryxRadialAction.Top, CadoryxRadialAction.Front, CadoryxRadialAction.Right,
         CadoryxRadialAction.Axonometric, CadoryxRadialAction.Fit];
    /// <summary>
    /// The Alt page chooses how the model is drawn (2026-12-05, as Blender's shading pie), then what is shown. Before, it
    /// repeated commands of the other pages (<see cref="FormerAlt"/>).
    /// </summary>
    public CadoryxRadialAction[] Alt { get; set; } =
        [CadoryxRadialAction.Shaded, CadoryxRadialAction.Wireframe, CadoryxRadialAction.HiddenLine,
         CadoryxRadialAction.XRay, CadoryxRadialAction.Isolate, CadoryxRadialAction.Hide,
         CadoryxRadialAction.ShowAll, CadoryxRadialAction.Fit];
    /// <summary>The Alt page's default until 2026-12-05. Settings saved with exactly this page get the new default.</summary>
    public static IReadOnlyList<CadoryxRadialAction> FormerAlt { get; } =
        [CadoryxRadialAction.Save, CadoryxRadialAction.NewSketch, CadoryxRadialAction.Box,
         CadoryxRadialAction.Cylinder, CadoryxRadialAction.Isolate, CadoryxRadialAction.Hide,
         CadoryxRadialAction.ShowAll, CadoryxRadialAction.Fit];

    public IReadOnlyList<CadoryxRadialAction> Get(CadoryxRadialPage page) => page switch
    {
        CadoryxRadialPage.Shift => Shift,
        CadoryxRadialPage.Control => Control,
        CadoryxRadialPage.Alt => Alt,
        _ => Middle
    };

    public void Set(CadoryxRadialPage page, IEnumerable<CadoryxRadialAction> actions)
    {
        var copy = actions.Take(SectorCount).ToArray();
        switch (page)
        {
            case CadoryxRadialPage.Shift: Shift = copy; break;
            case CadoryxRadialPage.Control: Control = copy; break;
            case CadoryxRadialPage.Alt: Alt = copy; break;
            default: Middle = copy; break;
        }
        Normalize();
    }

    public CadoryxRadialMenuSettings Clone() => new()
    {
        IsEnabled = IsEnabled, Middle = [.. Middle], Shift = [.. Shift], Control = [.. Control], Alt = [.. Alt]
    };

    public void Normalize()
    {
        var defaults = new CadoryxRadialMenuSettings();
        Middle = Normalize(Middle, defaults.Middle);
        Shift = Normalize(Shift, defaults.Shift);
        Control = Normalize(Control, defaults.Control);
        // A page never changed by the user still has the default it was saved with: it follows the default.
        Alt = Alt is not null && Alt.SequenceEqual(FormerAlt) ? defaults.Alt : Normalize(Alt, defaults.Alt);
    }

    private static CadoryxRadialAction[] Normalize(CadoryxRadialAction[]? values, CadoryxRadialAction[] defaults) =>
        Enumerable.Range(0, SectorCount).Select(i => values is not null && i < values.Length
            ? Enum.IsDefined(values[i]) ? values[i] : CadoryxRadialAction.None
            : defaults[i]).ToArray();
}
