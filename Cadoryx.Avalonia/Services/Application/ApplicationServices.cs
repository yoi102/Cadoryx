using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Cadoryx.Ava.Localization;
using Cadoryx.Editor;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.Ava.Services.Application;

/// <summary>
/// Where the application keeps what belongs to the user: settings, layout, recent files, recovery and the asset cache — the same folders as
/// the WPF interface (Cadoryx.wpf/Services/Application/UserData.cs), so both read the same settings. Everything moves together into the
/// folder named in CADORYX_USER_DATA, so that a test or a portable copy never reads or writes the files of the installed application.
/// </summary>
public static class UserData
{
    private static string Root(Environment.SpecialFolder folder)=>Environment.GetEnvironmentVariable("CADORYX_USER_DATA") is {Length:>0} own?Path.GetFullPath(own):
        Path.Combine(Environment.GetFolderPath(folder),"Cadoryx");
    public static string Roaming=>Root(Environment.SpecialFolder.ApplicationData);
    public static string Local=>Root(Environment.SpecialFolder.LocalApplicationData);
}

/// <summary>The application settings in application-settings.json, written as the WPF interface writes them (source-generated JSON).</summary>
internal sealed class JsonApplicationSettingsStore : IApplicationSettingsStore
{
    private readonly string filePath=Path.Combine(UserData.Roaming,"application-settings.json");
    public CadoryxApplicationSettings Load()
    {
        if(!File.Exists(filePath))return CreateDefault();
        try
        {
            var settings=JsonSerializer.Deserialize(File.ReadAllText(filePath),ApplicationSettingsJson.Default.CadoryxApplicationSettings);
            if(settings is null)return CreateDefault();
            settings.Normalize();return settings;
        }
        catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException){return CreateDefault();}
    }
    public void Save(CadoryxApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        var directory=Path.GetDirectoryName(filePath);
        if(!string.IsNullOrWhiteSpace(directory))Directory.CreateDirectory(directory);
        var temporary=$"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary,JsonSerializer.Serialize(settings,ApplicationSettingsJson.Default.CadoryxApplicationSettings));
            File.Move(temporary,filePath,overwrite:true);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    private static CadoryxApplicationSettings CreateDefault(){var settings=CadoryxApplicationSettings.CreateDefault();settings.Normalize();return settings;}
}

/// <summary>The settings file's JSON: indented, default names, as the WPF store's reflection-based options write it.</summary>
[JsonSourceGenerationOptions(WriteIndented=true)]
[JsonSerializable(typeof(CadoryxApplicationSettings))]
internal sealed partial class ApplicationSettingsJson : JsonSerializerContext;

/// <summary>Switches the interface language: the threads' cultures, the resources of Cadoryx.Lang and every text of the interface.</summary>
internal sealed class ApplicationCultureService : IApplicationCultureService
{
    public void ChangeCulture(string language)=>Apply(new System.Globalization.CultureInfo(language));
    public void ChangeCulture(int lcid)=>Apply(new System.Globalization.CultureInfo(lcid));
    public int GetCurrentCultureLCID()=>Thread.CurrentThread.CurrentUICulture.LCID;
    private static void Apply(System.Globalization.CultureInfo culture)
    {
        Thread.CurrentThread.CurrentCulture=culture;Thread.CurrentThread.CurrentUICulture=culture;
        // Threads and async flows that did not run this call take the same culture (2026-11-30 in the WPF interface).
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture=culture;System.Globalization.CultureInfo.DefaultThreadCurrentUICulture=culture;
        Cadoryx.Lang.Strings.Strings.Culture=culture;
        // The panels refresh their rows right after this call and must read the new language; the texts of the views and the interface's
        // font for the language (Themes/UiFonts.cs) follow here.
        void Refresh(){Themes.UiFonts.Apply(culture);Localizer.Refresh();}
        if(Dispatcher.UIThread.CheckAccess())Refresh();else Dispatcher.UIThread.Post(Refresh);
    }
}

