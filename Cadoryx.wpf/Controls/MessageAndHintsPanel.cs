using System.Windows;
using System.Windows.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Controls;

/// <summary>The free width of the status bar: its message (the first child) and its key hints (the second) side by side, shared by <see cref="StatusBarShare"/>.</summary>
public sealed class MessageAndHintsPanel : Panel
{
    /// <summary>
    /// The text of the message. Another one shares the width anew: the text block alone does not ask for it when its text was cut before and
    /// is cut after, as it takes the width it has both times.
    /// </summary>
    public static readonly DependencyProperty MessageProperty=DependencyProperty.Register(nameof(Message),typeof(string),typeof(MessageAndHintsPanel),
        new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsMeasure));
    public string? Message {get=>(string?)GetValue(MessageProperty);set=>SetValue(MessageProperty,value);}

    private double free,share;

    protected override Size MeasureOverride(Size available)
    {
        var (message,hints)=(InternalChildren[0],InternalChildren[1]);
        message.Measure(new(double.PositiveInfinity,available.Height));
        double needed=Math.Ceiling(message.DesiredSize.Width)+1;
        if(double.IsInfinity(available.Width))share=needed;
        else{share=StatusBarShare.Message(available.Width,needed,available.Width==free?share:0);message.Measure(new(share,available.Height));}
        free=available.Width;
        hints.Measure(new(free-share,available.Height));
        return new(Math.Min(free,share+hints.DesiredSize.Width),Math.Max(message.DesiredSize.Height,hints.DesiredSize.Height));
    }
    protected override Size ArrangeOverride(Size final)
    {
        double width=Math.Min(share,final.Width);
        InternalChildren[0].Arrange(new(0,0,width,final.Height));InternalChildren[1].Arrange(new(width,0,final.Width-width,final.Height));
        return final;
    }
}

/// <summary>One row of key hints: each is shown whole or not at all. From the first that does not fit on they stand below the row, where the bar cuts them off.</summary>
public sealed class HintRow : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        double width=0,height=0;
        foreach(UIElement hint in InternalChildren)
        {hint.Measure(new(double.PositiveInfinity,available.Height));width+=hint.DesiredSize.Width;height=Math.Max(height,hint.DesiredSize.Height);}
        return new(Math.Min(width,available.Width),height);
    }
    protected override Size ArrangeOverride(Size final)
    {
        double x=0;bool fits=true;
        foreach(UIElement hint in InternalChildren)
        {
            double width=hint.DesiredSize.Width;fits&=x+width<=final.Width+0.5;
            hint.Arrange(new(fits?x:0,fits?0:final.Height,width,final.Height));x+=width;
        }
        return final;
    }
}
