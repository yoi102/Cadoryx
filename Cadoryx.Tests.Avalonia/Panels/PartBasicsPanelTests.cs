using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Db.Features;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09; WPF: EditorWindowTests.TheRevolveAndHelixFormsShowTheirEndsAndValuesInTheProperties):
/// the revolution's ends, and the helix and spring values, in the Properties panel's tool form.
/// </summary>
public sealed class PartBasicsPanelTests
{
    [AvaloniaFact]
    public async Task TheRevolveAndHelixFormsShowTheirEndsAndValuesInTheProperties()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        Control Named(string name)=>PanelSession.Named<Control>(modeling,name);

        // The revolution: its end, the angle, and the second angle only for two directions.
        document.StartSketchFeature("Revolve");document.SketchFeatureResult="NewBody";await PanelSession.Settle();
        var end=(ComboBox)Named("RevolveEndInput");
        Assert.True(PanelSession.Shown(end));Assert.Equal("Angle",end.SelectedValue);
        Assert.True(PanelSession.Shown(Named("RevolveAngleInput")));Assert.True(PanelSession.Shown(Named("RevolveReverseInput")));
        Assert.False(PanelSession.Shown(Named("RevolveSecondAngleInput")));Assert.False(PanelSession.Shown(Named("RevolvePickLimitButton")));
        end.SelectedIndex=document.RevolveEndChoices.ToList().FindIndex(c=>c.Key=="TwoSides");await PanelSession.Settle();
        Assert.Equal("TwoSides",document.RevolveEnd);
        Assert.True(PanelSession.Shown(Named("RevolveSecondAngleInput")));Assert.False(PanelSession.Shown(Named("RevolveReverseInput")));
        ((NumericUpDown)Named("RevolveSecondAngleInput")).Value=30;await PanelSession.Settle();
        Assert.Equal(30,document.RevolveSecondAngle);
        document.AngleDegrees=90;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var revolution=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is RevolveRecipe);
        Assert.Equal(ExtrusionSide.TwoSides,((RevolveRecipe)revolution.Recipe).Side);
        // Opened from the tree, the form shows the end it was made with.
        document.EditFeature(revolution.Id);await PanelSession.Settle();
        Assert.Equal("TwoSides",end.SelectedValue);Assert.Equal(30m,((NumericUpDown)Named("RevolveSecondAngleInput")).Value);
        document.CancelModeling();await PanelSession.Settle();

        // The helix: its values while the tool works; the height only when it defines the helix; a spring adds its profile and wire.
        document.StartTool("Helix");await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("HelixSection")));Assert.False(PanelSession.Shown(Named("RevolveEndInput")));
        Assert.True(PanelSession.Shown(Named("HelixRadiusInput")));Assert.True(PanelSession.Shown(Named("HelixPitchInput")));Assert.False(PanelSession.Shown(Named("HelixHeightInput")));
        Assert.True(PanelSession.Shown(Named("HelixPickFaceButton")));Assert.False(PanelSession.Shown(Named("SpringWireInput")));
        Assert.Equal("Origin",Assert.IsType<Cadoryx.ViewModels.HelixPlaneChoice>(((ComboBox)Named("HelixPlaneInput")).SelectedItem).Key);
        var defined=(ComboBox)Named("HelixDefinedByInput");
        defined.SelectedIndex=document.HelixInputs.ToList().FindIndex(c=>c.Key==nameof(HelixInput.HeightAndRevolutions));await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("HelixHeightInput")));Assert.False(PanelSession.Shown(Named("HelixPitchInput")));
        ((NumericUpDown)Named("HelixRadiusInput")).Value=7;await PanelSession.Settle();Assert.Equal(7,document.HelixRadius);
        var shape=(ComboBox)Named("HelixShapeInput");
        shape.SelectedIndex=1;await PanelSession.Settle();
        Assert.True(document.IsSpiral);Assert.False(PanelSession.Shown(Named("HelixTaperInput")));Assert.False(PanelSession.Shown(Named("HelixDefinedByInput")));
        document.CancelModeling();await PanelSession.Settle();
        Assert.False(PanelSession.Shown(Named("HelixSection")));
        document.StartTool("Spring");await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("SpringProfileInput")));Assert.True(PanelSession.Shown(Named("SpringWireInput")));
        document.CancelModeling();
    }
}
