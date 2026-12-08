using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels.Settings;

public partial class ApplicationSettingsViewModel : ObservableObject
{
    private readonly IApplicationSettingsStore _settingsStore;
    private readonly Action<CadoryxApplicationSettings> _applySettings;

    public ApplicationSettingsViewModel(
        CadoryxApplicationSettings settings,
        IApplicationSettingsStore settingsStore,
        Action<CadoryxApplicationSettings> applySettings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _applySettings = applySettings ?? throw new ArgumentNullException(nameof(applySettings));

        var workingCopy = settings.Clone();
        General = new GeneralApplicationSettingsViewModel(workingCopy.General);
        Viewport = new ViewportApplicationSettingsViewModel(workingCopy.Viewport);
        Interaction = new InteractionApplicationSettingsViewModel(workingCopy.Interaction);
        RadialMenu = new RadialMenuApplicationSettingsViewModel(workingCopy.RadialMenu);
        Shortcuts = new ShortcutsApplicationSettingsViewModel(workingCopy.Shortcuts);
        Sections = [General, Viewport, Interaction, RadialMenu, Shortcuts];
        SelectedSection = Sections[0];
    }

    public GeneralApplicationSettingsViewModel General { get; }
    public ViewportApplicationSettingsViewModel Viewport { get; }
    public InteractionApplicationSettingsViewModel Interaction { get; }
    public RadialMenuApplicationSettingsViewModel RadialMenu { get; }
    public ShortcutsApplicationSettingsViewModel Shortcuts { get; }
    public IReadOnlyList<ApplicationSettingsSectionViewModel> Sections { get; }

    [ObservableProperty]
    public partial ApplicationSettingsSectionViewModel SelectedSection { get; set; }

    [ObservableProperty]
    public partial string? ValidationError { get; private set; }

    /// <summary>
    /// Opens on the page named by <paramref name="page"/>, the section's type name without "ApplicationSettingsViewModel" (2026-12-06:
    /// the start page says the navigation is set on the Interaction page, and its button opened the General page).
    /// </summary>
    public void ShowPage(string? page)
    {
        if (page is { Length: > 0 } && Sections.FirstOrDefault(s => s.GetType().Name == page + "ApplicationSettingsViewModel") is { } section)
            SelectedSection = section;
    }

    public bool TryApply()
    {
        var settings = CadoryxApplicationSettings.CreateDefault();
        foreach (var section in Sections)
        {
            if (section.TryApplyTo(settings))
                continue;

            SelectedSection = section;
            ValidationError = Strings.InvalidApplicationSettings;
            return false;
        }

        settings.Normalize();
        try
        {
            _settingsStore.Save(settings);
            _applySettings(settings);
            ValidationError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ValidationError=CadMessageText.Of(ex);
            return false;
        }
    }

    public void ResetToDefaults()
    {
        foreach (var section in Sections)
            section.ResetToDefaults();

        ValidationError = null;
    }
}

public abstract class ApplicationSettingsSectionViewModel : ObservableObject
{
    protected ApplicationSettingsSectionViewModel(string title) => Title = title;

    public string Title { get; }

    internal abstract bool TryApplyTo(CadoryxApplicationSettings settings);

    internal abstract void ResetToDefaults();
}

public sealed record ApplicationCultureOption(int Lcid, string DisplayName);
public sealed record NotificationAnchorOption(CadNotificationAnchor Anchor,string DisplayName);

public partial class GeneralApplicationSettingsViewModel : ApplicationSettingsSectionViewModel
{
    public GeneralApplicationSettingsViewModel(CadoryxGeneralSettings settings)
        : base(Strings.General)
    {
        CultureOptions =
        [
            new(1033, Strings.English),
            new(1041, Strings.Japanese),
            new(2052, Strings.Chinese)
        ];
        Load(settings);
    }

    public IReadOnlyList<ApplicationCultureOption> CultureOptions { get; }
    public IReadOnlyList<NotificationAnchorOption> NotificationAnchorOptions {get;}=
    [new(CadNotificationAnchor.ApplicationWindow,Strings.NotificationAnchorApplication),new(CadNotificationAnchor.WindowsDesktop,Strings.NotificationAnchorDesktop)];
    [ObservableProperty] public partial NotificationAnchorOption? SelectedNotificationAnchor {get;set;}

