using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Material.Icons.Avalonia;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// The radial menu of the 3D view (Cadoryx.wpf/Controls/CadoryxRadialMenuPopup.cs): eight actions round the point where it opens, one page
/// of four (the modifier keys or the wheel choose it), the sector under the pointer selected. It is a popup window of its own over the native
/// view, which keeps the keyboard and the mouse while it is open (the popup takes no focus and no input); the wheel sent to the popup is
/// handed on through <see cref="Wheel"/>.
/// </summary>
internal sealed class CadoryxRadialMenuPopup : IDisposable
{
    internal const double Diameter=296;
    private readonly RadialVisual visual=new();
    private readonly Popup popup;
    private TopLevel? popupRoot;
    private Win32Properties.CustomWndProcHookCallback? popupHook;
    private bool pendingRedraw;

    public CadoryxRadialMenuPopup()
    {
        // WPF's Placement="Relative": the offsets are from the target's top left corner; the popup slides to stay on the screen.
        popup=new Popup
        {
            IsLightDismissEnabled=false,IsHitTestVisible=false,TakesFocusFromNativeControl=false,WindowManagerAddShadowHint=false,
            Placement=PlacementMode.AnchorAndGravity,PlacementAnchor=PopupAnchor.TopLeft,PlacementGravity=PopupGravity.BottomRight,
            PlacementConstraintAdjustment=PopupPositionerConstraintAdjustment.SlideX|PopupPositionerConstraintAdjustment.SlideY,
            Child=visual
        };
        popup.Opened+=(_,_)=>AttachPopupHook();
        popup.Closed+=(_,_)=>DetachPopupHook();
    }

    public event EventHandler<int>? Wheel;
    internal nint WindowHandle=>popupRoot?.TryGetPlatformHandle()?.Handle??0;

    private void AttachPopupHook()
    {
        if(popupRoot is not null||TopLevel.GetTopLevel(visual) is not {} root)return;
        popupHook??=OnPopupMessage;
        // The headless platform has no window procedure.
        if(root.TryGetPlatformHandle() is not {HandleDescriptor:"HWND"})return;
        Win32Properties.AddWndProcHookCallback(root,popupHook);
        popupRoot=root;
    }

    private void DetachPopupHook()
    {
        pendingRedraw=false;
        if(popupRoot is {} root&&popupHook is {} hook)Win32Properties.RemoveWndProcHookCallback(root,hook);
        popupRoot=null;
    }

    private nint OnPopupMessage(nint hwnd,uint message,nint w,nint l,ref bool handled)
    {
        if(message!=0x20A||!popup.IsOpen)return 0; // WM_MOUSEWHEEL
        handled=true;
        Wheel?.Invoke(this,unchecked((short)(((long)w>>16)&0xFFFF)));
        return 0;
    }

    /// <summary>Opens the menu centred on <paramref name="point"/> of <paramref name="target"/> (device-independent pixels).</summary>
    public void Show(Control target,Point point,IReadOnlyList<CadoryxRadialAction> actions,int page)
    {
        visual.SetActions(actions);
        visual.SetPage(page);
        visual.UpdatePointer(new(Diameter/2,Diameter/2));
        // In the logical tree of the view, so that the application's styles reach the icons.
        if(popup.Parent is null)((ISetLogicalParent)popup).SetParent(target);
        popup.PlacementTarget=target;
        popup.HorizontalOffset=point.X-Diameter/2;
        popup.VerticalOffset=point.Y-Diameter/2;
        popup.IsOpen=true;
        visual.UpdateLayout();
        AttachPopupHook();
    }

    public void CenterAtScreen(Point screenPoint)
    {
        if(popup.PlacementTarget is not {} target)return;
        // Popup placement may shift by a few physical pixels after it opens,
        // especially across DPI boundaries. Correct against its actual center.
        for(int attempt=0;attempt<3;attempt++)
        {
            var center=ScreenCenter;
            if(Math.Abs(screenPoint.X-center.X)<=1&&Math.Abs(screenPoint.Y-center.Y)<=1)break;
            var wanted=target.PointToClient(Pixel(screenPoint));
            var current=target.PointToClient(Pixel(center));
            popup.HorizontalOffset+=wanted.X-current.X;
            popup.VerticalOffset+=wanted.Y-current.Y;
            visual.UpdateLayout();
        }
    }

