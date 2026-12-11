using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Material.Icons.Avalonia;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Services.Notifications;

/// <summary>
/// Cards at the bottom right of the main window (or of the screen) for the messages of the log and for an operation running in the
/// background, as the WPF interface's CadNotificationService shows them: a coloured edge and icon per level, closed after 5 s (errors 10 s),
/// at most three at a time, and a running operation with its Cancel. The cards are in a window of their own that never takes the focus:
/// in the main window the native 3D view would draw over them.
/// </summary>
public sealed partial class CadNotificationService : ICadNotificationService,IDisposable
{
    private readonly ICadMessageLog log;
    private readonly CadNotificationPolicy policy=new();
    private readonly Dictionary<Border,DispatcherTimer> timers=[];
    private NotificationHostWindow? host;
    private bool disposed;
    internal CadNotificationAnchor Anchor {get;private set;}=CadNotificationAnchor.ApplicationWindow;
    internal Border? ActiveProgress {get;private set;}
    internal event Action<Border>? Shown;
    internal event Action<Exception>? Failed;
    public CadNotificationService(ICadMessageLog log){this.log=log;log.MessageAdded+=OnMessageAdded;}
    public void SetAnchor(CadNotificationAnchor anchor)
    {
        Anchor=Enum.IsDefined(anchor)?anchor:CadNotificationAnchor.ApplicationWindow;
        host?.SetAnchor(Anchor);
    }
    private void OnMessageAdded(object? sender,CadMessageEntry entry)
    {
        // Detailed exchange diagnostics remain in the log; one completion card summarizes the open.
        // Errors, warnings and the card that a file opened (G7, 2026-12-09); the rest is in the Messages panel. An import's details were already held back.
        if(!policy.PopsUp(entry))return;
        void Show()
        {
            try{if(!disposed)ShowMessage(entry);}
            catch(Exception ex){Trace.TraceError("Notification failed: {0}",ex);Failed?.Invoke(ex);} // Never recurse into the message log.
        }
        if(Dispatcher.UIThread.CheckAccess())Show();else Dispatcher.UIThread.Post(Show);
    }
    private void ShowMessage(CadMessageEntry entry)
    {
        bool success=entry.Source=="Open.Completed";
        var title=success?Strings.NotificationCompleted:entry.Level switch
            {CadMessageLevel.Error=>Strings.NotificationError,CadMessageLevel.Warning=>Strings.NotificationWarning,_=>Strings.NotificationInformation};
        var accent=Color.Parse(success?"#43B985":entry.Level switch{CadMessageLevel.Error=>"#E66D78",CadMessageLevel.Warning=>"#DDA647",_=>"#579FE8"});
        var icon=success?MaterialIconKind.CheckCircleOutline:entry.Level switch
            {CadMessageLevel.Error=>MaterialIconKind.AlertCircleOutline,CadMessageLevel.Warning=>MaterialIconKind.AlertOutline,_=>MaterialIconKind.InformationOutline};
        var card=Card(title,entry.Text,accent,icon,closable:true,out _,out _);
        Add(card,entry.Level==CadMessageLevel.Error?TimeSpan.FromSeconds(10):TimeSpan.FromSeconds(5));
    }
    public Task RunWithProgressAsync(Func<CancellationToken,Task> operation,string message,CancellationToken cancellationToken=default)=>
        Dispatcher.UIThread.CheckAccess()?RunAsync(operation,message,cancellationToken):Dispatcher.UIThread.InvokeAsync(()=>RunAsync(operation,message,cancellationToken));
    private async Task RunAsync(Func<CancellationToken,Task> operation,string message,CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        using var cancellation=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bool requested=false;
        var card=Card(Strings.NotificationBackgroundOpening,message,Color.FromRgb(87,159,232),MaterialIconKind.FolderOpenOutline,closable:false,out var text,out var cancel);
        RelayCommand? command=null;
        command=new RelayCommand(()=>
        {
            if(requested)return;requested=true;command!.NotifyCanExecuteChanged();
            text.Text=Strings.ProgressCancelling;cancellation.Cancel();
        },()=>!requested);
        cancel!.Command=command;
        Add(card,null);ActiveProgress=card;
        try{await operation(cancellation.Token);}
        finally{ActiveProgress=null;Remove(card);}
    }
    private Border Card(string title,string message,Color accent,MaterialIconKind kind,bool closable,out TextBlock messageText,out Button? cancel)
    {
        var accentBrush=new SolidColorBrush(accent);
        var grid=new Grid{ColumnDefinitions=new("28,*,28")};
        grid.Children.Add(new MaterialIcon{Kind=kind,Width=20,Height=20,Foreground=accentBrush,Margin=new(0,2,0,0),VerticalAlignment=VerticalAlignment.Top});
        var texts=new StackPanel{Margin=new(4,0,8,0)};Grid.SetColumn(texts,1);
        texts.Children.Add(new TextBlock{Text=title,FontWeight=FontWeight.SemiBold,FontSize=14,TextWrapping=TextWrapping.Wrap});
        messageText=new TextBlock{Text=message,Margin=new(0,6,0,0),FontSize=12,TextWrapping=TextWrapping.Wrap,MaxHeight=160,TextTrimming=TextTrimming.CharacterEllipsis};
        texts.Children.Add(messageText);
        cancel=null;
        if(!closable)
        {
            var working=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(0,10,0,0)};
            working.Children.Add(new ProgressBar{IsIndeterminate=true,Width=60,VerticalAlignment=VerticalAlignment.Center,Foreground=accentBrush});
            cancel=new Button{Content=Strings.Cancel,Margin=new(10,0,0,0),Padding=new(10,2),Height=28};
            // A flat button, as WPF's notification styles it (MaterialDesignFlatButton).
            cancel.Classes.Add("Flat");
            AutomationProperties.SetAutomationId(cancel,"NotificationCancelImport");
            working.Children.Add(cancel);texts.Children.Add(working);
        }
        grid.Children.Add(texts);
        var card=new Border{Width=360,CornerRadius=new(12),BorderThickness=new(1.5),BorderBrush=accentBrush,Padding=new(14),Child=grid,Margin=new(0,8,0,0)};
        card.Bind(Border.BackgroundProperty,card.GetResourceObservable("SolidBackgroundFillColorBaseBrush"));
        if(!closable)card.Classes.Add("working");
        if(closable)
        {
            var close=new Button{Width=26,Height=26,Padding=new(3),VerticalAlignment=VerticalAlignment.Top,Background=Brushes.Transparent,BorderThickness=new(0),
                Content=new MaterialIcon{Kind=MaterialIconKind.Close,Width=16,Height=16}};
            ToolTip.SetTip(close,Strings.Close);Grid.SetColumn(close,2);
            close.Click+=(_,_)=>Remove(card);
            grid.Children.Add(close);
        }
        return card;
    }
    private void Add(Border card,TimeSpan? duration)
    {
        host??=new NotificationHostWindow(Anchor,StopTimer);
        host.Add(card);Shown?.Invoke(card);
        if(duration is {} wait)
        {
            // A card the mouse is over waits (WPF: PauseOnHover).
            var timer=new DispatcherTimer{Interval=wait};
            timer.Tick+=(_,_)=>{if(card.IsPointerOver)return;StopTimer(card);Remove(card);};
            timers[card]=timer;
            timer.Start();
        }
    }
    private void StopTimer(Border card)
    {
        if(timers.Remove(card,out var timer))timer.Stop();
    }
    private void StopAllTimers()
    {
        foreach(var timer in timers.Values)timer.Stop();
        timers.Clear();
    }
    private void Remove(Border card){StopTimer(card);host?.Remove(card);}
    /// <summary>Closes every card but a running operation's.</summary>
    internal void CloseAll(){if(host is not null)foreach(var card in host.Cards.Where(c=>!ReferenceEquals(c,ActiveProgress)).ToArray())Remove(card);}
    public Task StopAsync(){Unsubscribe();StopAllTimers();host?.Close();host=null;return Task.CompletedTask;}
    private void Unsubscribe(){if(disposed)return;disposed=true;log.MessageAdded-=OnMessageAdded;}
    public void Dispose(){Unsubscribe();StopAllTimers();host?.Close();host=null;}

    /// <summary>A compact window that never takes the focus, kept at the bottom right of the main window's content or of the work area.</summary>
    private sealed partial class NotificationHostWindow : Window
    {
        private readonly StackPanel stack=new(){VerticalAlignment=VerticalAlignment.Bottom};
        private readonly Action<Border> onEvicted;
        private Window? trackedMain;
        private CadNotificationAnchor anchor;
        public IEnumerable<Border> Cards=>stack.Children.OfType<Border>();
        public NotificationHostWindow(CadNotificationAnchor anchor,Action<Border> onEvicted)
        {
            this.onEvicted=onEvicted;
            WindowDecorations=Avalonia.Controls.WindowDecorations.None;TransparencyLevelHint=[WindowTransparencyLevel.Transparent];Background=Brushes.Transparent;
            ShowActivated=false;ShowInTaskbar=false;Focusable=false;SizeToContent=SizeToContent.WidthAndHeight;CanResize=false;
            Content=stack;
            Opened+=(_,_)=>
            {
                if(TryGetPlatformHandle()?.Handle is {} hwnd and not 0)SetWindowLongPtr(hwnd,-20,GetWindowLongPtr(hwnd,-20)|0x08000000|0x80); // WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW
                Reposition();
            };
            SizeChanged+=(_,_)=>Reposition();
            Closed+=(_,_)=>DetachMain();
            SetAnchor(anchor);
        }
        private void DetachMain()
        {
            if(trackedMain is null)return;
            trackedMain.PositionChanged-=OnOwnerMoved;
            trackedMain.Resized-=OnOwnerResized;
            trackedMain=null;
        }
        public void SetAnchor(CadNotificationAnchor value)
        {
            anchor=value;Topmost=value==CadNotificationAnchor.WindowsDesktop;
            DetachMain();
            if(MainWindows.Main is {} main)
            {
                trackedMain=main;
                main.PositionChanged+=OnOwnerMoved;
                main.Resized+=OnOwnerResized;
            }
            Reposition();
        }
        private void OnOwnerMoved(object? sender,PixelPointEventArgs e)=>Reposition();
        private void OnOwnerResized(object? sender,WindowResizedEventArgs e)=>Reposition();
        public void Add(Border card)
        {
            // At most three; the oldest message goes, a running operation stays.
            while(stack.Children.Count>=3&&stack.Children.OfType<Border>().FirstOrDefault(c=>!c.Classes.Contains("working")) is {} oldest)
            {
                onEvicted(oldest);
                stack.Children.Remove(oldest);
            }
            stack.Children.Add(card);
            if(!IsVisible){if(anchor==CadNotificationAnchor.ApplicationWindow&&MainWindows.Main is {IsVisible:true} main)Show(main);else Show();}
            Reposition();
        }
        public void Remove(Border card){stack.Children.Remove(card);if(stack.Children.Count==0&&IsVisible)Hide();else Reposition();}
        private void Reposition()
        {
            if(!IsVisible)return;
            var main=MainWindows.Main;double scale=main?.RenderScaling??RenderScaling;
            PixelRect area;
            if(anchor==CadNotificationAnchor.ApplicationWindow&&main is {IsVisible:true}&&main.Content is Visual content&&content.PointToScreen(new Point()) is var origin)
                area=new(origin,PixelSize.FromSize(content.Bounds.Size,scale));
            else area=(main is null?Screens.Primary:Screens.ScreenFromWindow(main))?.WorkingArea??new PixelRect(0,0,1920,1040);
            var size=PixelSize.FromSize(Bounds.Size,scale);int margin=(int)(16*scale);
            Position=new(Math.Max(area.X+margin,area.Right-size.Width-margin),Math.Max(area.Y+margin,area.Bottom-size.Height-margin));
        }
        [LibraryImport("user32.dll",EntryPoint="GetWindowLongPtrW")]private static partial nint GetWindowLongPtr(nint hwnd,int index);
        [LibraryImport("user32.dll",EntryPoint="SetWindowLongPtrW")]private static partial nint SetWindowLongPtr(nint hwnd,int index,nint value);
    }
}
