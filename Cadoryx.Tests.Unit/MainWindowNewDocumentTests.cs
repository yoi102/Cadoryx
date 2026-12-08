using Cadoryx.Db;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.Commands;
using CommunityToolkit.Mvvm.Input;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// G6 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): New gives a document the unit chosen on the start page or in the settings, New from
/// template copies a saved document into a new untitled one, and documents that have a file are saved on the interval set.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task NewUsesTheChosenUnitAndATemplateGivesItsContentToANewUntitledDocument()
    {
        var settings=new CadoryxApplicationSettings();settings.General.NewDocumentUnit=(int)LengthUnit.Inch;settings.General.NewDocumentDecimalPlaces=2;
        await using var f=new Fixture(settings);
        Assert.Equal(LengthUnit.Inch,f.Main.NewDocumentUnit.Unit);
        await New(f.Main);
        var first=f.Main.ActiveDocument!;
        Assert.Equal(LengthUnit.Inch,first.Session.Snapshot.Settings.DisplayUnit);Assert.Equal(2,first.Session.Snapshot.Settings.DecimalPlaces);
        Assert.Equal("in",first.DisplayUnitSymbol);
        // The start page's choice is saved at once and taken by the next New; the open document keeps its own.
        int saves=f.SettingsSaves;
        f.Main.NewDocumentUnit=f.Main.NewDocumentUnitOptions.Single(o=>o.Unit==LengthUnit.Centimeter);
        Assert.Equal(saves+1,f.SettingsSaves);Assert.Equal((int)LengthUnit.Centimeter,f.Main.ApplicationSettings.General.NewDocumentUnit);
        f.Main.NewDocumentUnit=f.Main.NewDocumentUnitOptions.Single(o=>o.Unit==LengthUnit.Centimeter);Assert.Equal(saves+1,f.SettingsSaves);
        await New(f.Main);
        Assert.Equal(LengthUnit.Centimeter,f.Main.ActiveDocument!.Session.Snapshot.Settings.DisplayUnit);
        Assert.Equal(LengthUnit.Inch,first.Session.Snapshot.Settings.DisplayUnit);
        // The settings window offers and applies the same choices.
        f.Main.OpenApplicationSettingsCommand.Execute(null);var offered=f.SettingsOffered!;
        Assert.Equal((int)LengthUnit.Centimeter,offered.General.NewDocumentUnit);Assert.Equal(2,offered.General.NewDocumentDecimalPlaces);
        offered.General.NewDocumentUnit=(int)LengthUnit.Meter;offered.General.NewDocumentDecimalPlaces=4;f.SettingsApply!(offered);
        Assert.Equal(LengthUnit.Meter,f.Main.NewDocumentUnit.Unit);
        await New(f.Main);
        Assert.Equal(new DocumentSettings(LengthUnit.Meter,4),f.Main.ActiveDocument!.Session.Snapshot.Settings);

        // A template: a saved document with its own settings and a parameter. Cancelling the choice changes nothing.
        var template=f.PathFor("bracket template.cadoryx");
        var saved=DocumentSnapshot.Create("bracket template") with
        {
            Settings=new DocumentSettings(LengthUnit.Inch,1),
            Parameters=new ParameterBook([new CadParameter(Guid.NewGuid(),"wall",ParameterDimension.Length,"3 mm")],[]),
        };
        await f.SaveAsync(saved,template);var bytes=await File.ReadAllBytesAsync(template);
        int count=f.Main.Documents.Count;
        await ((IAsyncRelayCommand)f.Main.NewFromTemplateCommand).ExecuteAsync(null);
        Assert.Equal(count,f.Main.Documents.Count);
        f.TemplatePath=()=>template;
        await ((IAsyncRelayCommand)f.Main.NewFromTemplateCommand).ExecuteAsync(null);
        Assert.Equal(count+1,f.Main.Documents.Count);
        var made=f.Main.ActiveDocument!;var snapshot=made.Session.Snapshot;
        // It has the template's content under a new identity and an untitled name, and no file: Save asks where; the template is not touched.
        Assert.Equal(saved.Settings,snapshot.Settings);Assert.Equal("wall",Assert.Single(snapshot.Parameters.Parameters).Name);
        Assert.NotEqual(saved.Id,snapshot.Id);Assert.NotEqual("bracket template",snapshot.Name);
        Assert.Equal(snapshot.Name,snapshot.Definitions[snapshot.RootAssemblyId].Name);
        Assert.Null(made.Session.FilePath);Assert.Equal(bytes,await File.ReadAllBytesAsync(template));
        Assert.Contains("bracket template.cadoryx",f.Main.StatusText);
        // The settings file of an older version reads with the defaults: millimetres, three places, no saving on a timer.
        var read=System.Text.Json.JsonSerializer.Deserialize<CadoryxApplicationSettings>("""{"General":{"IsDarkTheme":false}}""")!;
        var copy=new CadoryxApplicationSettings();copy.CopyFrom(read);
        Assert.Equal(0,copy.General.NewDocumentUnit);Assert.Equal(3,copy.General.NewDocumentDecimalPlaces);Assert.Equal(0,copy.General.AutoSaveMinutes);
        read=System.Text.Json.JsonSerializer.Deserialize<CadoryxApplicationSettings>("""{"General":{"NewDocumentUnit":9,"NewDocumentDecimalPlaces":40,"AutoSaveMinutes":-5}}""")!;
        copy.CopyFrom(read);
        Assert.Equal(0,copy.General.NewDocumentUnit);Assert.Equal(3,copy.General.NewDocumentDecimalPlaces);Assert.Equal(0,copy.General.AutoSaveMinutes);
    }

    [Fact]
    public async Task DocumentsWithAFileAndChangesAreSavedAutomatically()
    {
        var settings=new CadoryxApplicationSettings();settings.General.AutoSaveMinutes=5;
        await using var f=new Fixture(settings);
        Assert.Equal(5,f.Main.AutoSaveMinutes);
        await New(f.Main);var untitled=f.Main.ActiveDocument!;
        await New(f.Main);var withFile=f.Main.ActiveDocument!;
        var path=f.PathFor("autosaved.cadoryx");f.SavePath=_=>path;
        await ((IAsyncRelayCommand)f.Main.SaveCommand).ExecuteAsync(null);
        Assert.Equal(Path.GetFullPath(path),withFile.Session.FilePath);Assert.False(withFile.Session.IsDirty);
        // Nothing changed: nothing is saved, and the untitled document is left to Save As.
        Assert.Equal(0,await f.Main.AutoSaveAsync());
        await withFile.Session.ExecuteAsync(DocumentEdits.SetSettings(new DocumentSettings(LengthUnit.Centimeter)));
        Assert.True(withFile.Session.IsDirty);var before=File.GetLastWriteTimeUtc(path);var bytes=await File.ReadAllBytesAsync(path);
        Assert.Equal(1,await f.Main.AutoSaveAsync());
        Assert.False(withFile.Session.IsDirty);Assert.True(untitled.Session.IsDirty);Assert.Null(untitled.Session.FilePath);
        Assert.NotEqual(bytes,await File.ReadAllBytesAsync(path));
        Assert.Contains(f.Log.Entries,e=>e.Source=="AutoSave.Completed");
        // While an editor window is open (or another operation runs) it waits for the next check.
        await withFile.Session.ExecuteAsync(DocumentEdits.SetSettings(new DocumentSettings(LengthUnit.Meter)));
        f.Main.IsEditorOpen=true;
        Assert.Null(await f.Main.AutoSaveAsync());Assert.True(withFile.Session.IsDirty);
        f.Main.IsEditorOpen=false;
        Assert.Equal(1,await f.Main.AutoSaveAsync());Assert.False(withFile.Session.IsDirty);
    }
}
