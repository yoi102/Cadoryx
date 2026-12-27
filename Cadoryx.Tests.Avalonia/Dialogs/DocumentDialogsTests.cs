using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Ava.Views.Settings;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Settings;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>
/// The document's settings, resources and delivery, opened by the real main view model through the hosts of this group
/// (Cadoryx.wpf: DocumentSettingsWindow, DocumentResourcesDialog with MaterialAppearanceEditor, DeliveryWindow).
/// </summary>
[Collection(DialogsCollection.Name)]
public sealed class DocumentDialogsTests
{
    private static CadDocumentViewModel NewDocument(Window window,MainWindowViewModel main)
    {
        main.NewCommand.Execute(null);Ui.Settle(window);
        return main.ActiveDocument??throw new Xunit.Sdk.XunitException("No document.");
    }

    [AvaloniaFact]
    public async Task DocumentSettingsOpenModalOverTheMainWindowAndApplyToTheDocument()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                var document=NewDocument(window,main);
                var before=document.Session.Snapshot.Settings;
                var shown=main.OpenDocumentSettingsCommand.ExecuteAsync(null);
                await Ui.Until(()=>window.OwnedWindows.OfType<DocumentSettingsWindow>().Any());
                var settings=window.OwnedWindows.OfType<DocumentSettingsWindow>().Single();Ui.Settle(settings);
                var editor=Assert.IsType<DocumentSettingsViewModel>(settings.DataContext);
                Assert.Same(settings.Owner,window);Assert.Equal(editor.Labels.Title,settings.Title);
                // The pages: Display first, the others by their identifiers.
                Assert.Equal(editor.Sections.Count,settings.Sections.ItemCount);
                Assert.True(settings.DisplayPage.IsVisible);Assert.False(settings.GridPage.IsVisible);
                Assert.Equal(DoubleDecimalConverter.Written(before.Grid.SpacingMm),settings.GridSpacingInput.Value);
                Assert.Equal(Avalonia.Media.Color.FromUInt32(before.BackgroundTopArgb),settings.BackgroundTopPicker.Color);
                Assert.IsType<Avalonia.Media.LinearGradientBrush>(settings.SkyPreview.Background);
                settings.Sections.SelectedItem=editor.Sections.Single(s=>s.Id=="Grid");Ui.Settle(settings);
                Assert.False(settings.DisplayPage.IsVisible);Assert.True(settings.GridPage.IsVisible);
                // The custom plane's fields show for a custom plane only.
                Assert.False(settings.CustomWorkPlane.IsVisible);
                editor.SelectedWorkPlane=editor.WorkPlaneOptions.Single(o=>o.Kind==DocumentWorkPlaneKind.Custom);Ui.Settle(settings);
                Assert.True(settings.CustomWorkPlane.IsVisible);
                editor.SelectedWorkPlane=editor.WorkPlaneOptions[0];
                settings.GridSpacingInput.Value=25;Ui.Settle(settings);
                Assert.Equal(25,editor.GridSpacingMm);
                settings.Sections.SelectedItem=editor.Sections.Single(s=>s.Id=="Units");Ui.Settle(settings);
                Assert.True(settings.UnitsPage.IsVisible);Assert.False(settings.GridPage.IsVisible);

                // Apply changes the document and keeps the window; an invalid value is said in the window.
                Ui.Click(settings.ApplyButton);
                await Ui.Until(()=>document.Session.Snapshot.Settings.Grid.SpacingMm==25,()=>editor.ValidationError??"");
                Assert.True(settings.IsVisible);Assert.False(shown.IsCompleted);
                editor.GridSpacingMm=-1;
                Ui.Click(settings.OkButton);
                await Ui.Until(()=>editor.ValidationError is not null);
                Assert.True(settings.IsVisible);Assert.Equal(editor.ValidationError,settings.ValidationText.Text);
                Assert.Equal(25,document.Session.Snapshot.Settings.Grid.SpacingMm);
                // Reset puts the defaults in the fields; OK applies them and closes.
                Ui.Click(settings.ResetButton);
                Assert.Equal(new DocumentSettings().Grid.SpacingMm,editor.GridSpacingMm);
                Ui.Click(settings.OkButton);
                await Ui.Until(()=>shown.IsCompleted);
                Assert.False(settings.IsVisible);
                Assert.Equal(new DocumentSettings().Grid.SpacingMm,document.Session.Snapshot.Settings.Grid.SpacingMm);