/// <summary>
/// Light or dark, and the accent colour: Fluent's theme variant and accent palette in place of the WPF interface's Material Design palette.
/// </summary>
internal sealed class ApplicationThemeService : IApplicationThemeService
{
    /// <summary>
    /// Raised after the theme changed, with whether it is dark. The WPF interface publishes a ThemeChangedEvent through MessagePipe for its
    /// dock's theme; nothing of the shared view models listens to it, and MessagePipe's open generic brokers cannot be made by the
    /// dependency container under NativeAOT, so this interface raises a plain event.
    /// </summary>
    public event EventHandler<bool>? ThemeChanged;
    private uint primary=0xFF2196F3,secondary=0xFF03A9F4;
    public bool IsDarkTheme=>Avalonia.Application.Current?.ActualThemeVariant==ThemeVariant.Dark;
    public uint PrimaryColor=>primary;
    public uint SecondaryColor=>secondary;
    public void ToggleThemeLightDark()=>ApplyThemeLightDark(!IsDarkTheme);
    public void ApplyThemeLightDark(bool isDarkTheme){SetVariant(isDarkTheme);ThemeChanged?.Invoke(this,isDarkTheme);}
    public void ApplyThemeColors(uint primaryColor,uint secondaryColor){SetColors(primaryColor,secondaryColor);ThemeChanged?.Invoke(this,IsDarkTheme);}
    public void ApplyTheme(bool isDarkTheme,uint primaryColor,uint secondaryColor)
    {SetVariant(isDarkTheme);SetColors(primaryColor,secondaryColor);ThemeChanged?.Invoke(this,isDarkTheme);}
    private static void SetVariant(bool dark){if(Avalonia.Application.Current is {} app)app.RequestedThemeVariant=dark?ThemeVariant.Dark:ThemeVariant.Light;}
    private void SetColors(uint primaryColor,uint secondaryColor)
    {
        primary=primaryColor;secondary=secondaryColor;
        if(Avalonia.Application.Current is not {} app)return;
        var accent=Color.FromUInt32(primaryColor);
        // Fluent reads its accent from SystemAccentColor and its shades.
        app.Resources["SystemAccentColor"]=accent;
        app.Resources["SystemAccentColorDark1"]=Shade(accent,-0.15);app.Resources["SystemAccentColorDark2"]=Shade(accent,-0.3);app.Resources["SystemAccentColorDark3"]=Shade(accent,-0.45);
        app.Resources["SystemAccentColorLight1"]=Shade(accent,0.15);app.Resources["SystemAccentColorLight2"]=Shade(accent,0.3);app.Resources["SystemAccentColorLight3"]=Shade(accent,0.45);
        app.Resources["CadoryxSecondaryBrush"]=new SolidColorBrush(Color.FromUInt32(secondaryColor));
        ApplyPalette(app,accent,Color.FromUInt32(secondaryColor));
    }
    /// <summary>
    /// The colours the WPF interface derives from its primary and secondary, for each theme (Themes/PrimaryPalette.cs): the primary as it
    /// stands on the theme's background (the flat buttons' text, the filled buttons, the outlines: CadoryxPrimaryBrush and
    /// AccentFillColorDefaultBrush), black or white on it, Fluent's accent buttons in them, a flat or outlined button on the pointer (its
    /// text colour at 16 %, as Material Design's flat and outlined buttons shade, and pressed at 38 %, with its ripple of the text colour at 26 % over the
    /// shade; a filled button pressed has the raised button's white ripple at 26 % over the primary), the darker primary of the main window's title bar, and the
    /// secondary as it stands on the background (MaterialDesign.Brush.Secondary: a flat secondary button's text, CadoryxThemeSecondaryBrush).
    /// </summary>
    internal static void ApplyPalette(Avalonia.Application app,Color accent,Color secondary)
    {
        foreach(var variant in new[]{ThemeVariant.Light,ThemeVariant.Dark})
        {
            if(!app.Resources.ThemeDictionaries.TryGetValue(variant,out var provider)||provider is not Avalonia.Controls.IResourceDictionary theme)continue;
            var ground=theme.TryGetValue("SolidBackgroundFillColorBaseBrush",out var value)&&value is ISolidColorBrush brush?brush.Color
                :variant==ThemeVariant.Dark?Color.Parse("#323232"):Color.Parse("#F1F1F1");
            var primary=Themes.PrimaryPalette.Adjusted(accent,ground);var on=Themes.PrimaryPalette.On(primary);
            theme["CadoryxPrimaryBrush"]=new SolidColorBrush(primary);
            theme["CadoryxOnPrimaryBrush"]=new SolidColorBrush(on);
            theme["AccentFillColorDefaultBrush"]=new SolidColorBrush(primary);
            theme["AccentButtonBackground"]=new SolidColorBrush(primary);
            theme["AccentButtonBackgroundPointerOver"]=new SolidColorBrush(primary);
            theme["AccentButtonBackgroundPressed"]=new SolidColorBrush(Themes.PrimaryPalette.Pressed(primary));
            theme["AccentButtonForeground"]=new SolidColorBrush(on);
            theme["AccentButtonForegroundPointerOver"]=new SolidColorBrush(on);
            theme["AccentButtonForegroundPressed"]=new SolidColorBrush(on);
            theme["CadoryxTitleBarBrush"]=new SolidColorBrush(Themes.PrimaryPalette.Darker(accent));
            theme["CadoryxPrimaryHoverBrush"]=new SolidColorBrush(primary,0.16);
            theme["CadoryxPrimaryPressedBrush"]=new SolidColorBrush(primary,Themes.PrimaryPalette.PressedOpacity);
            var shownSecondary=Themes.PrimaryPalette.Adjusted(secondary,ground);
            theme["CadoryxThemeSecondaryBrush"]=new SolidColorBrush(shownSecondary);
            theme["CadoryxThemeSecondaryHoverBrush"]=new SolidColorBrush(shownSecondary,0.16);
            theme["CadoryxThemeSecondaryPressedBrush"]=new SolidColorBrush(shownSecondary,Themes.PrimaryPalette.PressedOpacity);
        }
    }
    private static Color Shade(Color color,double amount)
    {
        byte Mix(byte c)=>(byte)Math.Clamp(amount<0?c*(1+amount):c+(255-c)*amount,0,255);
        return Color.FromArgb(color.A,Mix(color.R),Mix(color.G),Mix(color.B));
    }
}

