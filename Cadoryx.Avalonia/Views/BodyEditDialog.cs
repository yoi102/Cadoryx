using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Ava.Views;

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
/// existing feature, Draft and Thin wall), in part coordinates, millimetres and degrees (Cadoryx.wpf/Views/BodyEditDialog.cs). Built in
/// code so it stays a small owned dialog: Enter confirms, Esc cancels. <c>current</c> fills in an existing feature's parameters.
/// </summary>
internal static class BodyEditDialog
{
    internal static string T(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    internal static string F(double value)=>value.ToString("0.######",CultureInfo.CurrentCulture);

    /// <summary>
    /// Asks for a body feature's numbers in its dialog over the window; tests replace it. WPF's dialog was modal and synchronous; Avalonia's
    /// modal dialog completes a task. The ribbon's and the menu's body edits (<see cref="BodyEditHost"/>) and the edit of an existing body
    /// feature (the 3D view) ask through it.
    /// </summary>
    internal static Func<Window,string,GeometryRecipe?,IReadOnlyList<BodyEditSketch>,Task<BodyEditRequest?>> Ask {get;set;}=
        (owner,kind,current,sketches)=>ShowAsync(owner,kind,current,sketches);

    /// <summary>Shows the dialog over <paramref name="owner"/>; the request, or null when it was cancelled.</summary>
    public static async Task<BodyEditRequest?> ShowAsync(Window owner,string kind,GeometryRecipe? current=null,IReadOnlyList<BodyEditSketch>? sketches=null)
    {
        var form=new BodyEditForm(kind,current,sketches);
        return await form.ShowDialog<bool>(owner)?form.Result:null;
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
    internal static RigidTransform3d Delta(double x,double y,double z,int axis,double degrees)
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

/// <summary>The window of <see cref="BodyEditDialog"/>: its fields, and the request the confirmed numbers make.</summary>
internal sealed class BodyEditForm : Window
{
    private static string T(string key,string fallback)=>BodyEditDialog.T(key,fallback);
    private static string F(double value)=>BodyEditDialog.F(value);
    private readonly string kind;
    private readonly Grid grid=new(){Margin=new(16),ColumnDefinitions=new("Auto,160")};
    /// <summary>The number fields by their keys (dx, dy, dz, angle, factor, cx, cy, cz, t, steps, offset, count).</summary>
    internal Dictionary<string,TextBox> Inputs {get;}=[];
    internal ComboBox? PlaneChoice {get;private set;}
    internal ComboBox? SketchChoice {get;private set;}
    internal CheckBox? Copy {get;private set;}
    internal CheckBox? Align {get;private set;}
    internal CheckBox? Fuse {get;private set;}
    internal CheckBox? Flip {get;private set;}
    internal TextBlock Error {get;}=new(){Foreground=Brushes.OrangeRed,Margin=new(16,0,16,8),TextWrapping=TextWrapping.Wrap,MaxWidth=320};
    internal Button OkButton {get;}
    internal Button CancelButton {get;}
    /// <summary>The request of the confirmed numbers; null until they are.</summary>
    internal BodyEditRequest? Result {get;private set;}

    public BodyEditForm():this("Move",null,null){}
    public BodyEditForm(string kind,GeometryRecipe? current,IReadOnlyList<BodyEditSketch>? sketches)
    {
        this.kind=kind;
        void Row(string key,string label,string value)
        {
            int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(GridLength.Auto));
            var text=new TextBlock{Text=label,Margin=new(0,4,10,4),VerticalAlignment=VerticalAlignment.Center};
            var box=new TextBox{Text=value,Margin=new(0,4,0,4)};Inputs[key]=box;
            AutomationProperties.SetAutomationId(box,"BodyEdit_"+key);
            Grid.SetRow(text,row);Grid.SetRow(box,row);Grid.SetColumn(box,1);grid.Children.Add(text);grid.Children.Add(box);
        }
        void AddRow(string label,Control element)
        {
            int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(GridLength.Auto));
            var text=new TextBlock{Text=label,Margin=new(0,4,10,4),VerticalAlignment=VerticalAlignment.Center};
            Grid.SetRow(text,row);Grid.SetRow(element,row);Grid.SetColumn(element,1);grid.Children.Add(text);grid.Children.Add(element);
        }
        CheckBox Check(string label,bool value){var box=new CheckBox{Content=label,IsChecked=value,Margin=new(0,8,0,0)};AddRow("",box);return box;}
        ComboBox Choice(IReadOnlyList<string> items,int selected)=>
            new(){ItemsSource=items,SelectedIndex=selected,Margin=new(0,4,0,4),HorizontalAlignment=HorizontalAlignment.Stretch};
        ComboBox SketchRow(SketchId? selected)
        {
            var choices=sketches??[];
            var box=new ComboBox{ItemsSource=choices,Margin=new(0,4,0,4),HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemTemplate=new FuncDataTemplate<BodyEditSketch>((sketch,_)=>new TextBlock{Text=sketch?.Name}),
                SelectedItem=choices.FirstOrDefault(s=>s.Id==selected)??choices.LastOrDefault()};
            AddRow(T("Sketch","Sketch"),box);return box;
        }
        switch(kind)
        {
            case "Move":
                Row("dx","ΔX (mm)","0");Row("dy","ΔY (mm)","0");Row("dz","ΔZ (mm)","0");
                Row("angle",T("RotationAngleDegrees","Rotation (°)"),"0");
                PlaneChoice=Choice(["X","Y","Z"],2);
                AddRow(T("BodyRotationAxis","Rotation axis"),PlaneChoice);
                Copy=Check(T("KeepOriginalCopy","Keep the original (copy)"),false);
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
                Flip=Check(T("DraftStepsContinuous","Steps continue without ledges"),(current as SideDraftRecipe)?.Continuous??false);
                break;
            case "ThinWall":
                Row("t",T("ThicknessMm","Thickness (mm)"),F((current as ThinWallRecipe)?.Thickness??1));
                break;
            case "Split":
            {
                var (index,offset)=current is SplitRecipe split?BodyEditDialog.PlaneChoice(split.Plane):(0,0);
                PlaneChoice=Choice(["XY","XZ","YZ"],index);
                AddRow(T("SplitPlane","Plane"),PlaneChoice);Row("offset",T("PlaneOffset","Offset (mm)"),F(offset));
                break;
            }
            case "CurvePattern":
            {
                var p=current as CurvePatternRecipe;
                SketchChoice=SketchRow(p?.Path.Source?.Sketch);Row("count",T("CopyCount","Copies"),(p?.Count??4).ToString(CultureInfo.CurrentCulture));
                Align=Check(T("AlignToCurve","Turn copies with the curve"),p?.AlignToCurve??true);
                Fuse=Check(T("FuseCopies","Join the copies into one solid"),p?.Fuse??false);
                break;
            }
            case "Rib":
            {
                var r=current as RibRecipe;
                SketchChoice=SketchRow(r?.Path.Source?.Sketch);Row("t",T("ThicknessMm","Thickness (mm)"),F(r?.Thickness??2));
                Flip=Check(T("FlipRibSide","Fill the other side of the lines"),r?.Flip??false);
                break;
            }
            default:throw new ArgumentOutOfRangeException(nameof(kind));
        }
        OkButton=new Button{Content=Strings.Confirm,IsDefault=true,MinWidth=90,Margin=new(0,0,8,0),HorizontalContentAlignment=HorizontalAlignment.Center};
        CancelButton=new Button{Content=Strings.Cancel,IsCancel=true,MinWidth=90,HorizontalContentAlignment=HorizontalAlignment.Center};
        // Filled as the WPF dialog's plain buttons are (Material Design's implicit button style); the confirmation is the main one.
        OkButton.Classes.Add("accent");CancelButton.Classes.Add("Filled");
        AutomationProperties.SetAutomationId(OkButton,"BodyEditOk");AutomationProperties.SetAutomationId(CancelButton,"BodyEditCancel");
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(16,0,16,16),Children={OkButton,CancelButton}};
        Title=kind switch
        {
            "Move"=>T("MoveCopyBody","Move / copy body"),"Scale"=>T("ScaleBody","Scale body"),"Thicken"=>T("ThickenBody","Thicken"),
            "Draft"=>T("DraftFeature","Draft"),"ThinWall"=>T("ThinWallFeature","Thin wall"),
            "CurvePattern"=>T("CurvePattern","Curve pattern"),"Rib"=>T("Rib","Rib"),_=>T("SplitBody","Split body")
        };
        SizeToContent=SizeToContent.WidthAndHeight;CanResize=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        AutomationProperties.SetAutomationId(this,"BodyEditDialog");
        Content=new StackPanel{Children={grid,Error,buttons}};
        OkButton.Click+=(_,_)=>{if(TryAccept())Close(true);};
        CancelButton.Click+=(_,_)=>Close(false);
        Opened+=(_,_)=>{if(Inputs.Values.FirstOrDefault() is {} first){first.Focus();first.SelectAll();}};
    }