    public void SetPage(int page,IReadOnlyList<CadoryxRadialAction> actions)
    {
        visual.SetActions(actions);
        visual.SetPage(page);
        if(!popup.IsOpen||pendingRedraw)return;
        // Wheel messages arrive through native window hooks. Lay the visual out and
        // have the popup drawn again after the input callback returns; do not wait for a pointer/hover update.
        pendingRedraw=true;
        Dispatcher.UIThread.Post(()=>
        {
            if(!pendingRedraw)return;
            pendingRedraw=false;
            if(!popup.IsOpen)return;
            visual.UpdateLayout();visual.Redraw();
        },DispatcherPriority.Render);
    }
    public int Page=>visual.Page;
    public bool IsOpen=>popup.IsOpen;
    public CadoryxRadialAction SelectedAction=>visual.SelectedAction;
    /// <summary>The menu's centre on the screen, in device pixels.</summary>
    public Point ScreenCenter{get{var pixel=visual.PointToScreen(new(Diameter/2,Diameter/2));return new(pixel.X,pixel.Y);}}
    internal Control Visual=>visual;
    /// <summary>Selects the sector under a point of the screen (device pixels).</summary>
    public void Update(Point screenPoint)
    {if(popup.IsOpen)visual.UpdatePointer(visual.PointToClient(Pixel(screenPoint)));}
    public CadoryxRadialAction Complete(Point screenPoint)
    {
        if(!popup.IsOpen)return CadoryxRadialAction.None;
        Update(screenPoint);
        var action=visual.SelectedAction;
        Close();
        return action;
    }
    public void Close()=>popup.IsOpen=false;
    public void Dispose()
    {
        Close();DetachPopupHook();popup.Child=null;popup.PlacementTarget=null;
        if(popup.Parent is not null)((ISetLogicalParent)popup).SetParent(null);
    }
    private static PixelPoint Pixel(Point screenPoint)=>new((int)Math.Round(screenPoint.X),(int)Math.Round(screenPoint.Y));

    /// <summary>The ring of eight sectors, the name of the selected action in the middle and the four pages under it.</summary>
    internal sealed class RadialVisual : Canvas
    {
        internal const double Inner=45,Outer=137,IconRadius=91;
        private readonly MaterialIcon[] icons=new MaterialIcon[CadoryxRadialMenuSettings.SectorCount];
        private readonly Border[] pages=new Border[4];
        private readonly TextBlock center=new()
        {
            Foreground=Brushes.White,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
            TextTrimming=TextTrimming.CharacterEllipsis,
            FontSize=11,VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Stretch
        };
        private readonly Grid centerContent=new()
        {
            Width=Inner*2,Height=Inner*2,IsHitTestVisible=false
        };
        private readonly CadoryxRadialAction[] actions=new CadoryxRadialAction[CadoryxRadialMenuSettings.SectorCount];
        private int selected=-1;
        public int Page {get;private set;}
        internal static readonly Point Mid=new(Diameter/2,Diameter/2);