/// <summary>Runs an action of a document session on the UI thread (the WPF interface's WpfSessionDispatcher).</summary>
public sealed class AvaloniaSessionDispatcher : ISessionDispatcher
{
    public Task InvokeAsync(Action action)
    {
        if(Dispatcher.UIThread.CheckAccess()){action();return Task.CompletedTask;}
        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }
}

/// <summary>Writes recovery checkpoints of the open documents every 30 seconds and saves on the interval set (Cadoryx.wpf/Services/Application/RecoveryHost.cs).</summary>
public sealed class RecoveryHost(DocumentRecoveryService recovery) : IDisposable
{
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(30)};
    private readonly CancellationTokenSource lifetime=new();
    private MainWindowViewModel? workspace;
    private Task tick=Task.CompletedTask;
    private DateTime lastAutoSave=DateTime.UtcNow;
    public void Start(MainWindowViewModel workspace)
    {
        this.workspace=workspace;
        recovery.Failed+=OnFailure;timer.Tick+=OnTick;timer.Start();
    }
    private void OnFailure(object? sender,Exception ex)=>Dispatcher.UIThread.Post(()=>workspace?.ReportRecoveryFailure(ex));
    private void OnTick(object? sender,EventArgs e){if(!tick.IsCompleted)return;tick=CheckpointAsync();}
    private async Task CheckpointAsync()
    {
        try{await recovery.CheckpointAllAsync(lifetime.Token);await AutoSaveAsync();}
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested){}
        catch(Exception ex){workspace?.ReportRecoveryFailure(ex);}
    }
    // G6: as Cadoryx.wpf/Services/Application/RecoveryHost.cs, documents that have a file are saved once the interval set in the settings has
    // passed; a check that could not save now tries again on the next tick.
    private async Task AutoSaveAsync()
    {
        if(workspace is null||workspace.AutoSaveMinutes<=0){lastAutoSave=DateTime.UtcNow;return;}
        if(lifetime.IsCancellationRequested||DateTime.UtcNow-lastAutoSave<TimeSpan.FromMinutes(workspace.AutoSaveMinutes))return;
        if(await workspace.AutoSaveAsync() is not null)lastAutoSave=DateTime.UtcNow;
    }
    private bool disposed;
    public async Task StopAsync(){timer.Stop();if(!disposed)lifetime.Cancel();await tick;await recovery.DrainAsync();}
    public void Dispose(){if(disposed)return;disposed=true;timer.Stop();timer.Tick-=OnTick;recovery.Failed-=OnFailure;lifetime.Cancel();lifetime.Dispose();}
}
