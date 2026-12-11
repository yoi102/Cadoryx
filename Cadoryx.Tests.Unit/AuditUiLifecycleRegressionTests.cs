using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task PanelToolsAreMutuallyExclusiveAndUpdateSelectionLevelLock()
    {
        await using var f = new Fixture();
        await New(f.Main);
        var doc = f.Main.ActiveDocument!;

        Assert.True(doc.CanChangeSelectionLevel);
        Assert.False(doc.HasActivePanelTool);

        doc.DatumTool.Start(DatumConstructionTarget.Plane);
        Assert.True(doc.IsDatumToolActive);
        Assert.True(doc.HasActivePanelTool);
        Assert.False(doc.CanChangeSelectionLevel);

        doc.SheetMetalConversionTool.StartCommand.Execute(null);
        Assert.False(doc.IsDatumToolActive);
        Assert.True(doc.IsSheetMetalConversionActive);
        Assert.False(doc.CanChangeSelectionLevel);

        doc.EdgeFlangeTool.StartCommand.Execute(null);
        Assert.False(doc.IsSheetMetalConversionActive);
        Assert.True(doc.IsEdgeFlangeToolActive);
        Assert.False(doc.CanChangeSelectionLevel);

        doc.SketchedBend.StartCommand.Execute(null);
        Assert.False(doc.IsEdgeFlangeToolActive);
        Assert.True(doc.IsSketchedBendActive);
        Assert.False(doc.CanChangeSelectionLevel);

        doc.ComponentInsertion.StartCommand.Execute(null);
        Assert.False(doc.IsSketchedBendActive);
        Assert.True(doc.IsInsertingComponent);
        Assert.False(doc.CanChangeSelectionLevel);

        // Starting a modeling tool or viewport sketch must stop active panel tools too.
        doc.StartTool("Box");
        Assert.False(doc.IsInsertingComponent);
        Assert.False(doc.HasActivePanelTool);
        Assert.False(doc.CanChangeSelectionLevel);

        doc.CancelModeling();
        Assert.True(doc.CanChangeSelectionLevel);

        // Starting a panel tool while sketch-face pick is pending cancels the pick.
        var facePickTask = doc.PickSketchFaceAsync();
        Assert.True(doc.IsSketchFacePickPending);
        Assert.False(doc.CanChangeSelectionLevel);

        doc.DatumTool.Start(DatumConstructionTarget.Axis);
        Assert.Null(await facePickTask);
        Assert.False(doc.IsSketchFacePickPending);
        Assert.True(doc.IsDatumToolActive);

        // Starting viewport sketch stops the datum tool.
        doc.StartViewportSketch("Line");
        Assert.False(doc.IsDatumToolActive);
        Assert.True(doc.IsViewportSketching);
        doc.CancelViewportSketch();
        Assert.True(doc.CanChangeSelectionLevel);
    }

    [Fact]
    public async Task TryHandlePanelToolKeyRoutesEscapeAndEnterConsistently()
    {
        await using var f = new Fixture();
        await New(f.Main);
        var doc = f.Main.ActiveDocument!;

        doc.DatumTool.Start(DatumConstructionTarget.Plane);
        Assert.True(doc.IsDatumToolActive);

        // ComboBox focus lets the open dropdown own Enter/Escape.
        Assert.False(doc.TryHandlePanelToolKey(isEnter: true, isEscape: false, focusIsComboBox: true, focusIsTextBox: false, _ => { }));
        Assert.False(doc.TryHandlePanelToolKey(isEnter: false, isEscape: true, focusIsComboBox: true, focusIsTextBox: false, _ => { }));
        Assert.True(doc.IsDatumToolActive);

        // TextBox focus defers Enter without marking handled so the box commits typed text first.
        Action? deferred = null;
        Assert.False(doc.TryHandlePanelToolKey(isEnter: true, isEscape: false, focusIsComboBox: false, focusIsTextBox: true, a => deferred = a));
        Assert.NotNull(deferred);

        // Escape stops the active datum tool and consumes the key.
        Assert.True(doc.TryHandlePanelToolKey(isEnter: false, isEscape: true, focusIsComboBox: false, focusIsTextBox: false, _ => { }));
        Assert.False(doc.IsDatumToolActive);

        // Escape also cancels a pending sketch face pick.
        var pickTask = doc.PickSketchFaceAsync();
        Assert.True(doc.IsSketchFacePickPending);
        Assert.True(doc.TryHandlePanelToolKey(isEnter: false, isEscape: true, focusIsComboBox: false, focusIsTextBox: false, _ => { }));
        Assert.Null(await pickTask);
        Assert.False(doc.IsSketchFacePickPending);
    }

    [Fact]
    public async Task DetachStopsActivePanelToolsCancelsSketchFacePickAndGuardsGridEdits()
    {
        await using var f = new Fixture();
        await New(f.Main);
        var doc = f.Main.ActiveDocument!;

        doc.ComponentInsertion.StartCommand.Execute(null);
        Assert.True(doc.IsInsertingComponent);

        var facePickTask = doc.PickSketchFaceAsync();
        Assert.True(doc.IsSketchFacePickPending);

        doc.Detach();

        Assert.False(doc.IsInsertingComponent);
        Assert.False(doc.IsSketchFacePickPending);
        Assert.Null(await facePickTask);

        // Post-detach grid edits return safely instead of throwing or touching closed sessions.
        await doc.SetGridAsync(visible: false);
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    public void ViewMarkupExceptionsPreserveResourceKeyAndLocalizeViaCadMessageText(string cultureName)
    {
        var previousStringsCulture = Strings.Culture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            Strings.Culture = culture;
            CultureInfo.CurrentUICulture = culture;

            var markup = new ViewMarkupViewModel();
            var saveError = Assert.Throws<CadValidationException>(() => markup.Save());
            Assert.Equal("MarkupNothingToSave", saveError.Message);
            Assert.Equal(Strings.ResourceManager.GetString("MarkupNothingToSave", culture), CadMessageText.Of(saveError));
            Assert.NotEqual("MarkupNothingToSave", CadMessageText.Of(saveError));

            var loadError = Assert.Throws<CadValidationException>(() => markup.Load("not-json"));
            Assert.Equal("MarkupNotAFile", loadError.Message);
            Assert.Equal(Strings.ResourceManager.GetString("MarkupNotAFile", culture), CadMessageText.Of(loadError));

            var camera = new CadCamera(new(0, -100, 0), new(0, 0, 0), Vector3d.UnitZ, 1.5, 80, 45, 0.1, 1000, false, true);
            markup.Begin(ViewMarkupKind.Rectangle, camera);
            for (int i = 0; i < ViewMarkupSheet.MaximumShapes; i++)
                markup.Add(new(ViewMarkupKind.Rectangle, [new(0, 0), new(1, 1)]));
            var tooMany = Assert.Throws<CadValidationException>(() => markup.Add(new(ViewMarkupKind.Rectangle, [new(0, 0), new(1, 1)])));
            Assert.Equal("MarkupTooMany", tooMany.Message);
            Assert.Equal(Strings.ResourceManager.GetString("MarkupTooMany", culture), CadMessageText.Of(tooMany));
        }
        finally
        {
            Strings.Culture = previousStringsCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    public void AddedUiErrorMessagesLocalizeInChineseAndJapanese(string cultureName)
    {
        var previousStringsCulture = Strings.Culture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            Strings.Culture = culture;
            CultureInfo.CurrentUICulture = culture;

            var modelTreeErr = CadMessage.Failure("Ui.ModelTreeFeatureChanged", "Feature changed; refresh the model tree.");
            Assert.NotEqual("Feature changed; refresh the model tree.", CadMessageText.Of(modelTreeErr));

            var printErr = new CadMessage("Ui.PrintDialogFailed", "The print dialog failed (42).", 42)
                .On(new InvalidOperationException("The print dialog failed (42)."));
            var localizedPrint = CadMessageText.Of(printErr);
            Assert.Contains("42", localizedPrint);
            Assert.NotEqual("The print dialog failed (42).", localizedPrint);
        }
        finally
        {
            Strings.Culture = previousStringsCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}
