namespace Cadoryx.ViewModels.Services.Platform.Settings;

public sealed class CadoryxApplicationSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public CadoryxGeneralSettings General { get; set; } = new();
    public CadoryxViewportSettings Viewport { get; set; } = new();
    public CadoryxInteractionSettings Interaction { get; set; } = new();
    public CadoryxRadialMenuSettings RadialMenu { get; set; } = new();
    /// <summary>
    /// The keys the user gave to shortcuts of the main window (2026-12-05): the shortcut's id (see <see cref="WindowShortcuts"/>)
    /// and the combination as text; empty text takes the keys away. A shortcut that is not here has its default keys.
    /// </summary>
    public Dictionary<string, string> Shortcuts { get; set; } = new();

    public static CadoryxApplicationSettings CreateDefault() => new();

    public void Normalize()
    {
        Version = CurrentVersion;
        General ??= new CadoryxGeneralSettings();
        Viewport ??= new CadoryxViewportSettings();
        Interaction ??= new CadoryxInteractionSettings();
        RadialMenu ??= new CadoryxRadialMenuSettings();
        General.Normalize();
        Viewport.Normalize();
        Interaction.Normalize();
        RadialMenu.Normalize();
        // Kept: the shortcuts that exist, with keys taken away or with a combination the window may use.
        Shortcuts = (Shortcuts ?? new()).Where(pair => WindowShortcuts.All.Any(shortcut => shortcut.Id == pair.Key) && pair.Value is not null &&
                (pair.Value.Length == 0 || ShortcutText.TryParse(pair.Value, out var keys) && ShortcutText.IsAllowed(keys)))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Length == 0 ? "" : ShortcutText.TryParse(pair.Value, out var keys) ? keys.ToString() : pair.Value);
    }

    public CadoryxApplicationSettings Clone()
    {
        var clone = CreateDefault();
        clone.CopyFrom(this);
        return clone;
    }

    public void CopyFrom(CadoryxApplicationSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Normalize();

        Version = CurrentVersion;
        General = new CadoryxGeneralSettings
        {
            IsDarkTheme = source.General.IsDarkTheme,
            CultureLcid = source.General.CultureLcid,
            PrimaryColor = source.General.PrimaryColor,
            SecondaryColor = source.General.SecondaryColor,
            NotificationAnchor = source.General.NotificationAnchor,
            ShowStartPage = source.General.ShowStartPage,
            EnableMcpServer = source.General.EnableMcpServer,
            EnableMcpHttp = source.General.EnableMcpHttp,
            McpHttpPort = source.General.McpHttpPort,
            McpHttpToken = source.General.McpHttpToken,
            NewDocumentUnit = source.General.NewDocumentUnit,
            NewDocumentDecimalPlaces = source.General.NewDocumentDecimalPlaces,
            AutoSaveMinutes = source.General.AutoSaveMinutes
        };
        Viewport = new CadoryxViewportSettings
        {
            Projection = source.Viewport.Projection,
            ShowAxes = source.Viewport.ShowAxes,
            ShowViewCube = source.Viewport.ShowViewCube,
            ViewCubeRotationDegrees = source.Viewport.ViewCubeRotationDegrees,
            ShowFramesPerSecond = source.Viewport.ShowFramesPerSecond,
            IsAntialiasingEnabled = source.Viewport.IsAntialiasingEnabled,
            Lighting = source.Viewport.Lighting,
            ShowShadows = source.Viewport.ShowShadows,
            ShowGround = source.Viewport.ShowGround,
            ShowSelectionBounds = source.Viewport.ShowSelectionBounds
        };
        Interaction = new CadoryxInteractionSettings
        {
            NavigationStyle = source.Interaction.NavigationStyle,
            SelectionMode = source.Interaction.SelectionMode,
            EnablePreselection = source.Interaction.EnablePreselection,
            ShowMoveGizmo = source.Interaction.ShowMoveGizmo,
            InvertOrbitVerticalAxis = source.Interaction.InvertOrbitVerticalAxis,
            InvertZoom = source.Interaction.InvertZoom,
            OrbitSensitivity = source.Interaction.OrbitSensitivity
        };
        RadialMenu = source.RadialMenu.Clone();
        Shortcuts = new(source.Shortcuts);
        Normalize();
    }
}

