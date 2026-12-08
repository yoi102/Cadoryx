using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// The start page (2026-12-04, user: "软件打开时候应该是开始导航的…而不是直接一个空的3d的document"; as FreeCAD's start page and Blender's
/// splash screen): a new document, a file to open and the recent files, shown in place of the documents while none is open.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>No document is open: the start page stands where the documents are.</summary>
    public bool IsStartPageVisible=>Documents.Count==0&&!IsShuttingDown;

    /// <summary>
    /// The program opens on the start page; off, it opens with an empty document, as it did before. Saved when changed. Either
    /// way the start page shows whenever no document is open.
    /// </summary>
    public bool ShowStartPage
    {
        get=>_applicationSettings.General.ShowStartPage;
        set
        {
            if(value==_applicationSettings.General.ShowStartPage)return;
            _applicationSettings.General.ShowStartPage=value;
            _applicationSettingsStore.Save(_applicationSettings);
            OnPropertyChanged();
        }
    }

    /// <summary>How the mouse turns, moves and zooms the 3D view in the chosen navigation style.</summary>
    public IReadOnlyList<InputHint> StartNavigationHints=>ViewportInputHints.Navigation(_applicationSettings.Interaction.NavigationStyle);
    /// <summary>The heading of those hints, with the name of the navigation style.</summary>
    public string StartNavigationTitle=>string.Format(Strings.StartPageNavigationFormat,
        Strings.ResourceManager.GetString("NavigationStyle"+_applicationSettings.Interaction.NavigationStyle,Strings.Culture)??_applicationSettings.Interaction.NavigationStyle.ToString());

    // The settings or the language changed: what the start page shows of them is read anew.
    private void RaiseStartPage()
    {
        OnPropertyChanged(nameof(ShowStartPage));OnPropertyChanged(nameof(NewDocumentUnit));OnPropertyChanged(nameof(StartNavigationHints));OnPropertyChanged(nameof(StartNavigationTitle));
    }
}
