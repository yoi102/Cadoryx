using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

public partial class ViewportSectionPlaneViewModel(SectionAxis axis,double offset):ObservableObject
{
    public SectionAxis Axis {get;}=axis;
    [ObservableProperty] private bool enabled=true;
    [ObservableProperty] private double offsetMm=offset;
    [ObservableProperty] private bool reverse;
    [ObservableProperty] private bool slab;
    [ObservableProperty] private double thicknessMm=10;
    [ObservableProperty] private SectionFill fill=SectionFill.Solid;
    [ObservableProperty] private SectionHatch hatch=SectionHatch.Diagonal45;
    [ObservableProperty] private uint capArgb=0xFFFFC76B;
    public bool UsesHatch=>Fill==SectionFill.Hatch;
    partial void OnFillChanged(SectionFill value)=>OnPropertyChanged(nameof(UsesHatch));
    partial void OnFillChanging(SectionFill value)=>new SectionCapAppearance(value,CapArgb,Hatch).Validate();
    partial void OnHatchChanging(SectionHatch value)=>new SectionCapAppearance(Fill,CapArgb,value).Validate();
    partial void OnCapArgbChanging(uint value)=>new SectionCapAppearance(Fill,value,Hatch).Validate();
    public SectionView View=>new(Enabled,Axis,OffsetMm,Reverse,Slab?ThicknessMm:null,new(Fill,CapArgb,Hatch));
    partial void OnOffsetMmChanging(double value)=>new SectionView(true,Axis,value).Validate();
    partial void OnThicknessMmChanging(double value)=>new SectionView(true,Axis,OffsetMm,SlabThicknessMm:value).Validate();
}