    [ObservableProperty] public partial bool IsDarkTheme { get; set; }
    [ObservableProperty] public partial bool ShowStartPage { get; set; }
    /// <summary>The unit and decimal places New gives a document, and how often documents with a file are saved (G6).</summary>
    public IReadOnlyList<DocumentUnitOption> NewDocumentUnitOptions => DocumentUnitOption.All;
    [ObservableProperty] public partial DocumentUnitOption? NewDocumentUnit { get; set; }
    [ObservableProperty] public partial double NewDocumentDecimalPlaces { get; set; } = 3;
    [ObservableProperty] public partial double AutoSaveMinutes { get; set; }
    [ObservableProperty] public partial uint PrimaryColor { get; set; } = 0xFF3F51B5;
    [ObservableProperty] public partial uint SecondaryColor { get; set; } = 0xFF03A9F4;
    [ObservableProperty] public partial ApplicationCultureOption? SelectedCulture { get; set; }
    [ObservableProperty] public partial bool EnableMcpServer { get; set; }
    public string EnableMcpServerLabel => Strings.ResourceManager.GetString("EnableMcpServer", Strings.Culture) ?? "Let external AI agents operate Cadoryx through MCP";
    public string McpServerHint => Strings.ResourceManager.GetString("McpServerHint", Strings.Culture) ?? "";
    /// <summary>Registers this installation's stdio server (Cadoryx.Mcp.exe) with Claude Code.</summary>
    public string McpStdioRegisterCommand => $"claude mcp add cadoryx -- \"{Path.Combine(AppContext.BaseDirectory, "Cadoryx.Mcp.exe")}\"";
    [ObservableProperty] public partial bool EnableMcpHttp { get; set; }
    [ObservableProperty] public partial double McpHttpPort { get; set; } = CadoryxGeneralSettings.DefaultMcpHttpPort;
    [ObservableProperty] public partial string McpHttpToken { get; set; } = "";
    public string EnableMcpHttpLabel => Strings.ResourceManager.GetString("EnableMcpHttp", Strings.Culture) ?? "Also serve MCP over HTTP on this computer (127.0.0.1)";
    public string McpHttpPortLabel => Strings.ResourceManager.GetString("McpHttpPort", Strings.Culture) ?? "HTTP port";
    public string RegenerateMcpTokenLabel => Strings.ResourceManager.GetString("RegenerateMcpToken", Strings.Culture) ?? "New access token";
    public string McpHttpUrl => $"http://127.0.0.1:{(int)McpHttpPort}/mcp";
    /// <summary>Registers the HTTP endpoint with Claude Code, access token included.</summary>
    public string McpHttpRegisterCommand =>
        $"claude mcp add --transport http cadoryx-http {McpHttpUrl} --header \"Authorization: Bearer {McpHttpToken}\"";
    /// <summary>
    /// The HTTP command as the settings show it: the access token hidden unless asked for (2026-12-01: it was shown in plain text).
    /// Copying takes the full command.
    /// </summary>
    public string McpHttpRegisterCommandShown =>
        ShowMcpToken || string.IsNullOrEmpty(McpHttpToken) ? McpHttpRegisterCommand : McpHttpRegisterCommand.Replace(McpHttpToken, new string('•', 12), StringComparison.Ordinal);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(McpHttpRegisterCommandShown))] public partial bool ShowMcpToken { get; set; }
    public string ShowMcpTokenLabel => Strings.ResourceManager.GetString("ShowMcpToken", Strings.Culture) ?? "Show the access token";
    public string CopyCommandLabel => Strings.ResourceManager.GetString("CopyCommand", Strings.Culture) ?? "Copy";
    partial void OnMcpHttpPortChanged(double value) { OnPropertyChanged(nameof(McpHttpUrl)); OnPropertyChanged(nameof(McpHttpRegisterCommand)); OnPropertyChanged(nameof(McpHttpRegisterCommandShown)); }
    partial void OnMcpHttpTokenChanged(string value) { OnPropertyChanged(nameof(McpHttpRegisterCommand)); OnPropertyChanged(nameof(McpHttpRegisterCommandShown)); }
    /// <summary>Replaces the HTTP access token; clients registered with the old one must be registered again.</summary>
    [RelayCommand] private void RegenerateMcpToken() => McpHttpToken = CadoryxGeneralSettings.NewMcpToken();

    internal override bool TryApplyTo(CadoryxApplicationSettings settings)
    {
        if (SelectedCulture is null || SelectedNotificationAnchor is null ||
            !double.IsFinite(McpHttpPort) || McpHttpPort != Math.Floor(McpHttpPort) || McpHttpPort is < 1024 or > 65535 ||
            NewDocumentUnit is null || !IsWhole(NewDocumentDecimalPlaces, 0, 12) || !IsWhole(AutoSaveMinutes, 0, CadoryxGeneralSettings.MaxAutoSaveMinutes))
            return false;

        settings.General.IsDarkTheme = IsDarkTheme;
        settings.General.ShowStartPage = ShowStartPage;
        settings.General.CultureLcid = SelectedCulture.Lcid;
        settings.General.PrimaryColor = PrimaryColor;
        settings.General.SecondaryColor = SecondaryColor;
        settings.General.NotificationAnchor = SelectedNotificationAnchor.Anchor;
        settings.General.EnableMcpServer = EnableMcpServer;
        settings.General.EnableMcpHttp = EnableMcpHttp;
        settings.General.McpHttpPort = (int)McpHttpPort;
        settings.General.McpHttpToken = McpHttpToken;
        settings.General.NewDocumentUnit = (int)NewDocumentUnit.Unit;
        settings.General.NewDocumentDecimalPlaces = (int)NewDocumentDecimalPlaces;
        settings.General.AutoSaveMinutes = (int)AutoSaveMinutes;
        return true;
    }
    private static bool IsWhole(double value, int min, int max) => double.IsFinite(value) && value == Math.Floor(value) && value >= min && value <= max;

    // Resetting keeps the access token: registered clients would otherwise stop working without a word.
    internal override void ResetToDefaults() => Load(new CadoryxGeneralSettings { McpHttpToken = McpHttpToken });

    private void Load(CadoryxGeneralSettings settings)
    {
        IsDarkTheme = settings.IsDarkTheme;
        ShowStartPage = settings.ShowStartPage;
        EnableMcpServer = settings.EnableMcpServer;
        EnableMcpHttp = settings.EnableMcpHttp;
        McpHttpPort = settings.McpHttpPort;
        McpHttpToken = string.IsNullOrWhiteSpace(settings.McpHttpToken) ? CadoryxGeneralSettings.NewMcpToken() : settings.McpHttpToken;
        PrimaryColor = settings.PrimaryColor;
        SecondaryColor = settings.SecondaryColor;
        NewDocumentUnit = NewDocumentUnitOptions.FirstOrDefault(o => (int)o.Unit == settings.NewDocumentUnit) ?? NewDocumentUnitOptions[0];
        NewDocumentDecimalPlaces = settings.NewDocumentDecimalPlaces;
        AutoSaveMinutes = settings.AutoSaveMinutes;
        SelectedNotificationAnchor=NotificationAnchorOptions.FirstOrDefault(o=>o.Anchor==settings.NotificationAnchor)??NotificationAnchorOptions[0];
        SelectedCulture = CultureOptions.FirstOrDefault(option => option.Lcid == settings.CultureLcid)
                          ?? CultureOptions[0];
    }

}

