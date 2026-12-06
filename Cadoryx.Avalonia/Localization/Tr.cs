using Avalonia;
using Avalonia.Markup.Xaml;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Ava.Localization;

/// <summary>
/// The interface texts in the current language, as the WPF interface's I18N markup extension gives them: a text follows a change of
/// language at once. Reads the same resources (Cadoryx.Lang's Strings) and raises <see cref="Changed"/> when the language changes.
/// </summary>
public static class Localizer
{
    /// <summary>Raised on the UI thread after <see cref="Strings.Culture"/> has changed.</summary>
    public static event EventHandler? Changed;
    public static string Get(string key)=>Strings.ResourceManager.GetString(key,Strings.Culture)??key;
    public static void Refresh()=>Changed?.Invoke(null,EventArgs.Empty);
}

/// <summary>The text of a resource key, kept in the current language.</summary>
public sealed class LocalizedText(string key) : IObservable<string>
{
    public IDisposable Subscribe(IObserver<string> observer)
    {
        void OnChanged(object? sender,EventArgs e)=>observer.OnNext(Localizer.Get(key));
        Localizer.Changed+=OnChanged;
        observer.OnNext(Localizer.Get(key));
        return new Unsubscriber(()=>Localizer.Changed-=OnChanged);
    }
    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        private Action? dispose=dispose;
        public void Dispose(){Interlocked.Exchange(ref dispose,null)?.Invoke();}
    }
}

/// <summary>
/// <c>{l:Tr {x:Static r:LangKeys.Name}}</c>: the text of a key of Cadoryx.Lang, in the current language. The key is checked when the
/// XAML is compiled (x:Static on the generated LangKeys), as in the WPF interface's <c>{I18N {x:Static r:LangKeys.Name}}</c>.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension(){}
    public TrExtension(string key)=>Key=key;
    public string Key {get;set;}="";
    public override object ProvideValue(IServiceProvider serviceProvider)=>new LocalizedText(Key).ToBinding();
}
