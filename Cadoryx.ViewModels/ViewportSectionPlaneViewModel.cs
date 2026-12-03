using Cadoryx.Db;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>
/// One section plane in the view, named by the axis it was added on. Its gizmo can turn it (2026-12-04), after which <see cref="Normal"/>
/// holds its normal. The fill of the cut faces is one setting for all planes (<see cref="DocumentReviewViewModel.SectionCap"/>).
/// </summary>
public partial class ViewportSectionPlaneViewModel(SectionAxis axis,double offset):ObservableObject
{
    public SectionAxis Axis {get;}=axis;
    [ObservableProperty] private bool enabled=true;
    [ObservableProperty] private double offsetMm=offset;
    [ObservableProperty] private bool reverse;
    [ObservableProperty] private bool slab;
    [ObservableProperty] private double thicknessMm=10;
    /// <summary>Null while the plane is still square to its axis.</summary>
    [ObservableProperty] private Vector3d? normal;
    public bool IsTilted=>Normal is {} n&&(n.Normalized()-SectionPlaneGeometry.BaseNormal(Axis)).Length>1e-9;
    partial void OnNormalChanged(Vector3d? value)=>OnPropertyChanged(nameof(IsTilted));
    public SectionView View=>new(Enabled,Axis,OffsetMm,Reverse,Slab?ThicknessMm:null,null,Normal);
    partial void OnOffsetMmChanging(double value)=>new SectionView(true,Axis,value).Validate();
    partial void OnThicknessMmChanging(double value)=>new SectionView(true,Axis,OffsetMm,SlabThicknessMm:value).Validate();
    partial void OnNormalChanging(Vector3d? value)=>new SectionView(true,Axis,OffsetMm,Normal:value).Validate();
}
