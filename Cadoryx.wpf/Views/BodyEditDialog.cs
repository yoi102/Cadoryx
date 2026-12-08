using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Lang.Strings;

namespace Cadoryx.wpf.Views;

/// <summary>What the body edit dialog returned.</summary>
internal abstract record BodyEditRequest;
internal sealed record MoveBodyRequest(RigidTransform3d Delta,bool Copy) : BodyEditRequest;
internal sealed record ScaleBodyRequest(double Factor,Vector3d Center) : BodyEditRequest;
internal sealed record SplitBodyRequest(RigidTransform3d Plane) : BodyEditRequest;
internal sealed record ThickenBodyRequest(double Thickness) : BodyEditRequest;
internal sealed record DraftBodyRequest(double AngleRadians,System.Collections.Immutable.ImmutableArray<DraftStep> Steps,bool Continuous) : BodyEditRequest;
internal sealed record ThinWallBodyRequest(double Thickness) : BodyEditRequest;
internal sealed record CurvePatternBodyRequest(SketchId Sketch,int Count,bool AlignToCurve,bool Fuse) : BodyEditRequest;
internal sealed record RibBodyRequest(SketchId Sketch,double Thickness,bool Flip) : BodyEditRequest;

/// <summary>A sketch the curve pattern or rib can follow.</summary>
internal sealed record BodyEditSketch(SketchId Id,string Name){public override string ToString()=>Name;}