                // Cancel (Esc's button) closes without applying.
                shown=main.OpenDocumentSettingsCommand.ExecuteAsync(null);
                await Ui.Until(()=>window.OwnedWindows.OfType<DocumentSettingsWindow>().Any());
                settings=window.OwnedWindows.OfType<DocumentSettingsWindow>().Single();Ui.Settle(settings);
                ((DocumentSettingsViewModel)settings.DataContext!).GridSpacingMm=40;
                Assert.True(settings.CancelButton.IsCancel);
                Ui.Click(settings.CancelButton);
                await Ui.Until(()=>shown.IsCompleted);
                Assert.Equal(new DocumentSettings().Grid.SpacingMm,document.Session.Snapshot.Settings.Grid.SpacingMm);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task ResourcesShowTheDocumentsPartsLayersAndMaterialsAndEditThem()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                var document=NewDocument(window,main);
                var shown=main.ManageResourcesCommand.ExecuteAsync(null);
                Ui.Settle(window);
                var dialog=Assert.IsType<DocumentResourcesDialog>(DialogHosts.Root!.CurrentContent);
                var model=Assert.IsType<DocumentResourcesViewModel>(dialog.DataContext);
                Assert.Equal(document.Session.Snapshot.Name,dialog.DocumentNameText.Text);
                Assert.True(dialog.ResourceTabs.IsEnabled);
                Assert.Equal(model.Parts.Count,dialog.PartList.ItemCount);

                // A part added under its own name becomes the target part.
                dialog.NewPartNameInput.Text="Bracket";Ui.Settle(window);
                Ui.Click(dialog.AddPartButton);
                await Ui.Until(()=>model.Parts.Any(p=>p.Name=="Bracket")&&!model.IsBusy,()=>model.Status);
                Assert.Equal("Bracket",model.SelectedPart!.Name);Assert.Equal<DefinitionId?>(model.SelectedPart.Id,document.SelectedTargetPart);
                Assert.Equal("",dialog.NewPartNameInput.Text);Assert.Equal(Strings.ResourceEditApplied,dialog.StatusText.Text);

                // A layer, with its colour and switches.
                dialog.ResourceTabs.SelectedIndex=1;Ui.Settle(window);
                dialog.LayerNameInput.Text="Holes";dialog.LayerColorPicker.Color=Avalonia.Media.Color.FromUInt32(0xFF204060);Ui.Settle(window);
                Assert.Equal(0xFF204060u,model.LayerArgb);
                Ui.Click(dialog.AddLayerButton);
                await Ui.Until(()=>model.Layers.Any(l=>l.Name=="Holes")&&!model.IsBusy,()=>model.Status);
                Assert.Equal(0xFF204060u,model.Layers.Single(l=>l.Name=="Holes").Argb);
                Assert.Same(model.SelectedLayer,dialog.LayerList.SelectedItem);

                // A material with its engineering values and appearance; an emptied value is no value.
                dialog.ResourceTabs.SelectedIndex=2;Ui.Settle(window);
                dialog.MaterialNameInput.Text="Steel";dialog.DensityInput.Value=7800;
                dialog.YoungsModulusInput.Value=210000;Ui.Settle(window);
                Assert.Equal(7800,model.DensityKgPerM3);Assert.Equal(210000,model.YoungsModulus);
                dialog.YoungsModulusInput.Value=null;Ui.Settle(window);
                Assert.Null(model.YoungsModulus);
                dialog.YoungsModulusInput.Value=200000;Ui.Settle(window);
                var appearance=dialog.AppearanceEditor;
                appearance.AppearanceEnabledCheck.IsChecked=true;Ui.Settle(window);
                Assert.True(model.MaterialAppearance.Enabled);Assert.True(appearance.AppearanceFields.IsEnabled);
                // The choices show their names and set their values, both ways.
                Assert.Equal(model.MaterialAppearance.ShadingChoices.Count,appearance.ShadingBox.ItemCount);
                appearance.ShadingBox.SelectedIndex=0;Ui.Settle(window);
                Assert.Equal(CadMaterialShading.Phong,model.MaterialAppearance.Shading);
                model.MaterialAppearance.Culling=CadMaterialCulling.Back;Ui.Settle(window);
                Assert.Equal(CadMaterialCulling.Back,ChoiceConverter.Of(appearance.CullingBox.SelectedItem)?.Value);
                appearance.AnisotropyBox.SelectedIndex=3;Ui.Settle(window);
                Assert.Equal(CadTextureAnisotropy.Quality,model.MaterialAppearance.Anisotropy);
                Assert.Contains(Ui.All<TextBlock>(appearance.ShadingBox),t=>t.Text=="Phong");
                Assert.Equal(Strings.MaterialNoTexture,appearance.TextureSummaryText.Text);
                Ui.Press(dialog.AddMaterialButton);
                await Ui.Until(()=>model.Materials.Any(m=>m.Name=="Steel")&&!model.IsBusy,()=>model.Status);
                var steel=model.Materials.Single(m=>m.Name=="Steel");
                Assert.Equal(200000,steel.Engineering!.YoungsModulusMPa);Assert.Equal(7800/1e9,steel.DensityKgPerMm3,12);
                Assert.Equal(CadMaterialShading.Phong,steel.Appearance!.Shading);Assert.Equal(CadMaterialCulling.Back,steel.Appearance.Culling);