    // A plain number as before, or a formula with units and parameters as in every number box (2026-12-08); the reason a text is not one
    // is shown as it is.
    private double N(string key)
    {
        string text=Inputs[key].Text??"";
        if(double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out var v)&&double.IsFinite(v))return v;
        if(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&double.IsFinite(v))return v;
        var quantity=key switch{"angle"=>Cadoryx.ViewModels.NumberQuantity.Angle,"factor" or "count"=>Cadoryx.ViewModels.NumberQuantity.Plain,_=>Cadoryx.ViewModels.NumberQuantity.Length};
        return Cadoryx.ViewModels.NumberExpression.TryEvaluate(text,quantity,out v,out string why)?v:throw new FormatException(why);
    }
    private SketchId Sketch()=>(SketchChoice?.SelectedItem as BodyEditSketch)?.Id??throw new InvalidOperationException(T("ChoosePathSketch","Draw the curve in a sketch of this part, then choose it."));

    /// <summary>Makes the request of the numbers as they are; false, with the reason under the fields, when they make none.</summary>
    internal bool TryAccept()
    {
        try
        {
            var result=kind switch
            {
                "Move"=>new MoveBodyRequest(BodyEditDialog.Delta(N("dx"),N("dy"),N("dz"),PlaneChoice!.SelectedIndex,N("angle")),Copy!.IsChecked==true),
                "Scale"=>new ScaleBodyRequest(N("factor"),new(N("cx"),N("cy"),N("cz"))),
                "Thicken"=>new ThickenBodyRequest(N("t")),
                "Draft"=>new DraftBodyRequest(N("angle")*Math.PI/180,Cadoryx.ViewModels.DraftStepText.Parse(Inputs["steps"].Text??""),Flip!.IsChecked==true&&(Inputs["steps"].Text??"").Trim().Length>0),
                "ThinWall"=>new ThinWallBodyRequest(N("t")),
                "CurvePattern"=>new CurvePatternBodyRequest(Sketch(),(int)Math.Round(N("count")),Align!.IsChecked==true,Fuse!.IsChecked==true),
                "Rib"=>new RibBodyRequest(Sketch(),N("t"),Flip!.IsChecked==true),
                _=>(BodyEditRequest)new SplitBodyRequest(BodyEditDialog.Plane(PlaneChoice!.SelectedIndex,N("offset"))),
            };
            if(BodyEditDialog.Invalid(result) is {} message){Result=null;Error.Text=message;return false;}
            Result=result;Error.Text="";return true;
        }
        catch(FormatException ex){Error.Text=ex.Message;}
        catch(InvalidOperationException ex){Error.Text=Cadoryx.ViewModels.CadMessageText.Of(ex);}
        Result=null;return false;
    }
}