public sealed class CadoryxGeneralSettings
{
    public CadNotificationAnchor NotificationAnchor { get; set; } = CadNotificationAnchor.ApplicationWindow;
    public bool IsDarkTheme { get; set; } = true;
    /// <summary>
    /// The program opens on its start page (new document, open, recent files) and shows it whenever no document is open
    /// (2026-12-04, as FreeCAD's start page and Blender's splash screen). Off, it opens with an empty document, as it did before.
    /// </summary>
    public bool ShowStartPage { get; set; } = true;
    /// <summary>The interface language; a new installation starts in the system language when it is one of the three offered.</summary>
    public int CultureLcid { get; set; } = SystemCultureLcid();
    public uint PrimaryColor { get; set; } = 0xFF3F51B5;
    public uint SecondaryColor { get; set; } = 0xFF03A9F4;
    /// <summary>Lets external AI agents operate the open documents through the Cadoryx MCP server (current Windows user only).</summary>
    public bool EnableMcpServer { get; set; } = true;
    public const int DefaultMcpHttpPort = 39127;
    /// <summary>Also serve MCP over Streamable HTTP on 127.0.0.1 (bearer token required, opt-in); the stdio bridge works either way.</summary>
    public bool EnableMcpHttp { get; set; } = false;
    public int McpHttpPort { get; set; } = DefaultMcpHttpPort;
    /// <summary>Bearer token HTTP clients must send; generated on first use, regenerated only on request.</summary>
    public string McpHttpToken { get; set; } = "";
    /// <summary>
    /// What New gives a document (2026-12-09, G6 of docs/CAD_WORKFLOW_COMPARISON.md; SOLIDWORKS takes it from the part template): the unit
    /// its lengths are shown in, as Cadoryx.Db's LengthUnit (0 mm, 1 cm, 2 m, 3 in), and its decimal places. Chosen on the start page or
    /// in the settings; a document made from a template keeps the template's.
    /// </summary>
    public int NewDocumentUnit { get; set; }
    public int NewDocumentDecimalPlaces { get; set; } = 3;
    /// <summary>
    /// Saves every document that has a file and unsaved changes this many minutes after the last time (G6); 0 leaves saving to the user.
    /// Recovery snapshots are written every 30 seconds either way. Nothing is saved while an editor window is open or another file operation runs; it waits for the next check.
    /// </summary>
    public int AutoSaveMinutes { get; set; }
    public const int MaxAutoSaveMinutes = 120;

    /// <summary>Chinese (2052) or Japanese (1041) when Windows shows that language, English (1033) otherwise.</summary>
    public static int SystemCultureLcid() => SystemCultureLcid(System.Globalization.CultureInfo.InstalledUICulture);
    public static int SystemCultureLcid(System.Globalization.CultureInfo culture) => culture.TwoLetterISOLanguageName switch
    {
        "zh" => 2052,
        "ja" => 1041,
        _ => 1033
    };

    public static string NewMcpToken() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal void Normalize()
    {
        if (!Enum.IsDefined(NotificationAnchor))NotificationAnchor=CadNotificationAnchor.ApplicationWindow;
        if (CultureLcid is not (1033 or 1041 or 2052))
            CultureLcid = SystemCultureLcid();
        if (McpHttpPort is < 1024 or > 65535)
            McpHttpPort = DefaultMcpHttpPort;
        McpHttpToken = McpHttpToken?.Trim() ?? "";
        if (McpHttpToken.Length < 16)
            McpHttpToken = NewMcpToken();
        if (NewDocumentUnit is < 0 or > 3) NewDocumentUnit = 0;
        if (NewDocumentDecimalPlaces is < 0 or > 12) NewDocumentDecimalPlaces = 3;
        if (AutoSaveMinutes is < 0 or > MaxAutoSaveMinutes) AutoSaveMinutes = 0;

        PrimaryColor = NormalizeColor(PrimaryColor, 0xFF3F51B5);
        SecondaryColor = NormalizeColor(SecondaryColor, 0xFF03A9F4);
    }

