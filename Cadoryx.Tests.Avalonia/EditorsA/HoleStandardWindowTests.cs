using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Views;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsA.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsA;

/// <summary>
/// The hole window's standard, type, size and fit, the fastener's seat and the slot, and the thread on a cylinder (2026-12-09,
/// docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2), opened from the main view model: the pickers show the view model's lists and choices,
/// what a choice does not use is hidden, and one Enter keeps the thread.
/// </summary>
[Collection(EditorsACollection.Name)]
public sealed class HoleStandardWindowTests
{
    [AvaloniaFact]
    public async Task TheHoleWindowShowsTheSizesOfTheTypeChosenTheSeatAndTheSlot()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<HoleEditorWindow>(()=>h.Main.EditHolesCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(2,window.StandardPicker.ItemCount);Assert.Equal(4,window.KindPicker.ItemCount);
        Assert.Same(editor.Kinds[0],window.KindPicker.SelectedItem);
        // A size of one's own: no standard size, no thread; a slot can be made.
        Assert.False(window.StandardFields.IsEffectivelyVisible);Assert.False(window.ThreadFields.IsEffectivelyVisible);
        Assert.True(window.SlotInput.IsEffectivelyVisible);Assert.False(window.SlotFields.IsEffectivelyVisible);Assert.False(window.SeatFields.IsEffectivelyVisible);

        window.KindPicker.SelectedItem=editor.Kinds.Single(k=>k.Value==HoleKind.Clearance);await Settle();
        Assert.Equal(HoleKind.Clearance,editor.Kind);Assert.True(window.StandardFields.IsEffectivelyVisible);Assert.False(window.DiameterInput.IsEffectivelyEnabled);
        Assert.Equal(editor.ClearanceSizes.Count,window.NominalPicker.ItemCount);
        window.NominalPicker.SelectedItem="M10";await Settle();
        Assert.Equal("M10",editor.ClearanceSize);Assert.Equal(11,editor.Diameter);Assert.Equal(11m,window.DiameterInput.Value);
        window.StandardPicker.SelectedItem=editor.Standards.Single(s=>s.Value==HoleStandard.UnifiedInch);await Settle();
        Assert.Equal(editor.ClearanceSizes.Count,window.NominalPicker.ItemCount);Assert.Equal("1/4",window.NominalPicker.SelectedItem);

        // The fastener of a counterbore gives its sizes; none lets them be typed.
        window.StandardPicker.SelectedItem=editor.Standards.Single(s=>s.Value==HoleStandard.IsoMetric);await Settle();
        window.NominalPicker.SelectedItem="M6";window.HeadPicker.SelectedItem=editor.Heads.Single(x=>x.Value==HoleHead.Counterbore);await Settle();
        Assert.True(window.SeatFields.IsEffectivelyVisible);Assert.False(window.SeatSizePicker.IsEffectivelyVisible);
        Assert.Equal("",editor.SeatChoice);Assert.True(window.HeadDiameterInput.IsEffectivelyEnabled);
        window.SeatPicker.SelectedItem=editor.Seats.Single(s=>s.Fastener==FastenerSeats.SocketHeadCapScrew);await Settle();
        var seat=FastenerSeats.Find(FastenerSeats.SocketHeadCapScrew,"M6")!;
        Assert.Equal(FastenerSeats.SocketHeadCapScrew,editor.SeatFastener);Assert.False(window.HeadDiameterInput.IsEffectivelyEnabled);
        Assert.Equal(DoubleDecimalConverter.Written(seat.DiameterMm),window.HeadDiameterInput.Value);Assert.Equal(editor.SeatDescription,window.SeatDescriptionText.Text);
        window.SeatPicker.SelectedItem=editor.Seats[0];await Settle();
        Assert.Null(editor.SeatFastener);Assert.True(window.HeadDiameterInput.IsEffectivelyEnabled);

        window.SlotInput.IsChecked=true;await Settle();
        Assert.True(editor.IsSlot);Assert.True(window.SlotFields.IsEffectivelyVisible);Assert.Equal(DoubleDecimalConverter.Written(editor.SlotLength),window.SlotLengthInput.Value);
        // A tapped hole has its thread's fields and no slot; a pipe thread is only drawn.
        window.KindPicker.SelectedItem=editor.Kinds.Single(k=>k.Value==HoleKind.Tapped);await Settle();
        Assert.True(window.ThreadFields.IsEffectivelyVisible);Assert.False(window.SlotInput.IsEffectivelyVisible);Assert.False(window.SlotFields.IsEffectivelyVisible);
        Assert.True(window.ThreadRepresentationPicker.IsEffectivelyVisible);Assert.Equal(editor.ThreadDescription,window.ThreadDescriptionText.Text);
        window.KindPicker.SelectedItem=editor.Kinds.Single(k=>k.Value==HoleKind.Pipe);await Settle();
        Assert.False(window.ThreadRepresentationPicker.IsEffectivelyVisible);Assert.Equal("G 1/4",window.ThreadNominalPicker.SelectedItem);
        window.NameInput.Focus();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
    }

