using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Shapes=Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AvalonDock.Core;
using Cadoryx.Ava.Localization;
using Cadoryx.Ava.Services.Toolboxes;
using Cadoryx.Lang;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// The side panels around the documents, as the WPF interface's AvalonDock ToggleDockingManager shows the same model
/// (<see cref="IDockLayoutService"/>): six zones (left top and bottom, right top and bottom, bottom left and right) with one panel open per
/// zone, a strip of buttons on each side that open and close them (left: left top, left bottom and, at its foot, bottom left; right:
/// right top, right bottom and bottom right), the side columns running the full height and the bottom panels under the documents only
/// (the "SidesFullHeight" priority). A panel is moved to another zone by dragging its button or its header onto the zone (a section of a
/// strip, or the half of an open column or of the bottom row), as AvalonDock's drag overlay does, or with its button's menu, which also
/// hides it. Columns and rows are resized with splitters and kept by <see cref="State"/>.
/// </summary>
public sealed class ToggleDockHost : UserControl
{
    public static readonly StyledProperty<Control?> DocumentsProperty=AvaloniaProperty.Register<ToggleDockHost,Control?>(nameof(Documents));
    /// <summary>What stands between the side panels: the document tabs.</summary>
    public Control? Documents {get=>GetValue(DocumentsProperty);set=>SetValue(DocumentsProperty,value);}
    public double ButtonSize {get;set;}=28;
    public double DefaultDockWidth {get;set;}=280;
    public double DefaultDockHeight {get;set;}=160;

    private static readonly DockZone[] AllZones=[DockZone.LeftTop,DockZone.LeftBottom,DockZone.RightTop,DockZone.RightBottom,DockZone.BottomLeft,DockZone.BottomRight];
    private readonly Panel host=new();
    private readonly Grid root=new();
    private readonly Grid leftColumn=new(),rightColumn=new(),centre=new(),bottomRow=new();
    private readonly Dictionary<DockZone,StackPanel> bars=[];
    private readonly Dictionary<DockZone,ContentControl> panes=[];
    private readonly Dictionary<DockZone,TextBlock> titles=[];
    private readonly Dictionary<DockZone,Border> frames=[];
    private readonly Dictionary<DockZone,DockPanel> headers=[];
    private readonly ContentControl documentsPresenter=new();
    private readonly Border documentsFrame;
    private Control? leftStrip,rightStrip,leftSeparator,rightSeparator;
    private IDockLayoutService? layout;
    private List<IToolbox> toolboxes=[];
    private readonly HashSet<IToolbox> hidden=[];
    private bool arranging;

