using Antelcat.I18N.WPF;
using Cadoryx.ViewModels.Services.Platform.Settings;
using System;
using System.Collections.Generic;
using System.Text;

namespace Cadoryx.wpf.Services.Application;

internal sealed class ApplicationCultureService : IApplicationCultureService
{
    public void ChangeCulture(string language)
    {
        var culture = new System.Globalization.CultureInfo(language);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        // Threads and async flows that did not run this call (2026-11-30: some labels stayed in the Windows language) take the same culture.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        I18NExtension.Culture = culture;
        // Also set here, after the extension (set before, it sees no change and the XAML texts stay): the panels refresh
        // their rows right after this call and must read the new language (2026-11-30).
        Cadoryx.Lang.Strings.Strings.Culture = culture;
        InterfaceLanguage.Apply(culture);
    }

    public void ChangeCulture(int lcid)
    {
        var culture = new System.Globalization.CultureInfo(lcid);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        // Threads and async flows that did not run this call (2026-11-30: some labels stayed in the Windows language) take the same culture.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        I18NExtension.Culture = culture;
        // Also set here, after the extension (set before, it sees no change and the XAML texts stay): the panels refresh
        // their rows right after this call and must read the new language (2026-11-30).
        Cadoryx.Lang.Strings.Strings.Culture = culture;
        InterfaceLanguage.Apply(culture);
    }

    public int GetCurrentCultureLCID()
    {
        return Thread.CurrentThread.CurrentUICulture.LCID;
    }

}