public sealed record ProjectionOption(CadoryxProjection Projection, string DisplayName);

public partial class ViewportApplicationSettingsViewModel : ApplicationSettingsSectionViewModel
{
    public ViewportApplicationSettingsViewModel(CadoryxViewportSettings settings)
        : base(Strings.Viewport)
    {
        ProjectionOptions =
        [
            new(CadoryxProjection.Isometric, Strings.Axonometric),
            new(CadoryxProjection.Orthographic, Strings.Orthographic),
            new(CadoryxProjection.Perspective, Strings.Perspective)
        ];
        Load(settings);
    }

    public IReadOnlyList<ProjectionOption> ProjectionOptions { get; }

    [ObservableProperty] public partial ProjectionOption? SelectedProjection { get; set; }
    [ObservableProperty] public partial bool ShowAxes { get; set; }
    [ObservableProperty] public partial bool ShowViewCube { get; set; }
    [ObservableProperty] public partial int ViewCubeRotationDegrees { get; set; }
    [ObservableProperty] public partial bool ShowFramesPerSecond { get; set; }
    [ObservableProperty] public partial bool IsAntialiasingEnabled { get; set; }

    internal override bool TryApplyTo(CadoryxApplicationSettings settings)
    {
        if (SelectedProjection is null || ViewCubeRotationDegrees is < 1 or > 180)
            return false;

        settings.Viewport.Projection = SelectedProjection.Projection;
        settings.Viewport.ShowAxes = ShowAxes;
        settings.Viewport.ShowViewCube = ShowViewCube;
        settings.Viewport.ViewCubeRotationDegrees = ViewCubeRotationDegrees;
        settings.Viewport.ShowFramesPerSecond = ShowFramesPerSecond;
        settings.Viewport.IsAntialiasingEnabled = IsAntialiasingEnabled;
        return true;
    }

