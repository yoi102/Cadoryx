using System.Text.Json;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Xunit;

namespace Cadoryx.Tests.Viewport;

public sealed class RadialMenuSettingsTests
{
    [Fact]
    public void LegacyAndMalformedPagesNormalizeWithoutSharingArrays()
    {
        var legacy = JsonSerializer.Deserialize<CadoryxApplicationSettings>("{}")!;
        legacy.Normalize();
        Assert.True(legacy.RadialMenu.IsEnabled);
        Assert.Equal(8, legacy.RadialMenu.Middle.Length);
        Assert.Equal(8, legacy.RadialMenu.Alt.Length); // Old application settings had no Alt page.
        legacy.RadialMenu.Middle = [(CadoryxRadialAction)999, CadoryxRadialAction.Save];
        legacy.RadialMenu.Control = null!;
        legacy.RadialMenu.Alt = [(CadoryxRadialAction)999];
        legacy.Normalize();
        Assert.Equal(CadoryxRadialAction.None, legacy.RadialMenu.Middle[0]);
        Assert.Equal(CadoryxRadialAction.Save, legacy.RadialMenu.Middle[1]);
        Assert.Equal(8, legacy.RadialMenu.Control.Length);
        Assert.Equal(CadoryxRadialAction.None, legacy.RadialMenu.Alt[0]);
        Assert.Equal(8, legacy.RadialMenu.Alt.Length);
        var copy = legacy.Clone();
        copy.RadialMenu.Middle[1] = CadoryxRadialAction.Undo;
        Assert.Equal(CadoryxRadialAction.Save, legacy.RadialMenu.Middle[1]);
    }

    [Fact]
    public void EditingFourPagesDoesNotApplyUntilSavedAndResetRestoresDefaults()
    {
        var settings = new CadoryxApplicationSettings();
        var store = new Store();
        var vm = new ApplicationSettingsViewModel(settings, store, _ => { });
        vm.RadialMenu.IsEnabled = false;
        foreach (var page in vm.RadialMenu.Pages)
            page.Slots[0].SelectedAction = vm.RadialMenu.ActionOptions.Single(o => o.Action == CadoryxRadialAction.Cylinder);
        Assert.True(settings.RadialMenu.IsEnabled);
        Assert.True(vm.TryApply());
        var restored = store.Load(); restored.Normalize();
        Assert.False(restored.RadialMenu.IsEnabled);
        Assert.All(Enum.GetValues<CadoryxRadialPage>(), page => Assert.Equal(CadoryxRadialAction.Cylinder, restored.RadialMenu.Get(page)[0]));
        vm.ResetToDefaults(); Assert.True(vm.TryApply());
        Assert.True(store.Load().RadialMenu.IsEnabled);
        Assert.Equal(CadoryxRadialAction.Fit, store.Load().RadialMenu.Middle[0]);
    }

    /// <summary>
    /// 2026-12-05 (Blender's shading pie): the Alt page chooses the display mode. Settings saved with the page's former default
    /// follow the new one; a page the user arranged is kept.
    /// </summary>
    [Fact]
    public void TheAltPageChoosesTheDisplayModeAndSavedFormerDefaultsFollow()
    {
        var fresh = new CadoryxApplicationSettings();
        Assert.Equal(new[] { CadoryxRadialAction.Shaded, CadoryxRadialAction.Wireframe, CadoryxRadialAction.HiddenLine, CadoryxRadialAction.XRay,
            CadoryxRadialAction.Isolate, CadoryxRadialAction.Hide, CadoryxRadialAction.ShowAll, CadoryxRadialAction.Fit }, fresh.RadialMenu.Alt);
        // The other pages are as they were.
        Assert.Equal(CadoryxRadialAction.Fit, fresh.RadialMenu.Middle[0]); Assert.Equal(CadoryxRadialAction.Undo, fresh.RadialMenu.Shift[0]);
        Assert.Equal(CadoryxRadialAction.Box, fresh.RadialMenu.Control[0]);

        // Saved before: the former default, written out in full as the settings file has it.
        var store = new Store();
        var saved = new CadoryxApplicationSettings(); saved.RadialMenu.Alt = [.. CadoryxRadialMenuSettings.FormerAlt];
        store.Save(saved);
        var loaded = store.Load(); loaded.Normalize();
        Assert.Equal(fresh.RadialMenu.Alt, loaded.RadialMenu.Alt);
        // The array is the settings' own, not the one of the defaults it was taken from.
        loaded.RadialMenu.Alt[0] = CadoryxRadialAction.Save; Assert.Equal(CadoryxRadialAction.Shaded, new CadoryxApplicationSettings().RadialMenu.Alt[0]);

        // A page that differs from the former default in one place is the user's: kept as it is.
        saved.RadialMenu.Alt = [.. CadoryxRadialMenuSettings.FormerAlt]; saved.RadialMenu.Alt[7] = CadoryxRadialAction.Undo;
        store.Save(saved);
        loaded = store.Load(); loaded.Normalize();
        Assert.Equal(saved.RadialMenu.Alt, loaded.RadialMenu.Alt);
        // The numbers saved for the older actions keep their meaning: the new ones come after them.
        Assert.Equal(15, (int)CadoryxRadialAction.Cylinder); Assert.Equal(16, (int)CadoryxRadialAction.Shaded); Assert.Equal(19, (int)CadoryxRadialAction.XRay);
    }

    [Theory]
    [InlineData("en-US")][InlineData("zh-CN")][InlineData("ja-JP")]
    public void EveryActionHasANameOfItsOwnInEveryLanguage(string culture)
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(culture);
        try
        {
            var names = Enum.GetValues<CadoryxRadialAction>().ToDictionary(a => a, RadialMenuApplicationSettingsViewModel.Name);
            Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n.Value)));
            Assert.Equal(names.Count, names.Values.Distinct().Count());
            // The settings offer every action, the display modes among them.
            var vm = new ApplicationSettingsViewModel(new CadoryxApplicationSettings(), new Store(), _ => { });
            Assert.Equal(Enum.GetValues<CadoryxRadialAction>(), vm.RadialMenu.ActionOptions.Select(o => o.Action));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }

    private sealed class Store : IApplicationSettingsStore
    {
        private string json = "{}";
        public CadoryxApplicationSettings Load() => JsonSerializer.Deserialize<CadoryxApplicationSettings>(json)!;
        public void Save(CadoryxApplicationSettings settings) => json = JsonSerializer.Serialize(settings);
    }
}
