using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class DocumentReviewViewModel
{
    public ObservableCollection<ViewportSectionPlaneViewModel> SectionPlanes {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveViewportSectionCommand))] private ViewportSectionPlaneViewModel? activeSectionPlane;
    private bool synchronizingSectionPlanes;
    private bool HasActiveSectionPlane=>ActiveSectionPlane is not null;
    public IReadOnlyList<SectionView> SectionSnapshots=>SectionPlanes.Count>0?SectionPlanes.Select(row=>row.View).ToArray():[Section];
    [RelayCommand] private void AddViewportSection(string? axis)
    {
        if(!Enum.TryParse<SectionAxis>(axis,out var selected)||!Enum.IsDefined(selected))return;
        var row=SectionPlanes.FirstOrDefault(plane=>plane.Axis==selected);
        if(row is null)
        {
            var saved=SectionAxis; // Compute this axis's own finite world range.
            synchronizingSectionPlanes=true;
            try{SectionAxis=selected;var range=SectionRange();row=new(selected,(range.Min+range.Max)/2);SectionAxis=saved;}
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
        if(ActiveSectionPlane is null){Section=new();SectionEnabled=false;SectionChanged?.Invoke(this,EventArgs.Empty);}
    }
    partial void OnActiveSectionPlaneChanged(ViewportSectionPlaneViewModel? value)=>LoadActiveSectionPlane();
    private void LoadActiveSectionPlane()
    {
        if(ActiveSectionPlane is not {} row)return;
        synchronizingSectionPlanes=true;
        try
        {
            SectionAxis=row.Axis;SectionEnabled=row.Enabled;SectionOffsetMm=row.OffsetMm;
            SectionReverse=row.Reverse;SlabEnabled=row.Slab;SlabThicknessMm=row.ThicknessMm;Section=row.View;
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
            var cap=view.Cap??new SectionCapAppearance(SectionFill.None);
            row.Fill=cap.Fill;row.Hatch=cap.Hatch;row.CapArgb=cap.Argb;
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