/// <summary>
/// The body edits of one body: asks for the numbers in <see cref="BodyEditDialog"/> and makes the feature as one undo step
/// (Cadoryx.wpf/Views/BodyEditDialog.cs, BodyEditHost). The ribbon's Body group and the 3D view's menu "Edit body" both come here through
/// <see cref="Cadoryx.ViewModels.MainWindowViewModel.BodyEditCommand"/> (2026-12-08; before, only the menu had them).
/// </summary>
public sealed class BodyEditHost : Cadoryx.ViewModels.IBodyEditHost
{
    internal static IReadOnlyList<BodyEditSketch> PartSketches(DocumentSnapshot snapshot,DefinitionId part)=>
        snapshot.Sketches.Values.Where(s=>s.PartId==part).Select(s=>new BodyEditSketch(s.Id,s.Name)).ToArray();

    public async Task EditAsync(Cadoryx.ViewModels.CadDocumentViewModel document,BodyId body,string kind)
    {
        if(Cadoryx.Ava.Controls.MainWindows.Main is not {} owner)return;
        var snapshot=document.Session.Snapshot;if(!snapshot.Bodies.TryGetValue(body,out var selected))return;
        try
        {
            var request=await BodyEditDialog.Ask(owner,kind,null,PartSketches(snapshot,selected.PartId));
            if(request is null||document.IsReadOnly||document.IsClosingRequested)return;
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
