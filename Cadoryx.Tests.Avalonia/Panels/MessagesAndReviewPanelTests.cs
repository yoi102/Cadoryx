using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The messages and the review panel in the real main window (Cadoryx.wpf MessagesToolboxView and ReviewToolboxView/DocumentReviewView; WPF
/// tests: ShellWindowTests, HandFeelWindowTests, SimplerFlowsXamlTests): the log's lines, following new ones, clearing; the review tools of the
/// active document, or a line saying there is none; a section plane added from the panel opens the section view.
/// </summary>
public sealed class MessagesAndReviewPanelTests
{
    [AvaloniaFact]
    public async Task TheMessagesShowTheLogFollowNewLinesAndClear()
    {
        await using var session=await PanelSession.OpenAsync();
        session.Main.Messages.IsOpen=true;
        await PanelSession.Settle();
        var view=session.View<MessagesToolboxView>();
        var log=session.Services.GetRequiredService<ICadMessageLog>();
        var list=PanelSession.Named<ItemsControl>(view,"MessagesList");
        Assert.Same(session.Main.Messages.Messages,list.ItemsSource);
        Assert.Equal(log.Entries.Count,list.ItemCount);

        for(int i=0;i<80;i++)log.Add("Panel warning "+i,CadMessageLevel.Warning,"Test");
        await PanelSession.Settle(6);
        var scroll=PanelSession.Named<ScrollViewer>(view,"MessagesScroll");
        await PanelSession.Until(()=>scroll.Extent.Height>scroll.Viewport.Height&&scroll.Offset.Y>=scroll.Extent.Height-scroll.Viewport.Height-2,"the list to follow the last message");
        var level=Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("MessageLevelWarning",Cadoryx.Lang.Strings.Strings.Culture);
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==level);
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="Panel warning 79");

        await session.ClickAsync(PanelSession.Named<Button>(view,"ClearButton"));
        Assert.Empty(log.Entries);
        Assert.Equal(0,list.ItemCount);
    }

    [AvaloniaFact]
    public async Task TheReviewPanelShowsTheActiveDocumentsToolsAndOpensTheSectionView()
    {
        await using var session=await PanelSession.OpenAsync(withDocument:false);
        session.Main.Review.IsOpen=true;
        await PanelSession.Settle();
        var view=session.View<ReviewToolboxView>();
        Assert.Same(session.Main.Review,view.DataContext);
        Assert.True(PanelSession.Named<TextBlock>(view,"NoDocumentText").IsVisible);

        session.Main.NewCommand.Execute(null);
        await PanelSession.Until(()=>session.Main.ActiveDocument is not null,"a document");
        await PanelSession.Settle();
        // The start page has given way to the document: the panel shows its review.
        Assert.False(PanelSession.Named<TextBlock>(view,"NoDocumentText").IsVisible);
        var review=PanelSession.Named<DocumentReviewView>(view,"DocumentReview");
        Assert.Same(session.Document.Review,review.DataContext);
        Assert.True(review.IsEffectivelyVisible);
        var section=PanelSession.Named<Expander>(review,"SectionExpander");
        Assert.False(section.IsExpanded);
        Assert.False(PanelSession.Named<Button>(review,"ApplySectionButton").IsVisible);

        // "+ Z" adds a section plane and starts the section mode; the section view opens.
        var addZ=PanelSession.Named<WrapPanel>(review,"AddSectionPlaneButtons").Children.OfType<Button>().Single(b=>(string?)b.Content=="+ Z");
        Assert.Same(session.Document.Review.AddViewportSectionCommand,addZ.Command);
        addZ.Command!.Execute(addZ.CommandParameter);
        await PanelSession.Until(()=>session.Document.Review.IsViewportSection,"the section mode");
        await PanelSession.Settle();
        Assert.True(section.IsExpanded);
        Assert.NotEmpty(session.Document.Review.SectionPlanes);
    }
}
