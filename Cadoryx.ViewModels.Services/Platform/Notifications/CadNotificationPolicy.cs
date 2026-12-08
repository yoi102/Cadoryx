namespace Cadoryx.ViewModels.Services.Platform.Notifications;

/// <summary>
/// Which messages of the log are also shown as a card over the window (G7, 2026-12-09). Every message but an import's details was a
/// card, the two lines of "workspace ready" at each start among them; now errors and warnings are, and of the information only the
/// card that a file has opened. The rest is in the Messages panel, with its time. The same message again within a few seconds (a
/// repeated refusal while the pointer moves) gives no second card.
/// </summary>
public sealed class CadNotificationPolicy
{
    public static readonly TimeSpan RepeatWindow=TimeSpan.FromSeconds(5);
    private readonly object gate=new();
    private CadMessageEntry? last;
    /// <summary>Whether <paramref name="entry"/> is shown as a card; remembers it to hold back the same one shortly after.</summary>
    public bool PopsUp(CadMessageEntry entry)
    {
        // The notification smoke check of the WPF application shows its cards on purpose, each level in each theme.
        if(entry.Source?.StartsWith("Notification.Smoke",StringComparison.Ordinal)==true)return true;
        bool shown=entry.Level is CadMessageLevel.Error or CadMessageLevel.Warning||entry.Source=="Open.Completed";
        if(!shown)return false;
        // The log is written from any thread.
        lock(gate)
        {
            bool repeated=last is {} previous&&previous.Level==entry.Level&&previous.Text==entry.Text&&entry.Timestamp-previous.Timestamp<RepeatWindow;
            last=entry;
            return !repeated;
        }
    }
}