    public ToggleDockHost()
    {
        foreach(var zone in AllZones)
        {
            bars[zone]=new StackPanel{Orientation=Orientation.Vertical,Spacing=2};
            AutomationProperties.SetAutomationId(bars[zone],"ToggleDockBar_"+zone);
            // The header in the docking theme's colours of a panel's caption (Themes/Panels.axaml: DockHeader, DockTitle, DockGlyph), darker
            // or brighter while the panel has the focus, as AvalonDock's active panel; the title in the theme's plain 12 px.
            var title=new TextBlock{FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new(8,0),Classes={"DockTitle"}};
            titles[zone]=title;
            var close=new Button{Content=new Shapes.Path{Data=StreamGeometry.Parse("M0,0 L8,8 M8,0 L0,8"),StrokeThickness=1.4,Width=8,Height=8,Classes={"DockGlyph"}},
                Padding=new(6),Background=Brushes.Transparent,BorderThickness=new(0),VerticalAlignment=VerticalAlignment.Center};
            var captured=zone;
            close.Click+=(_,_)=>{if(OpenIn(captured) is {} open)open.IsOpen=false;};
            ToolTip.SetTip(close,Localizer.Get("Close"));
            var header=new DockPanel{Height=28,Classes={"DockHeader"}};
            AutomationProperties.SetAutomationId(header,"ToggleDockHeader_"+zone);
            DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);header.Children.Add(title);
            headers[zone]=header;
            // The header drags its panel (the close button takes its own press).
            header.PointerPressed+=(_,e)=>{if(OpenIn(captured) is {} open)Press(e,open,header);};
            header.PointerMoved+=OnPressMoved;
            header.PointerReleased+=(_,e)=>{if(ReferenceEquals(e.Pointer.Captured,header))e.Pointer.Capture(null);ForgetPress();};
            header.PointerCaptureLost+=(_,_)=>ForgetPress();
            var pane=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            panes[zone]=pane;
            var body=new DockPanel();DockPanel.SetDock(header,Dock.Top);body.Children.Add(header);body.Children.Add(pane);
            // A card on the window's background, as the WPF docking theme draws its panels (an edge, rounded corners, a gap between two).
            var frame=Card(body,clip:true);frame.IsVisible=false;
            // The side button of the panel that has the focus is drawn in the docking theme's accent (AvalonDock's IsAnchorableFocused).
            frame.PropertyChanged+=(_,e)=>{if(e.Property==IsKeyboardFocusWithinProperty)ShowFocused();};
            frames[zone]=frame;
        }
        documentsPresenter.HorizontalContentAlignment=HorizontalAlignment.Stretch;documentsPresenter.VerticalContentAlignment=VerticalAlignment.Stretch;
        // The documents are a card as the panels are, with the same edge and gaps (the WPF docking theme's document pane; 2026-12-08: they
        // stood on the window's background).
        // Not clipped: the 3D view in it is a window of its own, which no clip reaches.
        documentsFrame=Card(documentsPresenter,clip:false);
        AutomationProperties.SetAutomationId(documentsFrame,"DocumentsCard");
        // The drop zones are drawn over the panels while a panel is dragged; the pointer goes through them to what is under it.
        host.Children.Add(root);host.Children.Add(dropLayer);
        Content=host;
        // Every point of the host is a place a drag passes over (the gaps of the strips too), so the host hears it.
        Background=Brushes.Transparent;
        DragDrop.SetAllowDrop(this,true);
        AddHandler(DragDrop.DragEnterEvent,OnDragOver);
        AddHandler(DragDrop.DragOverEvent,OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent,OnDragLeave);
        AddHandler(DragDrop.DropEvent,OnDrop);
    }

    /// <summary>
    /// A card on the window's background, as the WPF docking theme draws its panels and its documents (an edge, rounded corners, a gap
    /// between two), in the docking theme's colours (App.axaml); its class DockFrame gives the header in it the colours of the focus.
    /// </summary>
    private static Border Card(Control child,bool clip)
    {
        var card=new Border{Child=child,ClipToBounds=clip,BorderThickness=new(1),CornerRadius=new(4),Margin=new(1),Classes={"DockFrame"}};
        card.Bind(Border.BackgroundProperty,card.GetResourceObservable("CadoryxPanelBackgroundBrush"));
        card.Bind(Border.BorderBrushProperty,card.GetResourceObservable("CadoryxPanelBorderBrush"));
        return card;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==DocumentsProperty)documentsPresenter.Content=Documents;
    }

    /// <summary>The side panels of <paramref name="service"/>; called once, with the window's layout service.</summary>
    public void Attach(IDockLayoutService service)
    {
        Detach();
        layout=service;
        toolboxes=[..service.Anchorables.OfType<IToolbox>()];
        foreach(var toolbox in toolboxes)if(toolbox is INotifyPropertyChanged observable)observable.PropertyChanged+=OnToolboxChanged;
        // One panel per zone: of the panels open by default in a zone, the first stays open.
        foreach(var zone in AllZones)foreach(var extra in toolboxes.Where(t=>t.Zone==zone&&t.IsOpen).Skip(1).ToList())extra.IsOpen=false;
        Build();
    }
    /// <summary>Detaches from the layout service and its toolboxes when the host window closes.</summary>
    public void Detach()
    {
        foreach(var toolbox in toolboxes)if(toolbox is INotifyPropertyChanged observable)observable.PropertyChanged-=OnToolboxChanged;
        toolboxes=[];
        layout=null;
    }

    private IToolbox? OpenIn(DockZone zone)=>toolboxes.FirstOrDefault(t=>t.Zone==zone&&t.IsOpen&&!hidden.Contains(t));

    private void OnToolboxChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(sender is not IToolbox toolbox||arranging)return;
        if(e.PropertyName==nameof(IToolbox.IsOpen))
        {
            if(toolbox.IsOpen)
            {
                hidden.Remove(toolbox);
                arranging=true;
                try{foreach(var other in toolboxes.Where(t=>!ReferenceEquals(t,toolbox)&&t.Zone==toolbox.Zone&&t.IsOpen))other.IsOpen=false;}
                finally{arranging=false;}
            }
            Refresh();
        }
        else if(e.PropertyName is nameof(IToolbox.Zone) or nameof(IDockable.Title))Build();
    }

    /// <summary>Moves a panel to another zone, open there; a panel put on its own zone opens (AvalonDock's MoveAnchorableToZone).</summary>
    public void MoveTo(IToolbox toolbox,DockZone zone)
    {
        if(toolbox.Zone==zone){toolbox.IsOpen=true;return;}
        arranging=true;
        try{toolbox.Zone=zone;foreach(var other in toolboxes.Where(t=>!ReferenceEquals(t,toolbox)&&t.Zone==zone&&t.IsOpen))other.IsOpen=false;}
        finally{arranging=false;}
        toolbox.IsOpen=true;Build();LayoutChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Puts a panel's button away (AvalonDock's Hide); "Show hidden panels" brings it back.</summary>
    public void Hide(IToolbox toolbox){hidden.Add(toolbox);toolbox.IsOpen=false;Build();LayoutChanged?.Invoke(this,EventArgs.Empty);}
    public void ShowHidden(){foreach(var toolbox in hidden.ToList())hidden.Remove(toolbox);Build();LayoutChanged?.Invoke(this,EventArgs.Empty);}
    /// <summary>Raised when a panel moved, was hidden, or a column or row was resized.</summary>
    public event EventHandler? LayoutChanged;
    /// <summary>Whether the strips of the side buttons show (they are put away while the 3D view has the whole window).</summary>
    public bool StripsVisible {get=>stripsVisible;set{stripsVisible=value;Build();}}
    private bool stripsVisible=true;

    private double leftWidth=double.NaN,rightWidth=double.NaN,bottomHeight=double.NaN;
    private double leftSplit=0.6,rightSplit=0.5,bottomSplit=0.5;

    private void Build()
    {
        if(layout is null)return;
        foreach(var zone in AllZones)
        {
            var bar=bars[zone];bar.Children.Clear();
            foreach(var toolbox in toolboxes.Where(t=>t.Zone==zone&&!hidden.Contains(t)))bar.Children.Add(SideButton(toolbox));
        }
        root.Children.Clear();root.ColumnDefinitions.Clear();root.RowDefinitions.Clear();
        // Left strip | left column | splitter | centre | splitter | right column | right strip
        root.ColumnDefinitions.Add(new(GridLength.Auto));
        root.ColumnDefinitions.Add(new(new GridLength(double.IsNaN(leftWidth)?DefaultDockWidth:leftWidth)){MinWidth=0});
        root.ColumnDefinitions.Add(new(GridLength.Auto));
        root.ColumnDefinitions.Add(new(1,GridUnitType.Star){MinWidth=120});
        root.ColumnDefinitions.Add(new(GridLength.Auto));
        root.ColumnDefinitions.Add(new(new GridLength(double.IsNaN(rightWidth)?DefaultDockWidth:rightWidth)){MinWidth=0});
        root.ColumnDefinitions.Add(new(GridLength.Auto));

        Control leftRule=Separator(),rightRule=Separator();
        var leftStrip=Strip([bars[DockZone.LeftTop],leftRule,bars[DockZone.LeftBottom]],bars[DockZone.BottomLeft],true);
        var rightStrip=Strip([bars[DockZone.RightTop],rightRule,bars[DockZone.RightBottom]],bars[DockZone.BottomRight],false);
        // Kept for the drop zones of a dragged panel: a strip's sections part at its rule.
        this.leftStrip=leftStrip;this.rightStrip=rightStrip;leftSeparator=leftRule;rightSeparator=rightRule;
        Grid.SetColumn(leftStrip,0);Grid.SetColumn(rightStrip,6);
        leftStrip.IsVisible=rightStrip.IsVisible=stripsVisible;

        BuildSide(leftColumn,DockZone.LeftTop,DockZone.LeftBottom,leftSplit,true);
        BuildSide(rightColumn,DockZone.RightTop,DockZone.RightBottom,rightSplit,false);
        Grid.SetColumn(leftColumn,1);Grid.SetColumn(rightColumn,5);
        var leftSplitter=ColumnSplitter();Grid.SetColumn(leftSplitter,2);
        var rightSplitter=ColumnSplitter();Grid.SetColumn(rightSplitter,4);

        centre.Children.Clear();centre.RowDefinitions.Clear();
        centre.RowDefinitions.Add(new(1,GridUnitType.Star){MinHeight=80});
        centre.RowDefinitions.Add(new(GridLength.Auto));
        centre.RowDefinitions.Add(new(new GridLength(double.IsNaN(bottomHeight)?DefaultDockHeight:bottomHeight)));
        if(documentsFrame.Parent is Panel previous)previous.Children.Remove(documentsFrame);
        centre.Children.Add(documentsFrame);
        var rowSplitter=new GridSplitter{ResizeDirection=GridResizeDirection.Rows,Height=4,Background=Brushes.Transparent};
        Grid.SetRow(rowSplitter,1);centre.Children.Add(rowSplitter);
        BuildBottom();Grid.SetRow(bottomRow,2);centre.Children.Add(bottomRow);
        Grid.SetColumn(centre,3);

        root.Children.Add(leftStrip);root.Children.Add(leftColumn);root.Children.Add(leftSplitter);root.Children.Add(centre);
        root.Children.Add(rightSplitter);root.Children.Add(rightColumn);root.Children.Add(rightStrip);
        leftSplitter.DragCompleted+=(_,_)=>{leftWidth=root.ColumnDefinitions[1].ActualWidth;LayoutChanged?.Invoke(this,EventArgs.Empty);};
        rightSplitter.DragCompleted+=(_,_)=>{rightWidth=root.ColumnDefinitions[5].ActualWidth;LayoutChanged?.Invoke(this,EventArgs.Empty);};
        rowSplitter.DragCompleted+=(_,_)=>{bottomHeight=centre.RowDefinitions[2].ActualHeight;LayoutChanged?.Invoke(this,EventArgs.Empty);};
        Refresh();
    }

    private Control Strip(Control[] top,Control bottom,bool left)
    {
        var strip=new DockPanel{Width=ButtonSize+10,Margin=new(2,2,2,2)};
        // The bars are kept across rebuilds: each leaves the strip it was in before it joins the new one.
        Detach(bottom);foreach(var part in top)Detach(part);
        DockPanel.SetDock(bottom,Dock.Bottom);strip.Children.Add(bottom);
        if(left)
        {
            var more=new Button{Content="…",Padding=new(0),Width=ButtonSize,HorizontalContentAlignment=HorizontalAlignment.Center,Background=Brushes.Transparent,BorderThickness=new(0)};
            ToolTip.SetTip(more,DockTexts.ShowHidden);
            AutomationProperties.SetAutomationId(more,"ToggleDockShowHidden");
            more.Click+=(_,_)=>ShowHidden();
            more.Bind(IsVisibleProperty,new HiddenCount(this));
            DockPanel.SetDock(more,Dock.Bottom);strip.Children.Add(more);
        }
        var stack=new StackPanel{Spacing=2};
        foreach(var part in top)stack.Children.Add(part);
        strip.Children.Add(stack);
        return strip;
    }
    private sealed class HiddenCount(ToggleDockHost host) : IObservable<bool>
    {
        public IDisposable Subscribe(IObserver<bool> observer)
        {
            void Changed(object? sender,EventArgs e)=>observer.OnNext(host.hidden.Count>0);
            host.LayoutChanged+=Changed;observer.OnNext(host.hidden.Count>0);
            return new Disposer(()=>host.LayoutChanged-=Changed);
        }
    }
    private sealed class Disposer(Action dispose) : IDisposable{public void Dispose()=>dispose();}
    private static Control Separator()=>new Shapes.Rectangle{Height=1,Margin=new(4,4),Fill=Brushes.Gray,Opacity=0.5};
    private static GridSplitter ColumnSplitter()=>new(){ResizeDirection=GridResizeDirection.Columns,Width=4,Background=Brushes.Transparent};

    private void BuildSide(Grid column,DockZone top,DockZone bottom,double split,bool left)
    {
        column.Children.Clear();column.RowDefinitions.Clear();
        column.RowDefinitions.Add(new(split,GridUnitType.Star));
        column.RowDefinitions.Add(new(GridLength.Auto));
        column.RowDefinitions.Add(new(1-split,GridUnitType.Star));
        Detach(frames[top]);Detach(frames[bottom]);
        Grid.SetRow(frames[top],0);Grid.SetRow(frames[bottom],2);
        var splitter=new GridSplitter{ResizeDirection=GridResizeDirection.Rows,Height=4,Background=Brushes.Transparent};
        Grid.SetRow(splitter,1);
        splitter.DragCompleted+=(_,_)=>
        {
            double a=column.RowDefinitions[0].ActualHeight,b=column.RowDefinitions[2].ActualHeight;
            if(a+b<=0)return;
            if(left)leftSplit=a/(a+b);else rightSplit=a/(a+b);
            LayoutChanged?.Invoke(this,EventArgs.Empty);
        };
        column.Children.Add(frames[top]);column.Children.Add(splitter);column.Children.Add(frames[bottom]);
    }
    private void BuildBottom()
    {
        bottomRow.Children.Clear();bottomRow.ColumnDefinitions.Clear();
        bottomRow.ColumnDefinitions.Add(new(bottomSplit,GridUnitType.Star));
        bottomRow.ColumnDefinitions.Add(new(GridLength.Auto));
        bottomRow.ColumnDefinitions.Add(new(1-bottomSplit,GridUnitType.Star));
        Detach(frames[DockZone.BottomLeft]);Detach(frames[DockZone.BottomRight]);
        Grid.SetColumn(frames[DockZone.BottomLeft],0);Grid.SetColumn(frames[DockZone.BottomRight],2);
        var splitter=new GridSplitter{ResizeDirection=GridResizeDirection.Columns,Width=4,Background=Brushes.Transparent};
        Grid.SetColumn(splitter,1);
        splitter.DragCompleted+=(_,_)=>
        {
            double a=bottomRow.ColumnDefinitions[0].ActualWidth,b=bottomRow.ColumnDefinitions[2].ActualWidth;
            if(a+b>0){bottomSplit=a/(a+b);LayoutChanged?.Invoke(this,EventArgs.Empty);}
        };
        bottomRow.Children.Add(frames[DockZone.BottomLeft]);bottomRow.Children.Add(splitter);bottomRow.Children.Add(frames[DockZone.BottomRight]);
    }
    private static void Detach(Control control){if(control.Parent is Panel panel)panel.Children.Remove(control);}

    /// <summary>Shows the open panel of every zone and sizes the columns and the bottom row to what is open.</summary>
    private void Refresh()
    {
        if(layout is null||root.ColumnDefinitions.Count<7)return;
        foreach(var zone in AllZones)
        {
            var open=OpenIn(zone);
            frames[zone].IsVisible=open is not null;
            panes[zone].Content=open;
            titles[zone].Text=open?.Title??"";
            if(open is not null)AutomationProperties.SetAutomationId(frames[zone],(open as ViewModels.Toolboxes.CadToolboxViewModelBase)?.ContentId??open.Id);
            foreach(var button in bars[zone].Children.OfType<ToggleButton>())button.IsChecked=button.Tag is IToolbox t&&t.IsOpen&&!hidden.Contains(t);
        }
        ShowFocused();
        bool leftOpen=frames[DockZone.LeftTop].IsVisible||frames[DockZone.LeftBottom].IsVisible;
        bool rightOpen=frames[DockZone.RightTop].IsVisible||frames[DockZone.RightBottom].IsVisible;
        bool bottomOpen=frames[DockZone.BottomLeft].IsVisible||frames[DockZone.BottomRight].IsVisible;
        root.ColumnDefinitions[1].Width=leftOpen?new GridLength(double.IsNaN(leftWidth)?DefaultDockWidth:leftWidth):new GridLength(0);
        root.ColumnDefinitions[5].Width=rightOpen?new GridLength(double.IsNaN(rightWidth)?DefaultDockWidth:rightWidth):new GridLength(0);
        root.Children.OfType<GridSplitter>().ToList().ForEach(s=>s.IsVisible=Grid.GetColumn(s)==2?leftOpen:rightOpen);
        leftColumn.IsVisible=leftOpen;rightColumn.IsVisible=rightOpen;
        // Of two zones of a side only the open ones share it.
        SetShare(leftColumn,frames[DockZone.LeftTop].IsVisible,frames[DockZone.LeftBottom].IsVisible,leftSplit);
        SetShare(rightColumn,frames[DockZone.RightTop].IsVisible,frames[DockZone.RightBottom].IsVisible,rightSplit);
        centre.RowDefinitions[2].Height=bottomOpen?new GridLength(double.IsNaN(bottomHeight)?DefaultDockHeight:bottomHeight):new GridLength(0);
        centre.Children.OfType<GridSplitter>().First().IsVisible=bottomOpen;
        bottomRow.IsVisible=bottomOpen;
        bool bothBottom=frames[DockZone.BottomLeft].IsVisible&&frames[DockZone.BottomRight].IsVisible;
        bottomRow.ColumnDefinitions[0].Width=frames[DockZone.BottomLeft].IsVisible?new GridLength(bothBottom?bottomSplit:1,GridUnitType.Star):new GridLength(0);
        bottomRow.ColumnDefinitions[2].Width=frames[DockZone.BottomRight].IsVisible?new GridLength(bothBottom?1-bottomSplit:1,GridUnitType.Star):new GridLength(0);
        bottomRow.Children.OfType<GridSplitter>().First().IsVisible=bothBottom;
    }
    /// <summary>Marks the side button of the open panel that has the keyboard focus (class focused).</summary>
    private void ShowFocused()
    {
        foreach(var zone in AllZones)
        {
            var open=OpenIn(zone);bool focused=open is not null&&frames[zone].IsKeyboardFocusWithin;
            foreach(var button in bars[zone].Children.OfType<ToggleButton>())button.Classes.Set("focused",focused&&ReferenceEquals(button.Tag,open));
        }
    }
    private static void SetShare(Grid column,bool top,bool bottom,double split)
    {
        column.RowDefinitions[0].Height=top?new GridLength(bottom?split:1,GridUnitType.Star):new GridLength(0);
        column.RowDefinitions[2].Height=bottom?new GridLength(top?1-split:1,GridUnitType.Star):new GridLength(0);
        column.Children.OfType<GridSplitter>().First().IsVisible=top&&bottom;
    }

    private ToggleButton SideButton(IToolbox toolbox)
    {
        var icon=new Shapes.Path{Width=18,Height=18,Stretch=Stretch.Uniform,StrokeThickness=1.1,StrokeLineCap=PenLineCap.Round,StrokeJoin=PenLineJoin.Round,
            HorizontalAlignment=HorizontalAlignment.Center,Data=(toolbox.Icon as ToolboxIcon)?.Geometry};
        var label=new TextBlock{FontSize=11,LineHeight=13,Margin=new(0,4,0,0),HorizontalAlignment=HorizontalAlignment.Center,TextAlignment=TextAlignment.Center};
        var title=toolbox.Title??"";
        label.Text=SideLabel.Text(title);
        // A turned label has neither margin nor alignment of its own: the turned box (which clips) moves its child by them without turning
        // the move, so the label's gap to the icon and its centring pushed its last letters out of the box (2026-12-08: "Mode", "Propertie"
        // in the published application's pictures). The box keeps the gap and is centred in the button.
        if(!SideLabel.Upright(title)){label.HorizontalAlignment=HorizontalAlignment.Left;label.Margin=default;}
        Control labelHost=SideLabel.Upright(title)?label:new LayoutTransformControl{LayoutTransform=new RotateTransform(90),Child=label,
            HorizontalAlignment=HorizontalAlignment.Center,Margin=new(0,4,0,0)};
        var content=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
        content.Children.Add(icon);content.Children.Add(labelHost);
        // Drawn as the WPF interface's ToggleDockButton in the docking theme's colours (Themes/Panels.axaml, DockSideButton): grey, framed
        // while its panel is open, in the accent while its panel has the focus (class focused); not Fluent's filled toggle.
        var button=new ToggleButton{Content=content,Tag=toolbox,Padding=new(3,5,3,6),Width=ButtonSize+6,HorizontalAlignment=HorizontalAlignment.Center,
            HorizontalContentAlignment=HorizontalAlignment.Center,Background=Brushes.Transparent,BorderThickness=new(0),CornerRadius=new(4),
            IsChecked=toolbox.IsOpen&&!hidden.Contains(toolbox),Classes={"DockSideButton"}};
        // The icon in the text colour its template gives the content, as the label takes it.
        icon.Bind(Shapes.Shape.StrokeProperty,icon.GetObservable(TextElement.ForegroundProperty));
        ToolTip.SetTip(button,toolbox.ToolTipText??title);
        AutomationProperties.SetAutomationId(button,"ToggleDockButton_"+((toolbox as ViewModels.Toolboxes.CadToolboxViewModelBase)?.ContentId??toolbox.Id));
        AutomationProperties.SetName(button,title);
        button.Click+=(_,_)=>
        {
            // The release that ends a drag of the button is no click (AvalonDock's ToggleDockButton.OnClick).
            if(ReferenceEquals(draggedButton,button)){draggedButton=null;button.IsChecked=toolbox.IsOpen&&!hidden.Contains(toolbox);return;}
            toolbox.IsOpen=!toolbox.IsOpen;button.IsChecked=toolbox.IsOpen;
        };
        // Dragged further than a click moves, the button drags its panel to another zone. The button takes the press for its click
        // (and the pointer with it), so its press and release are heard though handled.
        button.AddHandler(PointerPressedEvent,(_,e)=>{draggedButton=null;Press(e,toolbox,button);},RoutingStrategies.Bubble,handledEventsToo:true);
        button.PointerMoved+=OnPressMoved;
        button.AddHandler(PointerReleasedEvent,(_,_)=>ForgetPress(),RoutingStrategies.Bubble,handledEventsToo:true);
        var menu=new ContextMenu();
        foreach(var zone in AllZones)
        {
            var item=new MenuItem{Header=DockTexts.MoveTo(zone),IsEnabled=zone!=toolbox.Zone};
            var target=zone;item.Click+=(_,_)=>MoveTo(toolbox,target);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var hide=new MenuItem{Header=DockTexts.Hide};hide.Click+=(_,_)=>Hide(toolbox);menu.Items.Add(hide);
        button.ContextMenu=menu;
        return button;
    }

    // ---- Dragging a panel to another zone (AvalonDock's ToggleDockButton and ToggleDockDragOverlay) ----

    /// <summary>What a drag of a panel carries: the panel itself, in the process only.</summary>
    internal static readonly DataFormat<IToolbox> DragFormat=DataFormat.CreateInProcessFormat<IToolbox>("Cadoryx.ToggleDockPanel");
    /// <summary>How far the pointer moves with the button down before a panel is dragged (the system's least drag distance).</summary>
    private const double DragDistance=4;
    /// <summary>A zone a dragged panel can be dropped on, in the host's coordinates: a section of a strip, or a half of an open column or row.</summary>
    internal readonly record struct DropTarget(Rect Rect,DockZone Zone,bool OnPanel);
    private (Point Start,IToolbox Toolbox,PointerPressedEventArgs Press,Control Source)? press;
    private ToggleButton? draggedButton;
    private readonly Canvas dropLayer=new(){IsHitTestVisible=false,IsVisible=false};
    private readonly List<(DropTarget Target,Border Visual,TextBlock? Label)> dropVisuals=[];
    private Border? ghost;
    private IToolbox? dropShownFor,dragging;
    /// <summary>Raised when a drag of a panel starts (the headless platform has no drag source to carry it on).</summary>
    internal event EventHandler<IToolbox>? DragStarted;
    /// <summary>Whether the drop zones are shown (a panel is dragged over the host).</summary>
    internal bool ShowsDropZones=>dropLayer.IsVisible;
    /// <summary>The zone under the dragged panel, outlined more strongly than the others; null when it is over none.</summary>
    internal DropTarget? HoveredTarget {get;private set;}
    internal Canvas DropLayer=>dropLayer;
    internal Control Header(DockZone zone)=>headers[zone];

    private void Press(PointerPressedEventArgs e,IToolbox toolbox,Control source)
    {
        var point=e.GetCurrentPoint(this);
        if(!point.Properties.IsLeftButtonPressed){press=null;return;}
        press=(point.Position,toolbox,e,source);
        // A header takes the pointer so that it hears the moves outside it; a button has taken it for its click already.
        if(source is not ToggleButton)e.Pointer.Capture(source);
    }
    private void ForgetPress()=>press=null;
    private void OnPressMoved(object? sender,PointerEventArgs e)
    {
        if(press is not {} pressed)return;
        var point=e.GetCurrentPoint(this);
        if(!point.Properties.IsLeftButtonPressed){press=null;return;}
        if(Math.Abs(point.Position.X-pressed.Start.X)<DragDistance&&Math.Abs(point.Position.Y-pressed.Start.Y)<DragDistance)return;
        press=null;
        if(pressed.Source is ToggleButton button)draggedButton=button;
        _=DragAsync(pressed.Press,pressed.Toolbox);
    }
    private async Task DragAsync(PointerPressedEventArgs pressed,IToolbox toolbox)
    {
        var transfer=new DataTransfer();
        transfer.Add(DataTransferItem.Create(DragFormat,toolbox));
        dragging=toolbox;ShowDropZones(toolbox);
        DragStarted?.Invoke(this,toolbox);
        try{await DragDrop.DoDragDropAsync(pressed,transfer,DragDropEffects.Move);}
        finally{dragging=null;HideDropZones();}
    }

    private void OnDragOver(object? sender,DragEventArgs e)
    {
        if(e.DataTransfer.TryGetValue(DragFormat) is not {} toolbox)return;
        ShowDropZones(toolbox);
        var at=e.GetPosition(this);
        var target=TargetAt(at);
        Hover(target,at);
        e.DragEffects=target is null?DragDropEffects.None:DragDropEffects.Move;
        e.Handled=true;
    }
    private void OnDragLeave(object? sender,DragEventArgs e)
    {
        if(!e.DataTransfer.Contains(DragFormat))return;
        Hover(null,null);
        // A drag that did not start here (none but the tests') ends for the host when it leaves it.
        if(dragging is null&&!new Rect(Bounds.Size).Contains(e.GetPosition(this)))HideDropZones();
    }
    private void OnDrop(object? sender,DragEventArgs e)
    {
        if(e.DataTransfer.TryGetValue(DragFormat) is not {} toolbox)return;
        var target=TargetAt(e.GetPosition(this));
        HideDropZones();
        e.DragEffects=target is null?DragDropEffects.None:DragDropEffects.Move;
        e.Handled=true;
        if(target is {} drop)MoveTo(toolbox,drop.Zone);
    }

    /// <summary>
    /// Where a dragged panel can go, as AvalonDock's overlay has them: each strip in three sections (above its separator, below it, and its
    /// foot), and each open side column in its two zones (at the splitter between them, or halfway) and the open bottom row in its two.
    /// The documents between them are no zone: the 3D view is a window of its own there, which nothing can be drawn over.
    /// </summary>
    internal IReadOnlyList<DropTarget> DropTargets()
    {
        var targets=new List<DropTarget>();
        Rect? RectOf(Control? control)=>control is {IsEffectivelyVisible:true}&&control.TranslatePoint(default,this) is {} at?new Rect(at,control.Bounds.Size):null;
        void Sections(Control? strip,Control? separator,Control foot,DockZone top,DockZone bottom,DockZone footZone)
        {
            if(RectOf(strip) is not {} s||s.Height<3*ButtonSize)return;
            // Each section at least a button high: the foot as high as its buttons, the rule where the side's two parts meet.
            double footTop=Math.Max(s.Top+2*ButtonSize,RectOf(foot) is {Height:>0} f?Math.Min(f.Top,s.Bottom-ButtonSize):s.Bottom-ButtonSize);
            double split=Math.Clamp(RectOf(separator)?.Center.Y??s.Top+(footTop-s.Top)/2,s.Top+ButtonSize,footTop-ButtonSize);
            targets.Add(new(new Rect(s.X,s.Top,s.Width,split-s.Top),top,false));
            targets.Add(new(new Rect(s.X,split,s.Width,footTop-split),bottom,false));
            targets.Add(new(new Rect(s.X,footTop,s.Width,s.Bottom-footTop),footZone,false));
        }
        void Halves(Panel area,DockZone first,DockZone second,bool across)
        {
            if(!area.IsVisible||RectOf(area) is not {Width:>=1,Height:>=1} a)return;
            bool both=frames[first].IsVisible&&frames[second].IsVisible;
            var splitter=both?RectOf(area.Children.OfType<GridSplitter>().FirstOrDefault()):null;
            if(across)
            {
                double split=splitter?.Center.X??a.X+a.Width/2;
                targets.Add(new(new Rect(a.X,a.Y,split-a.X,a.Height),first,true));
                targets.Add(new(new Rect(split,a.Y,a.Right-split,a.Height),second,true));
            }
            else
            {
                double split=splitter?.Center.Y??a.Y+a.Height/2;
                targets.Add(new(new Rect(a.X,a.Y,a.Width,split-a.Y),first,true));
                targets.Add(new(new Rect(a.X,split,a.Width,a.Bottom-split),second,true));
            }
        }
        if(stripsVisible)
        {
            Sections(leftStrip,leftSeparator,bars[DockZone.BottomLeft],DockZone.LeftTop,DockZone.LeftBottom,DockZone.BottomLeft);
            Sections(rightStrip,rightSeparator,bars[DockZone.BottomRight],DockZone.RightTop,DockZone.RightBottom,DockZone.BottomRight);
        }
        Halves(leftColumn,DockZone.LeftTop,DockZone.LeftBottom,false);
        Halves(rightColumn,DockZone.RightTop,DockZone.RightBottom,false);
        Halves(bottomRow,DockZone.BottomLeft,DockZone.BottomRight,true);
        return targets;
    }
    private DropTarget? TargetAt(Point point)
    {
        foreach(var target in dropVisuals.Count>0?dropVisuals.Select(v=>v.Target):DropTargets())
            if(target.Rect.Contains(point))return target;
        return null;
    }

    private static readonly IBrush ZoneFill=new SolidColorBrush(Color.FromArgb(0x30,0x00,0x7A,0xCC)),ZoneHoverFill=new SolidColorBrush(Color.FromArgb(0x60,0x00,0x7A,0xCC)),
        ZoneStroke=new SolidColorBrush(Color.FromArgb(0x80,0x00,0x7A,0xCC)),ZoneLabel=new SolidColorBrush(Color.FromArgb(0x99,0x00,0x7A,0xCC)),
        ZoneHoverLabel=new SolidColorBrush(Color.FromArgb(0xCC,0x00,0x7A,0xCC)),GhostFill=new SolidColorBrush(Color.FromArgb(0xC0,0x00,0x7A,0xCC));
    /// <summary>
    /// Shows where <paramref name="toolbox"/> can be dropped, as AvalonDock's overlay draws it: the zones of the open columns and row
    /// always, with their names; a strip's section when the panel is over it; the panel's name beside the pointer.
    /// </summary>
    private void ShowDropZones(IToolbox toolbox)
    {
        if(ReferenceEquals(dropShownFor,toolbox)&&dropLayer.IsVisible)return;
        HideDropZones();
        dropShownFor=toolbox;
        foreach(var target in DropTargets())
        {
            var label=target.OnPanel?new TextBlock{Text=DockTexts.Zone(target.Zone),FontSize=14,Foreground=ZoneLabel,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap}:null;
            var inset=target.OnPanel?2:1;
            var visual=new Border{Width=Math.Max(0,target.Rect.Width-2*inset),Height=Math.Max(0,target.Rect.Height-2*inset),CornerRadius=new(target.OnPanel?4:2),
                Background=ZoneFill,BorderBrush=ZoneStroke,BorderThickness=new(1.5),Child=label,IsVisible=target.OnPanel};
            AutomationProperties.SetAutomationId(visual,$"ToggleDockDropZone_{target.Zone}_{(target.OnPanel?"Panel":"Strip")}");
            Canvas.SetLeft(visual,target.Rect.X+inset);Canvas.SetTop(visual,target.Rect.Y+inset);
            dropLayer.Children.Add(visual);dropVisuals.Add((target,visual,label));
        }
        ghost=new Border{Background=GhostFill,CornerRadius=new(3),Padding=new(6,2),IsVisible=false,
            Child=new TextBlock{Text=toolbox.Title??"",Foreground=Brushes.White,FontSize=12}};
        dropLayer.Children.Add(ghost);
        dropLayer.IsVisible=true;
    }
    private void Hover(DropTarget? target,Point? pointer)
    {
        HoveredTarget=target;
        foreach(var (zone,visual,label) in dropVisuals)
        {
            bool over=target is {} hovered&&hovered==zone;
            visual.Background=over?ZoneHoverFill:ZoneFill;
            if(!zone.OnPanel)visual.IsVisible=over;
            if(label is not null)label.Foreground=over?ZoneHoverLabel:ZoneLabel;
        }
        if(ghost is null)return;
        ghost.IsVisible=pointer is not null;
        if(pointer is {} at){Canvas.SetLeft(ghost,at.X+12);Canvas.SetTop(ghost,at.Y-10);}
    }
    private void HideDropZones()
    {
        dropLayer.IsVisible=false;dropLayer.Children.Clear();dropVisuals.Clear();
        ghost=null;dropShownFor=null;HoveredTarget=null;
    }

    /// <summary>The arrangement of the panels, for the layout file: each panel's zone and whether it is open, and the sizes.</summary>
    public DockLayoutState State=>new()
    {
        Zones=toolboxes.ToDictionary(Key,t=>t.Zone.ToString()),
        Open=toolboxes.ToDictionary(Key,t=>t.IsOpen),
        Hidden=[..hidden.Select(Key)],
        LeftWidth=double.IsNaN(leftWidth)?null:leftWidth,RightWidth=double.IsNaN(rightWidth)?null:rightWidth,BottomHeight=double.IsNaN(bottomHeight)?null:bottomHeight,
        LeftSplit=leftSplit,RightSplit=rightSplit,BottomSplit=bottomSplit
    };
    /// <summary>Puts the panels where <paramref name="state"/> has them.</summary>
    public void Restore(DockLayoutState state)
    {
        arranging=true;
        try
        {
            foreach(var toolbox in toolboxes)
            {
                if(state.Zones.TryGetValue(Key(toolbox),out var zone)&&Enum.TryParse<DockZone>(zone,out var parsed))toolbox.Zone=parsed;
                if(state.Open.TryGetValue(Key(toolbox),out var open))toolbox.IsOpen=open;
            }
            hidden.Clear();foreach(var toolbox in toolboxes.Where(t=>state.Hidden.Contains(Key(t))))hidden.Add(toolbox);
            foreach(var zone in AllZones)foreach(var extra in toolboxes.Where(t=>t.Zone==zone&&t.IsOpen).Skip(1).ToList())extra.IsOpen=false;
        }
        finally{arranging=false;}
        leftWidth=state.LeftWidth??double.NaN;rightWidth=state.RightWidth??double.NaN;bottomHeight=state.BottomHeight??double.NaN;
        leftSplit=Math.Clamp(state.LeftSplit,0.1,0.9);rightSplit=Math.Clamp(state.RightSplit,0.1,0.9);bottomSplit=Math.Clamp(state.BottomSplit,0.1,0.9);
        Build();
    }
    /// <summary>"Reset window layout": every panel in the zone it was made for, the default ones open, the default sizes; the model tree taller than the properties.</summary>
    public void Reset()
    {
        arranging=true;
        try
        {
            hidden.Clear();
            foreach(var toolbox in toolboxes.OfType<ViewModels.Toolboxes.CadToolboxViewModelBase>()){toolbox.Zone=toolbox.DefaultZone;toolbox.IsOpen=false;}
            foreach(var toolbox in toolboxes.OfType<ViewModels.Toolboxes.CadToolboxViewModelBase>().Where(t=>t.DefaultOpen))
                if(!toolboxes.Any(t=>t.Zone==toolbox.Zone&&t.IsOpen))toolbox.IsOpen=true;
            foreach(var toolbox in toolboxes.OfType<ViewModels.Toolboxes.CadToolboxViewModelBase>())toolbox.IsOpenByDefault=toolbox.DefaultOpen;
        }
        finally{arranging=false;}
        leftWidth=rightWidth=bottomHeight=double.NaN;leftSplit=0.6;rightSplit=0.5;bottomSplit=0.5;
        Build();LayoutChanged?.Invoke(this,EventArgs.Empty);
    }
    private static string Key(IToolbox toolbox)=>(toolbox as ViewModels.Toolboxes.CadToolboxViewModelBase)?.ContentId??toolbox.Id??toolbox.Title??"";
}

