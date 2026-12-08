using Avalonia.Media;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.Ava.Services.Toolboxes;

/// <summary>A side panel's outline icon on a 16 by 16 grid, drawn with the foreground of the button it is on.</summary>
public sealed class ToolboxIcon(string data)
{
    public string Data {get;}=data;
    public Geometry Geometry {get;}=StreamGeometry.Parse(data);
}

/// <summary>The icons of the side panels, the same drawings as the WPF interface's (Cadoryx.wpf/Services/Toolboxes/ToolboxIconProvider.cs).</summary>
internal sealed class ToolboxIconProvider : IToolboxIconProvider
{
    // A rounded root box over three leaves.
    public object ModelTree {get;}=new ToolboxIcon(
        "M5.2,1.5 L10.8,1.5 A0.7,0.7 0 0 1 11.5,2.2 L11.5,4.8 A0.7,0.7 0 0 1 10.8,5.5 L5.2,5.5 A0.7,0.7 0 0 1 4.5,4.8 L4.5,2.2 A0.7,0.7 0 0 1 5.2,1.5 Z "+
        "M8,5.5 L8,8 M3,8 L13,8 M3,8 L3,11.5 M8,8 L8,11.5 M13,8 L13,11.5 "+
        "M1.5,11.5 L4.5,11.5 L4.5,14.5 L1.5,14.5 Z M6.5,11.5 L9.5,11.5 L9.5,14.5 L6.5,14.5 Z M11.5,11.5 L14.5,11.5 L14.5,14.5 L11.5,14.5 Z");
    // Three sliders.
    public object Properties {get;}=new ToolboxIcon(
        "M2,3 L14,3 M2,8 L14,8 M2,13 L14,13 "+
        "M3.5,3 A1.5,1.5 0 1 1 6.5,3 A1.5,1.5 0 1 1 3.5,3 Z M7.5,8 A1.5,1.5 0 1 1 10.5,8 A1.5,1.5 0 1 1 7.5,8 Z M2.5,13 A1.5,1.5 0 1 1 5.5,13 A1.5,1.5 0 1 1 2.5,13 Z");
    // A cube with a plus.
    public object Modeling {get;}=new ToolboxIcon(
        "M8,1.5 L14,5 L14,11.5 L8,15 L2,11.5 L2,5 Z M2,5 L8,8.5 L14,5 M8,8.5 L8,15 M11,8.5 L11,13 M8.75,10.75 L13.25,10.75");
    // A speech bubble with three dots.
    public object Messages {get;}=new ToolboxIcon(
        "M2,2.5 C2,1.7 2.7,1 3.5,1 L12.5,1 C13.3,1 14,1.7 14,2.5 L14,10 C14,10.8 13.3,11.5 12.5,11.5 L7,11.5 L3.5,14.5 L4.1,11.5 L3.5,11.5 C2.7,11.5 2,10.8 2,10 Z "+
        "M4.6,6 A0.4,0.4 0 1 1 5.4,6 A0.4,0.4 0 1 1 4.6,6 Z M7.6,6 A0.4,0.4 0 1 1 8.4,6 A0.4,0.4 0 1 1 7.6,6 Z M10.6,6 A0.4,0.4 0 1 1 11.4,6 A0.4,0.4 0 1 1 10.6,6 Z");
    public object CommandLine {get;}=new ToolboxIcon("M2,2 L14,2 L14,14 L2,14 Z M4,6 L7,8 L4,10 M8,11 L12,11");
    // Magnifier over a check mark: document review and inspection.
    public object Review {get;}=new ToolboxIcon("M7,2 A5,5 0 1 1 6.99,2 Z M10.6,10.6 L14,14 M4.6,7 L6.4,8.8 L9.4,5.6");
    // A sheet with three numbered rows: the bill of materials.
    public object Bom {get;}=new ToolboxIcon("M3,1.5 L13,1.5 L13,14.5 L3,14.5 Z M5,5 L6,5 M8,5 L11,5 M5,8 L6,8 M8,8 L11,8 M5,11 L6,11 M8,11 L11,11");
    public object Assistant {get;}=new ToolboxIcon("M2,2 L14,2 L14,11 L7,11 L4,14 L4,11 L2,11 Z M8,4 L8.8,6.2 L11,7 L8.8,7.8 L8,10 L7.2,7.8 L5,7 L7.2,6.2 Z");
}
