using System.Runtime.CompilerServices;

namespace Cadoryx.Ava.Views;

/// <summary>The drawing group of views: the main window makes each document's technical drawing window through <see cref="DrawingWindows"/>.</summary>
internal static class DrawingsRegistration
{
    [ModuleInitializer]
    internal static void Register()=>DrawingWindows.Create=document=>new TechnicalDrawingWindow(document);
}
