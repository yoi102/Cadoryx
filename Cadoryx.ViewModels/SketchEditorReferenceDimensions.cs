using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Sketching;
using CommunityToolkit.Mvvm.Input;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// Reference (driven) dimensions in the sketch editor (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09), as SOLIDWORKS'
/// driven dimensions and FreeCAD's reference constraints. "Driving / reference" turns the selected dimension into one that shows,
/// in brackets, the value the geometry has without driving it, or makes it drive again with that value, so nothing moves. A
/// dimension added where the sketch already fixes what it measures becomes a reference dimension at once, where SOLIDWORKS asks.
/// </summary>
public partial class SketchEditorViewModel
{
    /// <summary>A dimension just added was made a reference dimension because it would have over-defined the sketch.</summary>
    public event EventHandler<SketchConstraintId>? DimensionMadeReference;
    /// <summary>The check of the last dimension added (done when it has finished).</summary>
    public Task ReferenceCheck {get;private set;}=Task.CompletedTask;
    private bool SelectedIsReference=>Sketch.Constraints.FirstOrDefault(c=>c.Id==SelectedConstraint?.Id) is {IsReference:true};
    private bool CanToggleReference=>CanEdit&&Sketch.Constraints.FirstOrDefault(c=>c.Id==SelectedConstraint?.Id) is {} c&&SketchReferenceDimensions.Applies(c);

    /// <summary>The selected dimension becomes a reference dimension, or drives again; either way with the value the geometry has.</summary>
    [RelayCommand(CanExecute=nameof(CanToggleReference))]
    private void ToggleReference()
    {
        if(SelectedConstraint is not {} item||Sketch.Constraints.FirstOrDefault(c=>c.Id==item.Id) is not {} constraint||!SketchReferenceDimensions.Applies(constraint))return;
        bool reference=!constraint.IsReference;
        // A parameter that drives the dimension would be left without anything to drive.
        if(reference&&(ParameterLinks.DrivenBy(baseline.Snapshot,ParameterTarget.Sketch(Sketch.Id,constraint.Id)) is not null||
            parameterLinks.TryGetValue(constraint.Id,out var typed)&&typed.Formula is not null)){Status=Strings.SketchReferenceLinked;return;}
        if(!MakeReference(constraint.Id,reference))return;
        Status=reference?Strings.SketchMadeReference:Strings.SketchMadeDriving;
    }

    private bool MakeReference(SketchConstraintId id,bool reference)
    {
        Mutate(d=>d.Change(s=>s with{Constraints=s.Constraints.Select(c=>c.Id==id?SketchReferenceDimensions.SetReference(s,c,reference):c).ToImmutableArray()}));
        if(Sketch.Constraints.FirstOrDefault(c=>c.Id==id) is not {} now||now.IsReference!=reference)return false;
        if(reference)parameterLinks.Remove(id);
        if(SelectedConstraint?.Id==id)
        {
            loadingInputs=true;
            try{DimensionValue=SketchConstraintEditing.Value(SketchReferenceDimensions.Current(Sketch,now))??DimensionValue;}
            finally{loadingInputs=false;}
            pendingDimension=false;LoadDimensionLink(now);
        }
        NotifyConstraintCommands();
        return true;
    }

    /// <summary>
    /// After a dimension is added: when the sketch without it solves and with it the dimension is dependent on the others (it
    /// measures what they fix already) or contradicts them, it becomes a reference dimension. Nothing happens when the sketch
    /// changed meanwhile, for example a value typed for the dimension.
    /// </summary>
    private async Task ReferenceIfOverDefiningAsync(SketchConstraintId id)
    {
        var sketch=Sketch;
        if(sketch.Constraints.FirstOrDefault(c=>c.Id==id) is not {IsEnabled:true} added||!SketchReferenceDimensions.Applies(added))return;
        var without=sketch with{Constraints=sketch.Constraints.Where(c=>c.Id!=id).ToImmutableArray()};
        SketchSolveReport before,after;
        try{before=await solver.SolveAsync(without);after=await solver.SolveAsync(sketch);}
        catch(Exception e) when(e is not OutOfMemoryException){return;}
        if(!ReferenceEquals(sketch,Sketch)||!CanEdit||!before.Succeeded)return;
        bool overDefines=!after.RedundantConstraints.IsDefault&&after.RedundantConstraints.Contains(id)||
            !after.ConflictingConstraints.IsDefault&&after.ConflictingConstraints.Contains(id);
        if(!overDefines||!MakeReference(id,true))return;
        Status=Strings.SketchDimensionMadeReference;
        DimensionMadeReference?.Invoke(this,id);
    }
}