    private static uint NormalizeColor(uint color, uint fallback) =>
        color == 0 ? fallback : color | 0xFF000000;
}

public enum CadNotificationAnchor { ApplicationWindow, WindowsDesktop }

public enum CadoryxProjection
{
    Isometric,
    Orthographic,
    Perspective
}

/// <summary>
/// The key light of the 3D view (2026-12-04): Headlight comes with the eye (every face seen is lit; the default), the others
/// are fixed in the model's space as the sun is, from the left front, the right front or almost straight above.
/// </summary>
public enum CadoryxLighting
{
    Headlight,
    SunLeft,
    SunRight,
    SunTop
}

public sealed class CadoryxViewportSettings
{
    public CadoryxProjection Projection { get; set; } = CadoryxProjection.Isometric;
    public bool ShowAxes { get; set; } = true;
    public bool ShowViewCube { get; set; } = true;
    public int ViewCubeRotationDegrees { get; set; } = 45;
    public bool ShowFramesPerSecond { get; set; }
    public bool IsAntialiasingEnabled { get; set; } = true;
    /// <summary>Where the key light of the 3D view comes from (2026-12-04): with the eye, or from a fixed side.</summary>
    public CadoryxLighting Lighting { get; set; } = CadoryxLighting.Headlight;
    /// <summary>A fixed light casts shadows. A light that comes with the eye casts none that can be seen.</summary>
    public bool ShowShadows { get; set; }
    /// <summary>A ground under the model, which takes the shadows.</summary>
    public bool ShowGround { get; set; }
    /// <summary>A box is drawn around what is selected, and its size is told (2026-12-04).</summary>
    public bool ShowSelectionBounds { get; set; }

    internal void Normalize()
    {
        if (!Enum.IsDefined(Projection))
            Projection = CadoryxProjection.Isometric;
        if (!Enum.IsDefined(Lighting))
            Lighting = CadoryxLighting.Headlight;
        if (ViewCubeRotationDegrees is < 1 or > 180)
            ViewCubeRotationDegrees = 45;
    }
}

/// <summary>
/// Only Single is used: a plain click selects one thing, Ctrl+click toggles, Shift+click adds, Alt+click removes. Multiple (in which a
/// plain click toggled) and Window are kept for settings files that have them and read as Single (2026-12-04: a saved Multiple made
/// every plain click add to the selection, which the user took for a selection fault).
/// </summary>
public enum CadoryxSelectionMode
{
    Single,
    Multiple,
    Window
}

/// <summary>
/// Which mouse buttons orbit, pan and zoom the 3D view (2026-12-04, after FreeCAD's navigation styles). Cadoryx is the mapping the
/// program has always had: middle drag pans, right drag orbits. Blender and SolidWorks orbit with the middle button and pan or zoom
/// with Shift or Ctrl; FreeCad pans with the middle button and orbits with Shift and the right button.
/// </summary>
public enum CadoryxNavigationStyle
{
    Cadoryx,
    Blender,
    SolidWorks,
    FreeCad
}

public sealed class CadoryxInteractionSettings
{
    public CadoryxNavigationStyle NavigationStyle { get; set; } = CadoryxNavigationStyle.Cadoryx;
    public CadoryxSelectionMode SelectionMode { get; set; } = CadoryxSelectionMode.Single;
    public bool EnablePreselection { get; set; } = true;
    /// <summary>A selected body or instance gets the gizmo that moves and turns it (2026-12-04; the status bar switches it).</summary>
    public bool ShowMoveGizmo { get; set; } = true;
    public bool InvertOrbitVerticalAxis { get; set; }
    public bool InvertZoom { get; set; }
    public double OrbitSensitivity { get; set; } = 1.0;

    internal void Normalize()
    {
        SelectionMode = CadoryxSelectionMode.Single;
        if (!Enum.IsDefined(NavigationStyle))
            NavigationStyle = CadoryxNavigationStyle.Cadoryx;
        if (double.IsNaN(OrbitSensitivity) || double.IsInfinity(OrbitSensitivity))
            OrbitSensitivity = 1.0;
        OrbitSensitivity = Math.Clamp(OrbitSensitivity, 0.1, 5.0);
    }
}