    internal override void ResetToDefaults() => Load(new CadoryxViewportSettings());

    private void Load(CadoryxViewportSettings settings)
    {
        SelectedProjection = ProjectionOptions.First(option => option.Projection == settings.Projection);
        ShowAxes = settings.ShowAxes;
        ShowViewCube = settings.ShowViewCube;
        ViewCubeRotationDegrees = settings.ViewCubeRotationDegrees;
        ShowFramesPerSecond = settings.ShowFramesPerSecond;
        IsAntialiasingEnabled = settings.IsAntialiasingEnabled;
    }
}

/// <summary>A navigation style with its name and the sentence that says what its buttons do.</summary>
public sealed record NavigationStyleOption(CadoryxNavigationStyle Style, string DisplayName, string Hint);

public partial class InteractionApplicationSettingsViewModel : ApplicationSettingsSectionViewModel
{
    // There is no selection mode to choose (2026-12-04): a plain click selects one thing and the modifier keys add, toggle or remove,
    // which the page states in a hint. A left drag over empty space selects with a window.
    public InteractionApplicationSettingsViewModel(CadoryxInteractionSettings settings)
        : base(Strings.Interaction)
    {
        NavigationStyleOptions =
        [
            new(CadoryxNavigationStyle.Cadoryx, Strings.NavigationStyleCadoryx, Strings.NavigationStyleCadoryxHint),
            new(CadoryxNavigationStyle.Blender, Strings.NavigationStyleBlender, Strings.NavigationStyleBlenderHint),
            new(CadoryxNavigationStyle.SolidWorks, Strings.NavigationStyleSolidWorks, Strings.NavigationStyleSolidWorksHint),
            new(CadoryxNavigationStyle.FreeCad, Strings.NavigationStyleFreeCad, Strings.NavigationStyleFreeCadHint)
        ];
        Load(settings);
    }

    /// <summary>The navigation styles (2026-12-04): each says which button orbits, pans and zooms.</summary>
    public IReadOnlyList<NavigationStyleOption> NavigationStyleOptions { get; }
    [ObservableProperty] public partial NavigationStyleOption? SelectedNavigationStyle { get; set; }
    [ObservableProperty] public partial bool EnablePreselection { get; set; }
    [ObservableProperty] public partial bool InvertOrbitVerticalAxis { get; set; }
    [ObservableProperty] public partial bool InvertZoom { get; set; }
    [ObservableProperty] public partial double OrbitSensitivity { get; set; }

    internal override bool TryApplyTo(CadoryxApplicationSettings settings)
    {
        if (double.IsNaN(OrbitSensitivity) ||
            double.IsInfinity(OrbitSensitivity) ||
            OrbitSensitivity is < 0.1 or > 5.0 ||
            SelectedNavigationStyle is null)
            return false;

        settings.Interaction.NavigationStyle = SelectedNavigationStyle.Style;
        // Saving writes Single over a Multiple or Window an older version left in the file.
        settings.Interaction.SelectionMode = CadoryxSelectionMode.Single;
        settings.Interaction.EnablePreselection = EnablePreselection;
        settings.Interaction.InvertOrbitVerticalAxis = InvertOrbitVerticalAxis;
        settings.Interaction.InvertZoom = InvertZoom;
        settings.Interaction.OrbitSensitivity = OrbitSensitivity;
        return true;
    }

    internal override void ResetToDefaults() => Load(new CadoryxInteractionSettings());

    private void Load(CadoryxInteractionSettings settings)
    {
        SelectedNavigationStyle = NavigationStyleOptions.FirstOrDefault(option => option.Style == settings.NavigationStyle) ?? NavigationStyleOptions[0];
        EnablePreselection = settings.EnablePreselection;
        InvertOrbitVerticalAxis = settings.InvertOrbitVerticalAxis;
        InvertZoom = settings.InvertZoom;
        OrbitSensitivity = settings.OrbitSensitivity;
    }
}
