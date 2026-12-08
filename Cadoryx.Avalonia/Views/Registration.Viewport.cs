using System.Runtime.CompilerServices;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The 3D view group's views: a document is shown in its 3D view. The body edits of one body (the 3D view's menu and the ribbon's Body
/// group, 2026-12-08) are made by <see cref="BodyEditHost"/>, as Cadoryx.wpf/App.xaml.cs registers it.
/// </summary>
internal static class ViewportRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        ViewRegistry.Add<CadDocumentViewModel,ViewportView>();
        ServiceRegistry.Add(s=>s.AddSingleton<IBodyEditHost,BodyEditHost>());
    }
}
