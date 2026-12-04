using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Db;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class DocumentReviewViewModel
{
    public ObservableCollection<ViewportSectionPlaneViewModel> SectionPlanes {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveViewportSectionCommand))] private ViewportSectionPlaneViewModel? activeSectionPlane;
    /// <summary>How the cut faces of every section plane are filled (2026-12-04: one setting for all planes).</summary>
    [ObservableProperty,NotifyPropertyChangedFor(nameof(SectionFillEnabled))] private SectionCapAppearance sectionCap=new();
    private bool synchronizingSectionPlanes;
    private bool HasActiveSectionPlane=>ActiveSectionPlane is not null;
    public IReadOnlyList<SectionView> SectionSnapshots=>SectionPlanes.Count>0?SectionPlanes.Select(row=>row.View with{Cap=SectionCap}).ToArray():[Section];
    /// <summary>The ribbon's fill switch: whether the cut faces get their fill color.</summary>
    public bool SectionFillEnabled
    {
        get=>SectionCap.Fill;
        set{if(SectionCap.Fill!=value)SectionCap=SectionCap with{Fill=value};}
    }
    partial void OnSectionCapChanging(SectionCapAppearance value){ArgumentNullException.ThrowIfNull(value);value.Validate();}
    partial void OnSectionCapChanged(SectionCapAppearance value)
    {
        if(synchronizingSectionPlanes)return;
        Section=Section with{Cap=value};SectionChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Adds a plane square to the axis through the middle of the model, or chooses the one already there; starts the section mode.</summary>
    [RelayCommand] private void AddViewportSection(string? axis)
    {
        if(!Enum.TryParse<SectionAxis>(axis,out var selected)||!Enum.IsDefined(selected))return;
        if(!IsViewportSection)
        {
            if(!CanStartViewportReview())return;
            EndViewportReview();IsViewportSection=true;
        }
        var row=SectionPlanes.FirstOrDefault(plane=>plane.Axis==selected);
        if(row is null)
        {
            var saved=SectionAxis; // Compute this axis's own finite world range.
            synchronizingSectionPlanes=true;
            try{SectionAxis=selected;var range=AxisRange(selected);row=new(selected,(range.Min+range.Max)/2);SectionAxis=saved;}
            finally{synchronizingSectionPlanes=false;}
            row.PropertyChanged+=OnSectionPlaneEdited;SectionPlanes.Add(row);
        }
        ActiveSectionPlane=row;LoadActiveSectionPlane();
    }
    [RelayCommand(CanExecute=nameof(HasActiveSectionPlane))] private void RemoveViewportSection()
    {
        if(ActiveSectionPlane is not {} row)return;
        row.PropertyChanged-=OnSectionPlaneEdited;SectionPlanes.Remove(row);
        ActiveSectionPlane=SectionPlanes.LastOrDefault();
        if(ActiveSectionPlane is null){Section=new(Cap:SectionCap);SectionEnabled=false;SectionChanged?.Invoke(this,EventArgs.Empty);}
    }
    /// <summary>A press on a plane's sheet in the view makes it the one its gizmo moves.</summary>
    public void SelectViewportSection(SectionAxis axis)
    {
        if(!IsViewportSection||SectionPlanes.FirstOrDefault(plane=>plane.Axis==axis) is not {} row)return;
        ActiveSectionPlane=row;
    }
    /// <summary>
    /// The plane the gizmo was dragged to: moved along its normal or turned about an axis in it. The offset is kept within the model's
    /// range along the new normal, so the plane cannot be lost beyond the model.
    /// </summary>
    public void MoveViewportSectionPlane(SectionAxis axis,Vector3d normal,double offset)
    {
        if(!IsViewportSection||ActiveSectionPlane is not {} row||row.Axis!=axis||!double.IsFinite(offset)||
            !double.IsFinite(normal.X)||!double.IsFinite(normal.Y)||!double.IsFinite(normal.Z)||normal.Length<1e-9)return;
        var unit=normal.Normalized();
        synchronizingSectionPlanes=true;
        try
        {
            row.Normal=(unit-SectionPlaneGeometry.BaseNormal(axis)).Length<1e-12?null:unit;
            OnPropertyChanged(nameof(SectionMinimum));OnPropertyChanged(nameof(SectionMaximum));
            SectionOffsetMm=Math.Clamp(offset,SectionMinimum,SectionMaximum);
        }
        finally{synchronizingSectionPlanes=false;}
        ApplySection();
    }
    partial void OnActiveSectionPlaneChanged(ViewportSectionPlaneViewModel? value)=>LoadActiveSectionPlane();
    private void LoadActiveSectionPlane()
    {
        if(ActiveSectionPlane is not {} row)return;
        synchronizingSectionPlanes=true;
        try
        {
            SectionAxis=row.Axis;SectionEnabled=row.Enabled;SectionOffsetMm=row.OffsetMm;
            SectionReverse=row.Reverse;SlabEnabled=row.Slab;SlabThicknessMm=row.ThicknessMm;Section=row.View with{Cap=SectionCap};
        }
        finally{synchronizingSectionPlanes=false;}
        OnPropertyChanged(nameof(SectionMinimum));OnPropertyChanged(nameof(SectionMaximum));
        SectionChanged?.Invoke(this,EventArgs.Empty);
    }
    private void OnSectionPlaneEdited(object? sender,PropertyChangedEventArgs e)
    {
        if(synchronizingSectionPlanes)return;
        if(ReferenceEquals(sender,ActiveSectionPlane))LoadActiveSectionPlane();
        else SectionChanged?.Invoke(this,EventArgs.Empty);
    }
    private void StoreActiveSectionPlane(SectionView view)
    {
        if(synchronizingSectionPlanes||ActiveSectionPlane is not {} row)return;
        synchronizingSectionPlanes=true;
        try
        {
            row.Enabled=view.Enabled;row.OffsetMm=view.OffsetMm;row.Reverse=view.Reverse;
            row.Slab=view.SlabThicknessMm.HasValue;if(view.SlabThicknessMm is {} thickness)row.ThicknessMm=thickness;
        }
        finally{synchronizingSectionPlanes=false;}
    }
    private void ClearSectionPlanes()
    {
        foreach(var row in SectionPlanes)row.PropertyChanged-=OnSectionPlaneEdited;
        SectionPlanes.Clear();ActiveSectionPlane=null;
    }
    partial void OnSectionEnabledChanged(bool value){if(IsViewportSection&&!synchronizingSectionPlanes)ApplySection();}
    partial void OnSlabEnabledChanged(bool value){if(IsViewportSection&&!synchronizingSectionPlanes)ApplySection();}
    partial void OnSlabThicknessMmChanged(double value){if(IsViewportSection&&!synchronizingSectionPlanes)ApplySection();}
}
