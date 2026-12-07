using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

namespace Cadoryx.Ava.Controls.Pickers;

/// <summary>
/// The colours chosen in the colour pickers in this session, the latest first. The WPF interface's MahApps ColorPicker keeps them in one
/// list that every picker shares (BuildInColorPalettes.RecentColors, MaximumRecentColorsCount 10): a colour is added when a picker's
/// drop-down closes, a colour chosen again moves to the front, and the oldest goes beyond ten. They are not saved.
/// </summary>
public static class RecentColors
{
    /// <summary>The most colours kept (MahApps' MaximumRecentColorsCount).</summary>
    public const int Maximum=10;
    /// <summary>The colours, the latest first.</summary>
    public static ObservableCollection<Color> Items {get;}=[];

    /// <summary>Puts <paramref name="color"/> first (MahApps' AddColorToRecentColors).</summary>
    public static void Add(Color color)
    {
        int at=Items.IndexOf(color);
        if(at==0)return;
        if(at>0)Items.Move(at,0);
        else Items.Insert(0,color);
        while(Items.Count>Maximum)Items.RemoveAt(Items.Count-1);
    }
}

/// <summary>When a picker's colour goes into the recent colours (MahApps' AddToRecentColorsTrigger).</summary>
public enum RecentColorTrigger
{
    /// <summary>When the picker's drop-down closes (MahApps' default, ColorPickerDropDownClosed).</summary>
    DropDownClosed,
    /// <summary>Whenever the picker's colour changes, the colour it shows first included (SelectedColorChanged: the WPF settings' pickers).</summary>
    ColorChanged,
}

/// <summary>
/// A row of the recent colours beside a <see cref="ColorPicker"/> (Avalonia's picker has none; MahApps' shows them in its drop-down). The
/// picker's colour is added when its drop-down closes, or whenever it changes (<see cref="Trigger"/>); a click on a colour gives it to the
/// picker. The row is empty and hidden until a colour has been added in this session; each colour's tip is its hexadecimal value.
/// </summary>
public sealed class RecentColorRow : WrapPanel
{
    public static readonly StyledProperty<ColorPicker?> PickerProperty=AvaloniaProperty.Register<RecentColorRow,ColorPicker?>(nameof(Picker));
    /// <summary>The picker the row belongs to.</summary>
    public ColorPicker? Picker{get=>GetValue(PickerProperty);set=>SetValue(PickerProperty,value);}
    public static readonly StyledProperty<RecentColorTrigger> TriggerProperty=AvaloniaProperty.Register<RecentColorRow,RecentColorTrigger>(nameof(Trigger));
    /// <summary>When the picker's colour is added: as the WPF picker beside which the row stands has it.</summary>
    public RecentColorTrigger Trigger{get=>GetValue(TriggerProperty);set=>SetValue(TriggerProperty,value);}
    private FlyoutBase? flyout;
    private bool attached;

    static RecentColorRow()
    {
        PickerProperty.Changed.AddClassHandler<RecentColorRow>((row,e)=>row.Hook(e.OldValue as ColorPicker,e.NewValue as ColorPicker));
    }
    public RecentColorRow()
    {
        Orientation=Orientation.Horizontal;VerticalAlignment=VerticalAlignment.Center;IsVisible=false;
        AutomationProperties.SetAutomationId(this,"RecentColors");
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if(!attached){RecentColors.Items.CollectionChanged+=OnRecentChanged;attached=true;}
        Refresh();
        if(Picker is {} picker){HookDropDown(picker);AddShown(picker);}
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // The list lives for the session; a row that is gone must not be kept by it.
        if(attached){RecentColors.Items.CollectionChanged-=OnRecentChanged;attached=false;}
    }

    private void Hook(ColorPicker? old,ColorPicker? picker)
    {
        if(old is not null){old.TemplateApplied-=OnTemplateApplied;old.ColorChanged-=OnColorChanged;}
        SetFlyout(null);
        if(picker is null)return;
        picker.TemplateApplied+=OnTemplateApplied;picker.ColorChanged+=OnColorChanged;
        HookDropDown(picker);
        AddShown(picker);
    }
    /// <summary>The colour a picker shows when its row meets it, which MahApps' SelectedColorChanged adds as the binding gives it.</summary>
    private void AddShown(ColorPicker picker)
    {
        if(Trigger==RecentColorTrigger.ColorChanged&&attached)RecentColors.Add(picker.Color);
    }
    private void OnColorChanged(object? sender,ColorChangedEventArgs e)
    {
        if(Trigger==RecentColorTrigger.ColorChanged&&attached)RecentColors.Add(e.NewColor);
    }
    private void OnTemplateApplied(object? sender,TemplateAppliedEventArgs e)
    {
        if(sender is ColorPicker picker)HookDropDown(picker);
    }
    /// <summary>The drop-down of the picker's template, whose closing adds the picker's colour.</summary>
    private void HookDropDown(ColorPicker picker)=>SetFlyout(picker.GetVisualDescendants().OfType<DropDownButton>().FirstOrDefault()?.Flyout);
    private void SetFlyout(FlyoutBase? value)
    {
        if(ReferenceEquals(flyout,value))return;
        if(flyout is not null)flyout.Closed-=OnDropDownClosed;
        flyout=value;
        if(flyout is not null)flyout.Closed+=OnDropDownClosed;
    }
    private void OnDropDownClosed(object? sender,EventArgs e)
    {
        if(Trigger==RecentColorTrigger.DropDownClosed&&Picker is {} picker)RecentColors.Add(picker.Color);
    }

    private void OnRecentChanged(object? sender,NotifyCollectionChangedEventArgs e)=>Refresh();
    private void Refresh()
    {
        Children.Clear();
        foreach(var color in RecentColors.Items)Children.Add(Swatch(color));
        IsVisible=Children.Count>0;
    }
    private Button Swatch(Color color)
    {
        var swatch=new Button
        {
            Padding=new Thickness(2),Margin=new Thickness(0,0,3,3),MinWidth=0,MinHeight=0,
            Content=new Border{Width=14,Height=14,CornerRadius=new CornerRadius(2),Background=new ImmutableSolidColorBrush(color),
                BorderBrush=new ImmutableSolidColorBrush(Color.FromArgb(0x60,0x80,0x80,0x80)),BorderThickness=new Thickness(1)},
            Tag=color
        };
        ToolTip.SetTip(swatch,Hex(color));
        AutomationProperties.SetAutomationId(swatch,"RecentColor");
        AutomationProperties.SetName(swatch,Hex(color));
        swatch.Click+=OnSwatchClick;
        return swatch;
    }
    private void OnSwatchClick(object? sender,RoutedEventArgs e)
    {
        if(sender is not Button {Tag:Color color}||Picker is not {} picker)return;
        picker.Color=color;
        RecentColors.Add(color);
        e.Handled=true;
    }
    /// <summary>The colour as #RRGGBB, or #AARRGGBB when it is not opaque.</summary>
    public static string Hex(Color color)=>color.A==0xFF?$"#{color.R:X2}{color.G:X2}{color.B:X2}":$"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
}
