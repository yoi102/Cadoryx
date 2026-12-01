using AvalonDock.Core;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>
/// Document-wide review tools (exact inspection, interference, section view, engineering dimensions, review bookmarks).
/// They act on the whole document rather than on the current selection, so they live in their own pane instead of
/// Properties. The tools themselves are the active document's <see cref="DocumentReviewViewModel"/>.
/// </summary>
public partial class ReviewToolboxViewModel:CadToolboxViewModelBase
{
    private CadDocumentViewModel? document;
    public DocumentReviewViewModel? Review=>document?.Review;
    public bool HasDocument=>document is not null;
    public ReviewToolboxViewModel(IToolboxIconProvider iconProvider):base("toolbox.review",Strings.ReviewPanel,DockZone.RightTop,"",false)
    {
        ArgumentNullException.ThrowIfNull(iconProvider);
        Icon=iconProvider.Review;
    }
    public void Bind(CadDocumentViewModel? value)
    {
        document=value;
        OnPropertyChanged(nameof(Review));OnPropertyChanged(nameof(HasDocument));
    }
    public void RefreshLanguage(){Title=Strings.ReviewPanel;ToolTipText=Title;}
}
