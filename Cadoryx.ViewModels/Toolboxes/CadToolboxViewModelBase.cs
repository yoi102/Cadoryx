using AvalonDock.Core;
using AvalonDock.Mvvm.CommunityToolkit;

namespace Cadoryx.ViewModels.Toolboxes;

public abstract class CadToolboxViewModelBase : ObservableToolboxBase
{
    protected CadToolboxViewModelBase(
        string contentId,
        string title,
        DockZone zone,
        string icon,
        bool isOpenByDefault = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Id = contentId;
        Title = title;
        ToolTipText = title;
        Zone = zone;
        Icon = icon;
        IsOpenByDefault = isOpenByDefault;
        DefaultZone = zone;
        DefaultOpen = isOpenByDefault;
        CanClose = false;
    }

    public string ContentId => Id;

    /// <summary>
    /// Where the panel docks and whether it is open in the default layout. Zone and IsOpenByDefault follow the user's
    /// arrangement once it is saved; "Reset window layout" returns to these.
    /// </summary>
    public DockZone DefaultZone { get; }
    public bool DefaultOpen { get; }

    /// <summary>The dock header follows a language change.</summary>
    protected void Retitle(string title) { Title = title; ToolTipText = title; }
}