                // Close ends the dialog; the main view model then lets the resources go.
                Ui.Click(dialog.CloseButton);
                await Ui.Until(()=>shown.IsCompleted);
                Assert.False(DialogHosts.Root!.IsOpen);
                Assert.False(model.CanEdit);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task TheDeliveryAsksWhereAndTheMainWindowWritesWhatWasChosen()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                NewDocument(window,main);
                var shown=main.DeliveryCommand.ExecuteAsync(null);
                await Ui.Until(()=>DeliveryHost.Current is {IsVisible:true});
                var delivery=DeliveryHost.Current!;Ui.Settle(delivery);
                var model=Assert.IsType<DeliveryViewModel>(delivery.DataContext);
                Assert.Same(window,delivery.Owner);
                Assert.Equal(model.Summary,delivery.SummaryText.Text);
                Assert.Equal(model.Bom.Parts.Length,delivery.BomGrid.ItemsSource!.Cast<object>().Count());
                // A package: its formats and mesh accuracy; the accuracy only with STL or the measurement.
                Assert.True(delivery.PackageOptions.IsVisible);Assert.True(delivery.FormatsHint.IsVisible);Assert.False(delivery.MeasurementHint.IsVisible);
                Assert.False(delivery.MeshAccuracyInputs.IsEnabled);
                delivery.StlCheck.IsChecked=true;Ui.Settle(delivery);Assert.True(delivery.MeshAccuracyInputs.IsEnabled);
                delivery.StlCheck.IsChecked=false;
                delivery.OutputChoice.SelectedIndex=3;Ui.Settle(delivery);
                Assert.True(delivery.MeasurementHint.IsVisible);Assert.False(delivery.FormatsHint.IsVisible);Assert.True(delivery.MeshAccuracyInputs.IsEnabled);
                // The exchange measurement without a format is refused under the list; the window stays.
                delivery.OutputChoice.SelectedIndex=3;delivery.StepCheck.IsChecked=false;Ui.Settle(delivery);
                string? asked=null;
                delivery.ChoosePath=(_,_,name,extension)=>{asked=name+"."+extension;return Task.FromResult<string?>(Path.Combine(data.Folder,"bom."+extension));};
                Ui.Click(delivery.WriteButton);
                Assert.False(string.IsNullOrEmpty(delivery.ErrorText.Text));Assert.Null(asked);Assert.True(delivery.IsVisible);
                // The list as CSV: asked where (a CSV), then written by the main window.
                delivery.OutputChoice.SelectedIndex=1;Ui.Settle(delivery);
                Assert.False(delivery.PackageOptions.IsVisible);
                Ui.Click(delivery.WriteButton);
                await Ui.Until(()=>shown.IsCompleted,()=>main.StatusText);
                Assert.EndsWith(".csv",asked);Assert.False(delivery.IsVisible);
                Assert.True(File.Exists(Path.Combine(data.Folder,"bom.csv")),main.StatusText);

                // Cancel answers nothing and nothing is written.
                shown=main.DeliveryCommand.ExecuteAsync(null);
                await Ui.Until(()=>DeliveryHost.Current is {IsVisible:true});
                delivery=DeliveryHost.Current!;Ui.Settle(delivery);
                delivery.OutputChoice.SelectedIndex=2;
                delivery.ChoosePath=(_,_,_,_)=>throw new Xunit.Sdk.XunitException("Cancel asked where to write.");
                Assert.True(delivery.CancelButton.IsCancel);
                Ui.Click(delivery.CancelButton);
                await Ui.Until(()=>shown.IsCompleted);
                Assert.Null(delivery.Request);Assert.False(File.Exists(Path.Combine(data.Folder,"bom.html")));
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