/// <summary>The panels' arrangement as the Avalonia interface keeps it (avalonia-toolbox-layout.json).</summary>
public sealed class DockLayoutState
{
    public Dictionary<string,string> Zones {get;set;}=[];
    public Dictionary<string,bool> Open {get;set;}=[];
    public List<string> Hidden {get;set;}=[];
    public double? LeftWidth {get;set;}
    public double? RightWidth {get;set;}
    public double? BottomHeight {get;set;}
    public double LeftSplit {get;set;}=0.6;
    public double RightSplit {get;set;}=0.5;
    public double BottomSplit {get;set;}=0.5;
}

/// <summary>
/// A panel's name on the narrow side button strips (2026-12-01 in the WPF interface): Chinese and Japanese stand upright one character
/// under the other, as they are written vertically; other names are turned a quarter to read top down.
/// </summary>
public static class SideLabel
{
    private static bool IsUpright(char c)=>c is >= '⺀' and <= '鿿' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';
    public static bool Upright(string? text)=>text?.Any(IsUpright)==true;
    public static string Text(string? text)
    {
        if(string.IsNullOrWhiteSpace(text))return "";
        if(!Upright(text))return text;
        var lines=new List<string>();var latin=new System.Text.StringBuilder();
        void Flush(){if(latin.Length>0){lines.Add(latin.ToString());latin.Clear();}}
        foreach(char c in text)
        {
            if(char.IsWhiteSpace(c)){Flush();continue;}
            if(IsUpright(c)){Flush();lines.Add(c=='ー'?"｜":c.ToString());}
            else latin.Append(c);
        }
        Flush();
        return string.Join("\n",lines);
    }
}

