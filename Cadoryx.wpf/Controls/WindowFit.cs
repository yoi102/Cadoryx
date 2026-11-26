using System.Windows;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// Keeps an editor window inside the work area: 1080 lines at 125 % scaling leave about 830 device-independent pixels,
/// less than many editors ask for. The height, a minimum height that would defeat it, and a manual top edge are reduced.
/// </summary>
public static class WindowFit
{
    public const double Margin=32;
    public static (double Height,double MinHeight,double Top) Fit(double height,double minHeight,double top,Rect area,bool manual)
    {
        double available=Math.Max(200,area.Height-Margin);
        height=Math.Min(height,available);minHeight=Math.Min(minHeight,height);
        if(manual&&!double.IsNaN(top))top=Math.Max(area.Top,Math.Min(top,area.Bottom-height));
        return (height,minHeight,top);
    }
    public static void ToWorkArea(Window window)
    {
        var (height,minHeight,top)=Fit(window.Height,window.MinHeight,window.Top,SystemParameters.WorkArea,window.WindowStartupLocation==WindowStartupLocation.Manual);
        window.MinHeight=minHeight;window.Height=height;
        if(window.WindowStartupLocation==WindowStartupLocation.Manual&&!double.IsNaN(window.Top))window.Top=top;
    }
}
