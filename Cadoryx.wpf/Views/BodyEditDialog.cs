using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;

namespace Cadoryx.wpf.Views;

/// <summary>What the body edit dialog returned.</summary>
internal abstract record BodyEditRequest;
internal sealed record MoveBodyRequest(RigidTransform3d Delta,bool Copy) : BodyEditRequest;
internal sealed record ScaleBodyRequest(double Factor,Vector3d Center) : BodyEditRequest;
internal sealed record SplitBodyRequest(RigidTransform3d Plane) : BodyEditRequest;
internal sealed record ThickenBodyRequest(double Thickness) : BodyEditRequest;

/// <summary>
/// The numeric input of Move/Copy, Scale and Split body (part coordinates, millimetres and degrees), built in code so
/// it stays a small owned dialog: Enter confirms, Esc cancels.
/// </summary>
internal static class BodyEditDialog
{
    private static string T(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;

    public static BodyEditRequest? Show(Window owner,string kind)
    {
        var grid=new Grid{Margin=new(16)};grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});grid.ColumnDefinitions.Add(new(){Width=new(160)});
        var inputs=new Dictionary<string,TextBox>();
        void Row(string key,string label,string value)
        {
            int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var text=new TextBlock{Text=label,Margin=new(0,4,10,4),VerticalAlignment=VerticalAlignment.Center};
            var box=new TextBox{Text=value,Margin=new(0,4,0,4)};inputs[key]=box;
            Grid.SetRow(text,row);Grid.SetRow(box,row);Grid.SetColumn(box,1);grid.Children.Add(text);grid.Children.Add(box);
        }
        ComboBox? plane=null;CheckBox? copy=null;
        switch(kind)
        {
            case "Move":
                Row("dx","ΔX (mm)","0");Row("dy","ΔY (mm)","0");Row("dz","ΔZ (mm)","0");
                Row("angle",T("RotationAngleDegrees","Rotation (°)"),"0");
                plane=new ComboBox{ItemsSource=new[]{"X","Y","Z"},SelectedIndex=2,Margin=new(0,4,0,4)};
                AddRow(T("RotationAxis","Rotation axis"),plane);
                copy=new CheckBox{Content=T("KeepOriginalCopy","Keep the original (copy)"),Margin=new(0,8,0,0)};AddRow("",copy);
                break;
            case "Scale":
                Row("factor",T("ScaleFactor","Scale factor"),"1");Row("cx","X (mm)","0");Row("cy","Y (mm)","0");Row("cz","Z (mm)","0");
                break;
            case "Thicken":
                Row("t",T("ThicknessMm","Thickness (mm)"),"1");
                break;
            case "Split":
                plane=new ComboBox{ItemsSource=new[]{"XY","XZ","YZ"},SelectedIndex=0,Margin=new(0,4,0,4)};
                AddRow(T("SplitPlane","Plane"),plane);Row("offset",T("PlaneOffset","Offset (mm)"),"0");
                break;
            default:throw new ArgumentOutOfRangeException(nameof(kind));
        }
        void AddRow(string label,FrameworkElement element)
        {
            int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var text=new TextBlock{Text=label,Margin=new(0,4,10,4),VerticalAlignment=VerticalAlignment.Center};
            Grid.SetRow(text,row);Grid.SetRow(element,row);Grid.SetColumn(element,1);grid.Children.Add(text);grid.Children.Add(element);
        }
        var ok=new Button{Content=Strings.Confirm,IsDefault=true,MinWidth=90,Margin=new(0,0,8,0)};
        var cancel=new Button{Content=Strings.Cancel,IsCancel=true,MinWidth=90};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(16,0,16,16),Children={ok,cancel}};
        var error=new TextBlock{Foreground=System.Windows.Media.Brushes.OrangeRed,Margin=new(16,0,16,8),TextWrapping=TextWrapping.Wrap,MaxWidth=320};
        var window=new Window
        {
            Owner=owner,Title=kind switch{"Move"=>T("MoveCopyBody","Move / copy body"),"Scale"=>T("ScaleBody","Scale body"),"Thicken"=>T("ThickenBody","Thicken"),_=>T("SplitBody","Split body")},
            SizeToContent=SizeToContent.WidthAndHeight,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Content=new StackPanel{Children={grid,error,buttons}},
        };
        window.SetResourceReference(Control.BackgroundProperty,"MaterialDesign.Brush.Background");
        window.SetResourceReference(Control.ForegroundProperty,"MaterialDesign.Brush.Foreground");
        BodyEditRequest? result=null;
        double N(string key)=>double.TryParse(inputs[key].Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var v)&&double.IsFinite(v)?v:
            double.TryParse(inputs[key].Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&double.IsFinite(v)?v:throw new FormatException(inputs[key].Text);
        ok.Click+=(_,_)=>
        {
            try
            {
                result=kind switch
                {
                    "Move"=>new MoveBodyRequest(Delta(N("dx"),N("dy"),N("dz"),plane!.SelectedIndex,N("angle")),copy!.IsChecked==true),
                    "Scale"=>new ScaleBodyRequest(N("factor"),new(N("cx"),N("cy"),N("cz"))),
                    "Thicken"=>new ThickenBodyRequest(N("t")),
                    _=>new SplitBodyRequest(Plane(plane!.SelectedIndex,N("offset"))),
                };
                window.DialogResult=true;
            }
            catch(FormatException ex){error.Text=string.Format(T("InvalidNumberFormat","\"{0}\" is not a number."),ex.Message);}
        };
        window.Loaded+=(_,_)=>{if(inputs.Values.FirstOrDefault() is {} first){first.Focus();first.SelectAll();}};
        return window.ShowDialog()==true?result:null;
    }

    private static RigidTransform3d Delta(double x,double y,double z,int axis,double degrees)
    {
        var rotation=Quaterniond.FromAxisAngle(axis switch{0=>new Vector3d(1,0,0),1=>new Vector3d(0,1,0),_=>new Vector3d(0,0,1)},degrees*Math.PI/180);
        return new RigidTransform3d(new Vector3d(x,y,z),rotation);
    }
    private static RigidTransform3d Plane(int index,double offset)=>index switch
    {
        // The plane's normal is its local Z.
        1=>new RigidTransform3d(new Vector3d(0,offset,0),Quaterniond.FromAxisAngle(new(1,0,0),-Math.PI/2)),
        2=>new RigidTransform3d(new Vector3d(offset,0,0),Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/2)),
        _=>RigidTransform3d.Translate(0,0,offset),
    };
}