/// <summary>
/// The texts of the panel buttons' menu. The WPF interface takes them from AvalonDock's own resources, which the Avalonia interface does
/// not have; they are here in the three interface languages.
/// </summary>
internal static class DockTexts
{
    private static string Language=>Cadoryx.Lang.Strings.Strings.Culture?.TwoLetterISOLanguageName??System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    private static string Pick(string en,string zh,string ja)=>Language switch{"zh"=>zh,"ja"=>ja,_=>en};
    public static string Hide=>Pick("Hide","隐藏","非表示");
    public static string ShowHidden=>Pick("Show hidden panels","显示隐藏的面板","非表示のパネルを表示");
    /// <summary>A zone's name on its drop zone while a panel is dragged (AvalonDock's overlay labels: "Left Top" and so on).</summary>
    public static string Zone(DockZone zone)=>zone switch
    {
        DockZone.LeftTop=>Pick("Left, top","左侧上方","左上"),
        DockZone.LeftBottom=>Pick("Left, bottom","左侧下方","左下"),
        DockZone.RightTop=>Pick("Right, top","右侧上方","右上"),
        DockZone.RightBottom=>Pick("Right, bottom","右侧下方","右下"),
        DockZone.BottomLeft=>Pick("Bottom, left","底部左侧","下左"),
        _=>Pick("Bottom, right","底部右侧","下右")
    };
    public static string MoveTo(DockZone zone)=>zone switch
    {
        DockZone.LeftTop=>Pick("Move to left, top","移到左侧上方","左上へ移動"),
        DockZone.LeftBottom=>Pick("Move to left, bottom","移到左侧下方","左下へ移動"),
        DockZone.RightTop=>Pick("Move to right, top","移到右侧上方","右上へ移動"),
        DockZone.RightBottom=>Pick("Move to right, bottom","移到右侧下方","右下へ移動"),
        DockZone.BottomLeft=>Pick("Move to bottom, left","移到底部左侧","下左へ移動"),
        _=>Pick("Move to bottom, right","移到底部右侧","下右へ移動")
    };
}