/// <summary>
/// The numeric input of the body features (Move/Copy, Scale, Split, Thicken, Curve pattern, Rib; and, when editing an
/// existing feature, Draft and Thin wall), in part coordinates, millimetres and degrees. Built in code so it stays a small
/// owned dialog: Enter confirms, Esc cancels. <paramref name="current"/> fills in an existing feature's parameters.
/// </summary>
internal static class BodyEditDialog
{
    private static string T(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private static string F(double value)=>value.ToString("0.######",CultureInfo.CurrentCulture);

    public static BodyEditRequest? Show(Window owner,string kind,GeometryRecipe? current=null,IReadOnlyList<BodyEditSketch>? sketches=null)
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
        void AddRow(string label,FrameworkElement element)
        {
            int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var text=new TextBlock{Text=label,Margin=new(0,4,10,4),VerticalAlignment=VerticalAlignment.Center};
            Grid.SetRow(text,row);Grid.SetRow(element,row);Grid.SetColumn(element,1);grid.Children.Add(text);grid.Children.Add(element);
        }
        CheckBox Check(string label,bool value){var box=new CheckBox{Content=label,IsChecked=value,Margin=new(0,8,0,0)};AddRow("",box);return box;}
        ComboBox? plane=null,sketch=null;CheckBox? copy=null,align=null,fuse=null,flip=null;
        ComboBox SketchChoice(SketchId? selected)
        {
            var choices=sketches??[];
            var box=new ComboBox{ItemsSource=choices,Margin=new(0,4,0,4),
                SelectedItem=choices.FirstOrDefault(s=>s.Id==selected)??choices.LastOrDefault()};
            AddRow(T("Sketch","Sketch"),box);return box;
        }
        switch(kind)
        {
            case "Move":
                Row("dx","ΔX (mm)","0");Row("dy","ΔY (mm)","0");Row("dz","ΔZ (mm)","0");
                Row("angle",T("RotationAngleDegrees","Rotation (°)"),"0");
                plane=new ComboBox{ItemsSource=new[]{"X","Y","Z"},SelectedIndex=2,Margin=new(0,4,0,4)};
                AddRow(T("BodyRotationAxis","Rotation axis"),plane);
                copy=Check(T("KeepOriginalCopy","Keep the original (copy)"),false);
                break;
            case "Scale":
            {
                var s=current as ScaleRecipe;
                Row("factor",T("ScaleFactor","Scale factor"),F(s?.Factor??1));
                string Center(string axis)=>string.Format(T("ScaleCenterAxisFormat","Centre {0} (mm)"),axis);
                Row("cx",Center("X"),F(s?.Center.X??0));Row("cy",Center("Y"),F(s?.Center.Y??0));Row("cz",Center("Z"),F(s?.Center.Z??0));
                break;
            }
            case "Thicken":
                Row("t",T("ThicknessMm","Thickness (mm)"),F((current as ThickenRecipe)?.Thickness??1));
                break;
            case "Draft":
                Row("angle",T("DraftAngleDegrees","Draft angle (°)"),F(((current as SideDraftRecipe)?.AngleRadians??0)*180/Math.PI));
                Row("steps",T("DraftSteps","Steps (height:angle; …)"),Cadoryx.ViewModels.DraftStepText.Format((current as SideDraftRecipe)?.Steps??[]));
                flip=Check(T("DraftStepsContinuous","Steps continue without ledges"),(current as SideDraftRecipe)?.Continuous??false);
                break;
            case "ThinWall":
                Row("t",T("ThicknessMm","Thickness (mm)"),F((current as ThinWallRecipe)?.Thickness??1));
                break;
            case "Split":
            {
                var (index,offset)=current is SplitRecipe split?PlaneChoice(split.Plane):(0,0);
                plane=new ComboBox{ItemsSource=new[]{"XY","XZ","YZ"},SelectedIndex=index,Margin=new(0,4,0,4)};
                AddRow(T("SplitPlane","Plane"),plane);Row("offset",T("PlaneOffset","Offset (mm)"),F(offset));
                break;
            }
            case "CurvePattern":
            {
                var p=current as CurvePatternRecipe;
                sketch=SketchChoice(p?.Path.Source?.Sketch);Row("count",T("CopyCount","Copies"),(p?.Count??4).ToString(CultureInfo.CurrentCulture));
                align=Check(T("AlignToCurve","Turn copies with the curve"),p?.AlignToCurve??true);
                fuse=Check(T("FuseCopies","Join the copies into one solid"),p?.Fuse??false);
                break;
            }
            case "Rib":
            {
                var r=current as RibRecipe;
                sketch=SketchChoice(r?.Path.Source?.Sketch);Row("t",T("ThicknessMm","Thickness (mm)"),F(r?.Thickness??2));
                flip=Check(T("FlipRibSide","Fill the other side of the lines"),r?.Flip??false);
                break;
            }
            default:throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var ok=new Button{Content=Strings.Confirm,IsDefault=true,MinWidth=90,Margin=new(0,0,8,0)};
        var cancel=new Button{Content=Strings.Cancel,IsCancel=true,MinWidth=90};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(16,0,16,16),Children={ok,cancel}};
        var error=new TextBlock{Foreground=System.Windows.Media.Brushes.OrangeRed,Margin=new(16,0,16,8),TextWrapping=TextWrapping.Wrap,MaxWidth=320};
        var window=new Window
        {
            Owner=owner,Title=kind switch
            {
                "Move"=>T("MoveCopyBody","Move / copy body"),"Scale"=>T("ScaleBody","Scale body"),"Thicken"=>T("ThickenBody","Thicken"),
                "Draft"=>T("DraftFeature","Draft"),"ThinWall"=>T("ThinWallFeature","Thin wall"),
                "CurvePattern"=>T("CurvePattern","Curve pattern"),"Rib"=>T("Rib","Rib"),_=>T("SplitBody","Split body")
            },
            SizeToContent=SizeToContent.WidthAndHeight,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Content=new StackPanel{Children={grid,error,buttons}},
        };
        window.SetResourceReference(Control.BackgroundProperty,"MaterialDesign.Brush.Background");
        window.SetResourceReference(Control.ForegroundProperty,"MaterialDesign.Brush.Foreground");
        BodyEditRequest? result=null;
        // A plain number as before, or a formula with units and parameters as in every number box.
        double N(string key)
        {
            string text=inputs[key].Text;
            if(double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out var v)&&double.IsFinite(v))return v;
            if(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&double.IsFinite(v))return v;
            var quantity=key switch{"angle"=>Cadoryx.ViewModels.NumberQuantity.Angle,"factor" or "count"=>Cadoryx.ViewModels.NumberQuantity.Plain,_=>Cadoryx.ViewModels.NumberQuantity.Length};
            return Cadoryx.ViewModels.NumberExpression.TryEvaluate(text,quantity,out v,out string why)?v:throw new FormatException(why);
        }
        SketchId Sketch()=>(sketch?.SelectedItem as BodyEditSketch)?.Id??throw new InvalidOperationException(T("ChoosePathSketch","Draw the curve in a sketch of this part, then choose it."));
        ok.Click+=(_,_)=>
        {
            try
            {
                result=kind switch
                {
                    "Move"=>new MoveBodyRequest(Delta(N("dx"),N("dy"),N("dz"),plane!.SelectedIndex,N("angle")),copy!.IsChecked==true),
                    "Scale"=>new ScaleBodyRequest(N("factor"),new(N("cx"),N("cy"),N("cz"))),
                    "Thicken"=>new ThickenBodyRequest(N("t")),
                    "Draft"=>new DraftBodyRequest(N("angle")*Math.PI/180,Cadoryx.ViewModels.DraftStepText.Parse(inputs["steps"].Text),flip!.IsChecked==true&&inputs["steps"].Text.Trim().Length>0),
                    "ThinWall"=>new ThinWallBodyRequest(N("t")),
                    "CurvePattern"=>new CurvePatternBodyRequest(Sketch(),(int)Math.Round(N("count")),align!.IsChecked==true,fuse!.IsChecked==true),
                    "Rib"=>new RibBodyRequest(Sketch(),N("t"),flip!.IsChecked==true),
                    _=>new SplitBodyRequest(Plane(plane!.SelectedIndex,N("offset"))),
                };
                if(Invalid(result) is {} message){result=null;error.Text=message;return;}
                window.DialogResult=true;
            }
            catch(FormatException ex){error.Text=ex.Message;}
            catch(InvalidOperationException ex){error.Text=Cadoryx.ViewModels.CadMessageText.Of(ex);}
        };
        window.Loaded+=(_,_)=>{if(inputs.Values.FirstOrDefault() is {} first){first.Focus();first.SelectAll();}};
        return window.ShowDialog()==true?result:null;
    }

    /// <summary>Why the numbers cannot make the feature (a scale or a thickness of 0 or less, fewer than two copies), or null.</summary>
    internal static string? Invalid(BodyEditRequest request)=>request switch
    {
        ScaleBodyRequest {Factor:<=0}=>T("ScaleFactorMustBePositive","The scale factor must be greater than 0."),
        ThickenBodyRequest {Thickness:<=0} or ThinWallBodyRequest {Thickness:<=0} or RibBodyRequest {Thickness:<=0}=>
            T("ThicknessMustBePositive","The thickness must be greater than 0."),
        CurvePatternBodyRequest {Count:<2}=>T("CopyCountAtLeastTwo","There must be at least 2 copies."),
        _=>null
    };
    private static RigidTransform3d Delta(double x,double y,double z,int axis,double degrees)
    {
        var rotation=Quaterniond.FromAxisAngle(axis switch{0=>new Vector3d(1,0,0),1=>new Vector3d(0,1,0),_=>new Vector3d(0,0,1)},degrees*Math.PI/180);
        return new RigidTransform3d(new Vector3d(x,y,z),rotation);
    }
    internal static RigidTransform3d Plane(int index,double offset)=>index switch
    {
        // The plane's normal is its local Z.
        1=>new RigidTransform3d(new Vector3d(0,offset,0),Quaterniond.FromAxisAngle(new(1,0,0),-Math.PI/2)),
        2=>new RigidTransform3d(new Vector3d(offset,0,0),Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/2)),
        _=>RigidTransform3d.Translate(0,0,offset),
    };
    /// <summary>The choice and offset that give back <paramref name="plane"/> (by its normal: Z, Y or X).</summary>
    internal static (int Index,double Offset) PlaneChoice(RigidTransform3d plane)
    {
        var normal=plane.Rotation.Rotate(Vector3d.UnitZ);
        if(Math.Abs(normal.Y)>0.99)return (1,plane.Translation.Y);
        if(Math.Abs(normal.X)>0.99)return (2,plane.Translation.X);
        return (0,plane.Translation.Z);
    }
}

