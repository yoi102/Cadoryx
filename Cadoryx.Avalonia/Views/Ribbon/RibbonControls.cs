using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Cadoryx.ViewModels;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cadoryx.Ava.Views.Ribbon;

/// <summary>
/// What a ribbon command shows (Cadoryx.wpf/Views/MainRibbonView.xaml, 2026-12-01: every command shows its name). Large, for the most
/// used ones: a 22 px icon over its name, which takes two lines rather than widening the button. Small: a 16 px icon beside its name; three
/// stack in a group's row.
/// </summary>
internal static class RibbonContent
{
    public static Control Create(ContentControl owner,MaterialIconKind? icon,Geometry? iconData,bool large,StyledProperty<string?> label)
    {
        double size=large?22:16;
        Control glyph=icon is {} kind?new MaterialIcon{Kind=kind,Width=size,Height=size}:new StrokeIcon{Data=iconData,Width=size,Height=size};
        var text=new TextBlock();
        text[!TextBlock.TextProperty]=owner[!label];
        if(large)
        {
            glyph.HorizontalAlignment=HorizontalAlignment.Center;
            text.FontSize=11;text.Margin=new(0,3,0,0);text.MaxWidth=72;text.TextWrapping=TextWrapping.Wrap;
            text.TextAlignment=TextAlignment.Center;text.HorizontalAlignment=HorizontalAlignment.Center;text.LineHeight=13;
            return new StackPanel{Children={glyph,text}};
        }
        glyph.Margin=new(0,0,5,0);glyph.VerticalAlignment=VerticalAlignment.Center;
        text.FontSize=12;text.VerticalAlignment=VerticalAlignment.Center;
        return new StackPanel{Orientation=Orientation.Horizontal,Children={glyph,text}};
    }
}

/// <summary>
/// A ribbon button: an icon and its name (<see cref="Icon"/>, <see cref="Label"/>), large or small. It is styled as a Button (selectors
/// match the style key, not the class), so the ribbon's styles select it by the pseudo-class <c>:ribbon</c>, and the two sizes by
/// <c>:large</c>.
/// </summary>
public class RibbonButton : Button
{
    public RibbonButton(){PseudoClasses.Set(":ribbon",true);}
    public static readonly StyledProperty<MaterialIconKind?> IconProperty=AvaloniaProperty.Register<RibbonButton,MaterialIconKind?>(nameof(Icon));
    public static readonly StyledProperty<Geometry?> IconDataProperty=AvaloniaProperty.Register<RibbonButton,Geometry?>(nameof(IconData));
    public static readonly StyledProperty<string?> LabelProperty=AvaloniaProperty.Register<RibbonButton,string?>(nameof(Label));
    public static readonly StyledProperty<bool> IsLargeProperty=AvaloniaProperty.Register<RibbonButton,bool>(nameof(IsLarge));
    public MaterialIconKind? Icon {get=>GetValue(IconProperty);set=>SetValue(IconProperty,value);}
    /// <summary>An outline drawn in a 24 x 24 box, for an icon Material Design does not have.</summary>
    public Geometry? IconData {get=>GetValue(IconDataProperty);set=>SetValue(IconDataProperty,value);}
    public string? Label {get=>GetValue(LabelProperty);set=>SetValue(LabelProperty,value);}
    public bool IsLarge {get=>GetValue(IsLargeProperty);set=>SetValue(IsLargeProperty,value);}
    protected override Type StyleKeyOverride=>typeof(Button);
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==IconProperty||change.Property==IconDataProperty||change.Property==IsLargeProperty)
        {
            PseudoClasses.Set(":large",IsLarge);
            if(Icon is not null||IconData is not null)Content=RibbonContent.Create(this,Icon,IconData,IsLarge,LabelProperty);
        }
    }
}

/// <summary>
/// A toggle whose state is the view model's: with a command, a click runs the command and the bound <see cref="ToggleButton.IsChecked"/>
/// shows what it made of it; the toggle does not change itself first. Clicking the display mode that is on leaves it on (as the WPF
/// interface's test of the display toggles asks), and a command that cannot run leaves the toggle as it was. Without a command it toggles
/// as any other (a two-way bound option).
/// </summary>
public class CommandToggle : ToggleButton
{
    protected override Type StyleKeyOverride=>typeof(ToggleButton);
    protected override void Toggle(){if(Command is null)base.Toggle();}
}

/// <summary>A ribbon toggle (the WPF interface's RibbonModeToggle and RibbonSmallToggle): an icon and its name, framed while it is on.</summary>
public class RibbonToggle : CommandToggle
{
    public RibbonToggle(){PseudoClasses.Set(":ribbon",true);}
    public static readonly StyledProperty<MaterialIconKind?> IconProperty=RibbonButton.IconProperty.AddOwner<RibbonToggle>();
    public static readonly StyledProperty<Geometry?> IconDataProperty=RibbonButton.IconDataProperty.AddOwner<RibbonToggle>();
    public static readonly StyledProperty<string?> LabelProperty=RibbonButton.LabelProperty.AddOwner<RibbonToggle>();
    public static readonly StyledProperty<bool> IsLargeProperty=RibbonButton.IsLargeProperty.AddOwner<RibbonToggle>();
    public MaterialIconKind? Icon {get=>GetValue(IconProperty);set=>SetValue(IconProperty,value);}
    public Geometry? IconData {get=>GetValue(IconDataProperty);set=>SetValue(IconDataProperty,value);}
    public string? Label {get=>GetValue(LabelProperty);set=>SetValue(LabelProperty,value);}
    public bool IsLarge {get=>GetValue(IsLargeProperty);set=>SetValue(IsLargeProperty,value);}
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==IconProperty||change.Property==IconDataProperty||change.Property==IsLargeProperty)
        {
            PseudoClasses.Set(":large",IsLarge);
            if(Icon is not null||IconData is not null)Content=RibbonContent.Create(this,Icon,IconData,IsLarge,LabelProperty);
        }
    }
}

