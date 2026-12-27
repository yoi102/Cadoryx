using System.Windows;
using System.Windows.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Controls;

/// <summary>A list (the first child) and the form of its selected row (the second): side by side where there is room for both, else the list above the form (<see cref="ListFormShare"/>).</summary>
public sealed class ListFormPanel : Panel
{
    public static readonly DependencyProperty ListWidthProperty=DependencyProperty.Register(nameof(ListWidth),typeof(double),typeof(ListFormPanel),
        new FrameworkPropertyMetadata(300d,FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty FormWidthProperty=DependencyProperty.Register(nameof(FormWidth),typeof(double),typeof(ListFormPanel),
        new FrameworkPropertyMetadata(360d,FrameworkPropertyMetadataOptions.AffectsMeasure));
    /// <summary>The least width of the list beside the form; with less the two stand one above the other.</summary>
    public double ListWidth {get=>(double)GetValue(ListWidthProperty);set=>SetValue(ListWidthProperty,value);}
    /// <summary>The width of the form beside the list.</summary>
    public double FormWidth {get=>(double)GetValue(FormWidthProperty);set=>SetValue(FormWidthProperty,value);}

    protected override Size MeasureOverride(Size available)
    {
        var (list,form)=(InternalChildren[0],InternalChildren[1]);
        if(ListFormShare.Beside(available.Width,ListWidth,FormWidth))
        {
            list.Measure(new(available.Width-ListFormShare.Gap-FormWidth,available.Height));form.Measure(new(FormWidth,available.Height));
            return new(list.DesiredSize.Width+ListFormShare.Gap+FormWidth,Math.Max(list.DesiredSize.Height,form.DesiredSize.Height));
        }
        double height=ListFormShare.ListHeight(available.Height);
        list.Measure(new(available.Width,height));form.Measure(new(available.Width,Math.Max(0,available.Height-height-ListFormShare.Gap)));
        return new(Math.Max(list.DesiredSize.Width,form.DesiredSize.Width),height+ListFormShare.Gap+form.DesiredSize.Height);
    }
    protected override Size ArrangeOverride(Size final)
    {
        var (list,form)=(InternalChildren[0],InternalChildren[1]);
        if(ListFormShare.Beside(final.Width,ListWidth,FormWidth))
        {
            double width=final.Width-ListFormShare.Gap-FormWidth;
            list.Arrange(new(0,0,width,final.Height));form.Arrange(new(width+ListFormShare.Gap,0,FormWidth,final.Height));return final;
        }
        double height=ListFormShare.ListHeight(final.Height),top=height+ListFormShare.Gap;
        list.Arrange(new(0,0,final.Width,height));form.Arrange(new(0,top,final.Width,Math.Max(0,final.Height-top)));
        return final;
    }
}
