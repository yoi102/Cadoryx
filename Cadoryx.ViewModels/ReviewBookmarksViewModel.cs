using System.Collections.ObjectModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;
public partial class DocumentReviewViewModel
{
    public event EventHandler? CaptureCamerasRequested;
    public event EventHandler? RestoreCamerasRequested;
    [ObservableProperty] private string bookmarkName=R("ReviewBookmark");
    /// <summary>
    /// The name the box was given, not typed: a new bookmark is "Bookmark N" (2026-12-06: before, every bookmark was called
    /// "Bookmark" unless a name was typed, and the list filled with rows of the same name).
    /// </summary>
    private string autoBookmarkName=R("ReviewBookmark");
    private string NextBookmarkName()
    {
        var names=document.Session.Snapshot.ReviewBookmarks.Values.Select(b=>b.Name).ToHashSet();
        for(int n=names.Count+1;;n++){var name=R("ReviewBookmark")+" "+n;if(!names.Contains(name))return name;}
    }
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RestoreBookmarkCommand),nameof(DeleteBookmarkCommand))] private ReviewBookmark? selectedBookmark;
    public ObservableCollection<ReviewBookmark> BookmarkRows {get;}=[];
    private bool HasSelectedBookmark=>SelectedBookmark is not null;
    private static ReviewCamera Persist(CadCamera c)=>new(c.Eye,c.Target,c.Up,c.Aspect,c.Scale,c.FieldOfViewY,c.NearPlane,c.FarPlane,c.Perspective,c.AutoFitDepth);
    private static CadCamera Camera(ReviewCamera c)=>new(c.Eye,c.Target,c.Up,c.Aspect,c.Scale,c.FieldOfViewY,c.NearPlane,c.FarPlane,c.Perspective,c.AutoFitDepth);
    private void RefreshBookmarks()
    {
        var id=SelectedBookmark?.Id;BookmarkRows.Clear();
        foreach(var b in document.Session.Snapshot.ReviewBookmarks.Values.OrderBy(b=>b.Name))BookmarkRows.Add(b);
        SelectedBookmark=BookmarkRows.FirstOrDefault(b=>b.Id==id);
        if(BookmarkName==autoBookmarkName||string.IsNullOrWhiteSpace(BookmarkName))BookmarkName=autoBookmarkName=NextBookmarkName();
    }
    [RelayCommand] private async Task SaveBookmarkAsync()
    {
        try
        {
            CaptureCamerasRequested?.Invoke(this,EventArgs.Empty);
            if(document.Camera is not {} c)throw CadMessage.Failure("Ui.ViewportCameraUnavailable","Viewport camera is unavailable.");
            var b=new ReviewBookmark(Guid.NewGuid(),BookmarkName,Persist(c),SecondaryCamera is {} second?Persist(second):null,
                SplitView,Section.Enabled,(int)Section.Axis,Section.OffsetMm,Section.Reverse,Section.SlabThicknessMm,visibility.CaptureHidden(),visibility.CaptureIsolated());
            await ReviewEditAsync(new EditDocumentCommand(R("SaveBookmark"),s=>s with{ReviewBookmarks=s.ReviewBookmarks.Add(b.Id,b)}));
            SelectedBookmark=BookmarkRows.FirstOrDefault(x=>x.Id==b.Id);
            BookmarkName=autoBookmarkName=NextBookmarkName();
        }
        catch(Exception ex){ReviewStatus=CadMessageText.Of(ex);document.Report(ex);}
    }
    [RelayCommand(CanExecute=nameof(HasSelectedBookmark))] private void RestoreBookmark()
    {
        if(SelectedBookmark is not {} b)return;
        document.Camera=Camera(b.Primary);SecondaryCamera=b.Secondary is {} c?Camera(c):null;SplitView=b.SplitView;
        SectionEnabled=b.SectionEnabled;SectionAxis=(SectionAxis)b.SectionAxis;SectionOffsetMm=b.SectionOffsetMm;SectionReverse=b.SectionReverse;
        SlabEnabled=b.SlabThicknessMm.HasValue;SlabThicknessMm=b.SlabThicknessMm??10;
        visibility.Restore(b);ApplySection();RestoreCamerasRequested?.Invoke(this,EventArgs.Empty);
    }
    [RelayCommand(CanExecute=nameof(HasSelectedBookmark))] private async Task DeleteBookmarkAsync()
    {if(SelectedBookmark is {} b)await ReviewEditAsync(new EditDocumentCommand(R("Delete"),s=>s with{ReviewBookmarks=s.ReviewBookmarks.Remove(b.Id)}));}
}