        public RadialVisual()
        {
            Width=Diameter;Height=Diameter+34;IsHitTestVisible=false;
            ring=new Ring(this){Width=Diameter,Height=Diameter,IsHitTestVisible=false};
            Children.Add(ring);
            for(var i=0;i<icons.Length;i++)
            {
                var icon=new MaterialIcon{Width=25,Height=25,Foreground=Brushes.White,IsHitTestVisible=false};
                icons[i]=icon;Children.Add(icon);
                var p=IconCenter(i);
                SetLeft(icon,p.X-12.5);SetTop(icon,p.Y-12.5);
            }
            centerContent.Children.Add(center);
            Children.Add(centerContent);
            SetLeft(centerContent,Mid.X-Inner);SetTop(centerContent,Mid.Y-Inner);
            var footer=new StackPanel{Orientation=Orientation.Horizontal,IsHitTestVisible=false};
            for(int i=0;i<pages.Length;i++)
            {
                var label=new TextBlock
                {Text=(i+1).ToString(),FontSize=12,FontWeight=FontWeight.SemiBold,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                pages[i]=new Border{Width=23,Height=22,Margin=new(3,0,3,0),CornerRadius=new(11),Child=label};
                footer.Children.Add(pages[i]);
            }
            Children.Add(footer);
            SetLeft(footer,Mid.X-58);SetTop(footer,Diameter+5);
            SetPage(0);
            UpdateIcons();
        }

        public void SetPage(int page)
        {
            if(page is <0 or >3)throw new ArgumentOutOfRangeException(nameof(page));
            Page=page;
            for(int i=0;i<pages.Length;i++)
            {
                pages[i].Background=Brush(i==page?0xF2663AB7:0xED20242C);
                pages[i].BorderBrush=Brush(i==page?0xFFE4C6FF:0xBC737984);
                pages[i].BorderThickness=new(1);
                ((TextBlock)pages[i].Child!).Foreground=i==page?Brushes.White:Brush(0xDDE5E5EA);
            }
            // The popup is a window of its own outside the native viewport. A page
            // change must request its own redraw, even if the pointer stays still.
            Redraw();
        }

        public CadoryxRadialAction SelectedAction=>selected<0?CadoryxRadialAction.None:actions[selected];
        /// <summary>The selected sector, -1 when the pointer is in the middle.</summary>
        internal int SelectedSector=>selected;
        internal string CenterText=>center.Text??"";
        internal MaterialIcon Icon(int sector)=>icons[sector];
        internal Border PageMarker(int page)=>pages[page];

        public void SetActions(IReadOnlyList<CadoryxRadialAction> next)
        {
            for(var i=0;i<actions.Length;i++)actions[i]=i<next.Count?next[i]:CadoryxRadialAction.None;
            UpdateIcons();Redraw();
        }

        /// <summary>
        /// The sector under a point of the menu: -1 inside the middle circle, else 0 (straight up) to 7 clockwise, each centred on its
        /// direction.
        /// </summary>
        internal static int SectorAt(Point point)
        {
            var dx=point.X-Mid.X;var dy=point.Y-Mid.Y;
            var distance=Math.Sqrt(dx*dx+dy*dy);
            return distance<Inner?-1:((int)Math.Floor((Math.Atan2(dy,dx)+Math.PI/2+Math.PI/8+2*Math.PI)/(Math.PI/4)))%8;
        }

        public void UpdatePointer(Point point)
        {
            var index=SectorAt(point);
            if(selected==index)return;
            selected=index;UpdateIcons();Redraw();
        }

        /// <summary>
        /// The sectors and the two circles, under the icons. WPF drew them in the canvas's own OnRender; an Avalonia panel's Render is
        /// sealed, so a control of their own does, the canvas's first child.
        /// </summary>
        private sealed class Ring(RadialVisual menu) : Control
        {
            public override void Render(DrawingContext context)
            {
                for(var i=0;i<8;i++)
                    context.DrawGeometry(Brush(i==menu.selected?0xF2663AB7:0xED20242C),
                        new Pen(Brush(i==menu.selected?0xFFE4C6FF:0xBC737984),i==menu.selected?1.5:1),Sector(i));
                context.DrawEllipse(Brush(0xF52B3039),new Pen(Brush(0xD5A9ACB3),1),Mid,Inner,Inner);
                context.DrawEllipse(null,new Pen(Brush(0xA0FFFFFF),1),Mid,Outer,Outer);
            }
        }
        private readonly Ring ring;
        /// <summary>Draws the ring again (WPF's InvalidateVisual of the canvas).</summary>
        internal void Redraw(){ring.InvalidateVisual();InvalidateVisual();}

        private void UpdateIcons()
        {
            for(var i=0;i<icons.Length;i++)
            {
                // WPF's Visibility.Hidden: the icons stand on a canvas, so leaving one out moves nothing.
                icons[i].IsVisible=actions[i]!=CadoryxRadialAction.None;
                icons[i].Kind=CadoryxRadialActionIcon.KindFor(actions[i]);
                icons[i].Foreground=i==selected?Brushes.White:Brush(0xDDE5E5EA);
            }
            center.Text=selected<0?string.Empty:RadialMenuApplicationSettingsViewModel.Name(actions[selected]);
        }

        /// <summary>Where the icon of a sector stands: on the circle half way between the middle and the outer ring, in the sector's direction.</summary>
        internal static Point IconCenter(int index)=>Circle(IconRadius,-Math.PI/2+index*Math.PI/4);

        private static Geometry Sector(int index)
        {
            var a=-Math.PI/2+index*Math.PI/4-Math.PI/8;
            var b=a+Math.PI/4;
            var geometry=new StreamGeometry();
            using(var c=geometry.Open())
            {
                c.BeginFigure(Circle(Inner,a),true);
                c.LineTo(Circle(Outer,a));
                c.ArcTo(Circle(Outer,b),new(Outer,Outer),0,false,SweepDirection.Clockwise);
                c.LineTo(Circle(Inner,b));
                c.ArcTo(Circle(Inner,a),new(Inner,Inner),0,false,SweepDirection.CounterClockwise);
                c.EndFigure(true);
            }
            return geometry;
        }
        private static Point Circle(double radius,double angle)=>new(Mid.X+radius*Math.Cos(angle),Mid.Y+radius*Math.Sin(angle));
        private static SolidColorBrush Brush(uint argb)=>new(Color.FromArgb((byte)(argb>>24),(byte)(argb>>16),(byte)(argb>>8),(byte)argb));
    }
}
