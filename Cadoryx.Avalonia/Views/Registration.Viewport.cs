using System.Runtime.CompilerServices;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The 3D view group's views: a document is shown in its 3D view.</summary>
internal static class ViewportRegistration
{
    [ModuleInitializer]
    internal static void Register()=>ViewRegistry.Add<CadDocumentViewModel,ViewportView>();
}