/// <summary>
/// An outline icon in the text colour around it (the WPF ribbon's WireframeIcon: a Path in a 24 x 24 grid in a Viewbox, stroked with the
/// button's foreground). It follows the foreground the button's template gives its content, as the Material icons do.
/// </summary>
public sealed class StrokeIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty=AvaloniaProperty.Register<StrokeIcon,Geometry?>(nameof(Data));
    public static readonly StyledProperty<double> StrokeThicknessProperty=AvaloniaProperty.Register<StrokeIcon,double>(nameof(StrokeThickness),1.6);
    public Geometry? Data {get=>GetValue(DataProperty);set=>SetValue(DataProperty,value);}
    public double StrokeThickness {get=>GetValue(StrokeThicknessProperty);set=>SetValue(StrokeThicknessProperty,value);}
    static StrokeIcon(){AffectsRender<StrokeIcon>(DataProperty,StrokeThicknessProperty,TextElement.ForegroundProperty);}
    public override void Render(DrawingContext context)
    {
        if(Data is not {} data||Bounds.Width<=0||Bounds.Height<=0)return;
        double scale=Math.Min(Bounds.Width,Bounds.Height)/24;
        var pen=new Pen(TextElement.GetForeground(this),StrokeThickness){LineJoin=PenLineJoin.Round};
        using(context.PushTransform(Matrix.CreateScale(scale,scale)))context.DrawGeometry(null,pen,data);
    }
}

/// <summary>
/// The ribbon commands that start a modeling tool or an editor; Space or Enter in the viewport runs the last one again. File, history,
/// view and display commands are not repeated (Cadoryx.wpf/Views/MainRibbonView.xaml.cs, RepeatableCommands). The WPF ribbon read the
/// name from the button's binding path; here the commands come from the view model through this explicit table (NativeAOT).
/// </summary>
public static class RibbonCommands
{
    public static readonly IReadOnlyDictionary<string,Func<MainWindowViewModel,ICommand>> Repeatable=new Dictionary<string,Func<MainWindowViewModel,ICommand>>(StringComparer.Ordinal)
    {
        ["StartToolCommand"]=m=>m.StartToolCommand,["StartSketchFeatureCommand"]=m=>m.StartSketchFeatureCommand,["NewSketchCommand"]=m=>m.NewSketchCommand,
        ["SurfaceEditCommand"]=m=>m.SurfaceEditCommand,["WeldmentCommand"]=m=>m.WeldmentCommand,["SweepCommand"]=m=>m.SweepCommand,
        ["LoftCommand"]=m=>m.LoftCommand,["SketchOnFaceCommand"]=m=>m.SketchOnFaceCommand,["ShellCommand"]=m=>m.ShellCommand,
        ["DraftCommand"]=m=>m.DraftCommand,["SolidOffsetCommand"]=m=>m.SolidOffsetCommand,["PlanarPushPullCommand"]=m=>m.PlanarPushPullCommand,
        ["OffsetFacesCommand"]=m=>m.OffsetFacesCommand,["DefeatureCommand"]=m=>m.DefeatureCommand,["ContourFilletCommand"]=m=>m.ContourFilletCommand,
        ["ContourChamferCommand"]=m=>m.ContourChamferCommand,["LocalFeatureCommand"]=m=>m.LocalFeatureCommand,["SheetMetalCommand"]=m=>m.SheetMetalCommand,
        ["StandardPartsCommand"]=m=>m.StandardPartsCommand,["MechanismCommand"]=m=>m.MechanismCommand,["StaticStudyCommand"]=m=>m.StaticStudyCommand,
        ["CamCommand"]=m=>m.CamCommand,["EditHolesCommand"]=m=>m.EditHolesCommand,["EditExtrusionsCommand"]=m=>m.EditExtrusionsCommand,
        ["EditRepetitionsCommand"]=m=>m.EditRepetitionsCommand,["EditDatumsCommand"]=m=>m.EditDatumsCommand,
        ["EditAssemblyRepetitionsCommand"]=m=>m.EditAssemblyRepetitionsCommand,["EditParametersCommand"]=m=>m.EditParametersCommand,
        ["BodyEditCommand"]=m=>m.BodyEditCommand,
        ["ThreadFeatureCommand"]=m=>m.ThreadFeatureCommand,
    };
    /// <summary>The name of <paramref name="command"/> when it is one of the repeatable commands of <paramref name="main"/>; null otherwise.</summary>
    public static string? RepeatableName(MainWindowViewModel main,ICommand command)=>
        Repeatable.FirstOrDefault(entry=>ReferenceEquals(entry.Value(main),command)).Key;
}
