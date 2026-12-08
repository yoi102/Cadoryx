using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>Which messages of the log are also cards over the window (G7, 2026-12-09).</summary>
public sealed class NotificationPolicyTests
{
    private static readonly DateTimeOffset Start=new(2026,12,9,10,0,0,TimeSpan.FromHours(8));
    private static CadMessageEntry Entry(CadMessageLevel level,string text,string? source=null,double seconds=0)=>new(Start.AddSeconds(seconds),level,text,source);

    [Fact]
    public void ErrorsWarningsAndAnOpenedFileAreCardsTheRestStaysInTheMessages()
    {
        var policy=new CadNotificationPolicy();
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Error,"Cannot read the file.")));
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Warning,"Two faces were left open.")));
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Information,"Opened part.cadoryx","Open.Completed")));
        // The two lines at each start, a pipe started, the details of an import: only in the Messages panel.
        Assert.False(policy.PopsUp(Entry(CadMessageLevel.Information,"Workspace ready.","Cadoryx")));
        Assert.False(policy.PopsUp(Entry(CadMessageLevel.Information,"MCP pipe started.","Mcp")));
        Assert.False(policy.PopsUp(Entry(CadMessageLevel.Information,"Healed 3 edges.","IMPORT.STEP")));
    }

    [Fact]
    public void TheSameMessageAgainWithinAFewSecondsGivesNoSecondCard()
    {
        var policy=new CadNotificationPolicy();
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Error,"Select a face.")));
        Assert.False(policy.PopsUp(Entry(CadMessageLevel.Error,"Select a face.",seconds:1)));
        // Another text or another level is a new card; so is the same one after the pause.
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Error,"Select an edge.",seconds:2)));
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Warning,"Select an edge.",seconds:2.5)));
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Warning,"Select an edge.",seconds:2.5+CadNotificationPolicy.RepeatWindow.TotalSeconds)));
        // The notification smoke check shows its cards each time.
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Information,"Style","Notification.Smoke")));
        Assert.True(policy.PopsUp(Entry(CadMessageLevel.Information,"Style","Notification.Smoke",0.1)));
    }
}
