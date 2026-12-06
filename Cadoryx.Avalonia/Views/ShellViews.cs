using Avalonia.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>Where the technical drawing window comes from: the drawing group of views sets it (it opens per document).</summary>
public static class DrawingWindows
{
    public static Func<CadDocumentViewModel,Window?>? Create {get;set;}
}