/// <summary>
/// The body edits of one body: asks for the numbers in <see cref="BodyEditDialog"/> and makes the feature as one undo step. The
/// ribbon's Body group and the 3D view's menu "Edit body" both come here through <see cref="Cadoryx.ViewModels.MainWindowViewModel.BodyEditCommand"/>.
/// </summary>
public sealed class BodyEditHost:Cadoryx.ViewModels.IBodyEditHost
{
    internal static IReadOnlyList<BodyEditSketch> PartSketches(DocumentSnapshot snapshot,DefinitionId part)=>
        snapshot.Sketches.Values.Where(s=>s.PartId==part).Select(s=>new BodyEditSketch(s.Id,s.Name)).ToArray();

    public async Task EditAsync(Cadoryx.ViewModels.CadDocumentViewModel document,BodyId body,string kind)
    {
        if(Application.Current?.MainWindow is not {} owner)return;
        var snapshot=document.Session.Snapshot;if(!snapshot.Bodies.TryGetValue(body,out var selected))return;
        var request=BodyEditDialog.Show(owner,kind,sketches:PartSketches(snapshot,selected.PartId));
        if(request is null||document.IsReadOnly||document.IsClosingRequested)return;
        try
        {
            await document.Session.ExecuteAsync(request switch
            {
                MoveBodyRequest move=>Cadoryx.Commands.Features.BodyEditCommands.Move(body,move.Delta,move.Copy),
                ScaleBodyRequest scale=>Cadoryx.Commands.Features.BodyEditCommands.Scale(body,scale.Factor,scale.Center),
                SplitBodyRequest split=>Cadoryx.Commands.Features.BodyEditCommands.Split(body,split.Plane),
                ThickenBodyRequest thicken=>Cadoryx.Commands.Features.BodyEditCommands.Thicken(body,thicken.Thickness),
                CurvePatternBodyRequest pattern=>Cadoryx.Commands.Features.BodyEditCommands.CurvePattern(body,pattern.Sketch,pattern.Count,pattern.AlignToCurve,pattern.Fuse),
                RibBodyRequest rib=>Cadoryx.Commands.Features.BodyEditCommands.Rib(body,rib.Sketch,rib.Thickness,rib.Flip),
                _=>throw new InvalidOperationException()
            });
        }
        catch(Exception ex){document.Report(ex);}
    }
}