    [AvaloniaFact]
    public async Task TheThreadWindowTakesThePickedShaftAndKeepsTheThreadWithOneEnter()
    {
        await using var h=await StartAsync((new CylinderRecipe(5,30,RigidTransform3d.Identity),"Shaft"));
        var window=await h.OpenAsync<ThreadFeatureEditorWindow>(()=>h.Main.ThreadFeatureCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.ThreadFeature,window.Title);
        AssertKeysButtonsHidden(window);
        Assert.Equal(Strings.ThreadFeatureNoFace,window.FaceText.Text);Assert.False(window.SizeFields.IsEffectivelyVisible);
        // The main view's pick: the shaft's round face, clicked near its top.
        var kernel=h.Services.GetRequiredService<IGeometryKernel>();var snapshot=h.Document.Session.Snapshot;
        var body=snapshot.Bodies.Values.Single();var path=snapshot.EnumerateOccurrences().Single().Path;
        var page=await ((IDatumGeometryResolver)kernel).InspectDatumSourcesAsync(snapshot,body.Producer!.Value,body.Geometry.Revision,h.Document.Session.Assets,0,50);
        (int Index,string Fingerprint)? round=null;
        foreach(var slot in page.Items.Where(s=>s.Selection is not null&&s.ShapeKind.Contains("face",StringComparison.OrdinalIgnoreCase)))
            if((await ((IPickedGeometryResolver)kernel).ResolvePickedGeometryAsync(snapshot,path,body.Id,slot.Index,slot.Selection!.Fingerprint,h.Document.Session.Assets)).Kind==PickedGeometryKind.Axis)
            {round=(slot.Index,slot.Selection.Fingerprint);break;}
        Assert.NotNull(round);
        var picking=editor.PickFaceCommand.ExecuteAsync(null);await Settle();
        Assert.True(h.Document.IsModelPickPending);
        h.Document.ReceiveModelPick(new(path,body.Id,round.Value.Index,round.Value.Fingerprint,new(5,0,29),new(5,0,29)));
        await picking;await Until(()=>editor.CanConfirm,()=>editor.Status);
        Assert.True(window.SizeFields.IsEffectivelyVisible);Assert.Equal(3,window.SizePicker.ItemCount);Assert.Equal(editor.FaceDescription,window.FaceText.Text);
        window.SizePicker.SelectedItem="M10x1.25";window.LengthInput.Value=12;await Settle();
        Assert.Equal(("M10x1.25",12d),(editor.Size,editor.Length));Assert.True(window.RepresentationPicker.IsEffectivelyVisible);
        await editor.PreviewCommand.ExecuteAsync(null);await Settle();Assert.True(editor.CanConfirm,editor.Status);
        window.NameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        var recipe=(ThreadFeatureRecipe)h.Document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is ThreadFeatureRecipe).Recipe;
        Assert.Equal(("M10x1.25",12d,true),(recipe.Size.Size,recipe.Thread.DepthMm,recipe.External));
    }
}
