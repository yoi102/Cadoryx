using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.ViewModels.Drawings;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.IO.Drawings;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>The template library, the sheet's own fields and notes, and the frame zones (Cadoryx.wpf/Views/TechnicalDrawingTemplates.cs).</summary>
public partial class TechnicalDrawingWindow
{
    private static string TemplateFilter=>Strings.DrawingTemplateFileType+"|*.cadtemplate";
    private bool renderingTemplate;
    private void RenderTemplateLibrary()
    {
        renderingTemplate=true;
        try
        {
            var selected=(TemplateLibraryChoice.SelectedItem as DrawingTemplateDefinition)?.Id;
            var library=document.Session.Snapshot.DrawingTemplates.Values.OrderBy(t=>t.Name,StringComparer.CurrentCulture).ToArray();
            TemplateLibraryChoice.ItemsSource=library;
            TemplateLibraryChoice.SelectedItem=library.FirstOrDefault(t=>t.Id==selected);
            if(SheetContentKind.Items.Count==0)
            {SheetContentKind.ItemsSource=new[]{new ContentKindChoice(false,Strings.DrawingCustomField),new ContentKindChoice(true,Strings.DrawingManufacturingNote)};SheetContentKind.SelectedIndex=0;}
            var contentId=(SheetContentList.SelectedItem as ContentChoice)?.Id;
            var template=Sheet?.Template;
            var contents=(template?.CustomFields??[]).Select(f=>new ContentChoice(f.Id,f.Caption,false))
                .Concat((template?.Notes??[]).Select(n=>new ContentChoice(n.Id,n.Text.Split('\n')[0],true))).ToArray();
            SheetContentList.ItemsSource=contents;SheetContentList.SelectedItem=contents.FirstOrDefault(c=>c.Id==contentId);
            FrameZonesEnabled.IsChecked=template?.Zones is not null;
            FrameZoneColumns.Text=(template?.Zones?.Columns??8).ToString(CultureInfo.CurrentCulture);
            FrameZoneRows.Text=(template?.Zones?.Rows??6).ToString(CultureInfo.CurrentCulture);
            FrameZonesReverseColumns.IsChecked=template?.Zones?.ReverseColumns==true;
            FrameZonesReverseRows.IsChecked=template?.Zones?.ReverseRows==true;
            SaveTemplateButton.IsEnabled=template is not null;
            AddSheetContentButton.IsEnabled=FrameZonesOptions.IsEnabled=template is not null;
        }
        finally{renderingTemplate=false;}
        UpdateTemplateActions();
    }
    private void UpdateTemplateActions()
    {
        bool selected=TemplateLibraryChoice.SelectedItem is DrawingTemplateDefinition;
        ReplaceTemplateButton.IsEnabled=selected&&Sheet?.Template is not null;
        DeleteTemplateButton.IsEnabled=ExportTemplateButton.IsEnabled=selected;
        DeleteSheetContentButton.IsEnabled=SheetContentList.SelectedItem is ContentChoice;
        bool note=(SheetContentKind.SelectedItem as ContentKindChoice)?.Note==true;
        SheetContentCaption.IsEnabled=SheetContentHeight.IsEnabled=!note;
    }
    private void TemplateLibrarySelected(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null||renderingTemplate)return;
        if(TemplateLibraryChoice.SelectedItem is DrawingTemplateDefinition entry)TemplateLibraryName.Text=entry.Name;
        UpdateTemplateActions();
    }
    private async void SaveTemplate(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;var id=Guid.NewGuid();
        await ExecuteAsync(DrawingTemplateCommands.Save(sheet.Id,id,TemplateLibraryName.Text??""));
        filling++;
        try{TemplateLibraryChoice.SelectedItem=TemplateLibraryChoice.Items.OfType<DrawingTemplateDefinition>().FirstOrDefault(t=>t.Id==id);}
        finally{filling--;}
    }
    private async void ReplaceTemplate(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&TemplateLibraryChoice.SelectedItem is DrawingTemplateDefinition entry)await ExecuteAsync(DrawingTemplateCommands.Save(sheet.Id,entry.Id,TemplateLibraryName.Text??"",true));}
    /// <summary>2026-12-09: a template chosen from the library is put on the sheet at once (Undo takes it off again).</summary>
    private async Task CommitLibraryTemplate()
    {if(Sheet is {} sheet&&TemplateLibraryChoice.SelectedItem is DrawingTemplateDefinition entry)await ExecuteAsync(DrawingTemplateCommands.Apply(sheet.Id,entry.Id));}
    private async void DeleteLibraryTemplate(object? sender,RoutedEventArgs e)
    {if(TemplateLibraryChoice.SelectedItem is DrawingTemplateDefinition entry)await ExecuteAsync(DrawingTemplateCommands.Delete(entry.Id));}
    private async void ImportTemplate(object? sender,RoutedEventArgs e)
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{AllowMultiple=false,FileTypeFilter=CadFileDialogs.Types(TemplateFilter)});
            if(files.Count==0||files[0].TryGetLocalPath() is not {} path||!File.Exists(path))return;
            await ExecuteAsync(DrawingTemplateCommands.Import(DrawingTemplateFile.Read(path)));
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private async void ExportTemplate(object? sender,RoutedEventArgs e)
    {
        if(TemplateLibraryChoice.SelectedItem is not DrawingTemplateDefinition entry)return;
        try
        {
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName="Drawing.cadtemplate",DefaultExtension="cadtemplate",FileTypeChoices=CadFileDialogs.Types(TemplateFilter),ShowOverwritePrompt=true
            });
            if(file?.TryGetLocalPath() is not {} path)return;
            DrawingTemplateFile.Write(entry,path);Status.Text=string.Empty;
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private void SheetContentKindChanged(object? sender,SelectionChangedEventArgs e)
    {if(document is not null&&!renderingTemplate)UpdateTemplateActions();}
    private void SheetContentSelected(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null||renderingTemplate||Sheet?.Template is not {} template)return;
        filling++;
        try{ShowSheetContent(template);}
        finally{filling--;}
        UpdateTemplateActions();
    }
    private void ShowSheetContent(DrawingSheetTemplate template)
    {
        if(SheetContentList.SelectedItem is ContentChoice content)
        {
            SheetContentKind.SelectedIndex=content.Note?1:0;
            Point2d position;double width,height;string caption,text;
            if(content.Note)
            {var n=template.Notes.Single(n=>n.Id==content.Id);position=n.PositionMm;width=n.WidthMm;height=12;caption="";text=n.Text;}
            else
            {var f=template.CustomFields.Single(f=>f.Id==content.Id);position=f.PositionMm;width=f.WidthMm;height=f.HeightMm;caption=f.Caption;text=f.Value;}
            SheetContentCaption.Text=caption;SheetContentText.Text=text;
            SheetContentX.Text=position.X.ToString(CultureInfo.CurrentCulture);SheetContentY.Text=position.Y.ToString(CultureInfo.CurrentCulture);
            SheetContentWidth.Text=width.ToString(CultureInfo.CurrentCulture);SheetContentHeight.Text=height.ToString(CultureInfo.CurrentCulture);
        }
    }
    private async Task PutSheetContent(bool replace)
    {
        if(Sheet is not {} sheet)return;
        try
        {
            var selected=SheetContentList.SelectedItem as ContentChoice;
            var id=replace?selected?.Id??throw CadMessage.Failure("Ui.SelectSheetContentToReplace","Select sheet content to replace."):Guid.NewGuid();
            bool note=(SheetContentKind.SelectedItem as ContentKindChoice)?.Note==true;
            if(replace&&selected!.Note!=note)throw CadMessage.Failure("Ui.DeleteContentBeforeTypeChange","Delete old content before changing its type.");
            var point=new Point2d(Number(SheetContentX),Number(SheetContentY));double width=Number(SheetContentWidth);
            await ExecuteAsync(note?DrawingTemplateCommands.PutNote(sheet.Id,new(id,(SheetContentText.Text??"").Replace("\r\n","\n"),point,width),replace):
                DrawingTemplateCommands.PutField(sheet.Id,new(id,SheetContentCaption.Text??"",SheetContentText.Text??"",point,width,Number(SheetContentHeight)),replace));
            SheetContentList.SelectedItem=SheetContentList.Items.OfType<ContentChoice>().FirstOrDefault(c=>c.Id==id);
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private async void AddSheetContent(object? sender,RoutedEventArgs e)=>await PutSheetContent(false);
    /// <summary>2026-12-09: the chosen field or note takes its typed text, place and size as they are changed.</summary>
    private async Task CommitSheetContent(){if(SheetContentList.SelectedItem is ContentChoice)await PutSheetContent(true);}
    private async void DeleteSheetContent(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&SheetContentList.SelectedItem is ContentChoice content)await ExecuteAsync(DrawingTemplateCommands.DeleteContent(sheet.Id,content.Id));}
    /// <summary>2026-12-09: the frame's zones take effect as their fields change.</summary>
    private async Task CommitFrameZones()
    {
        if(Sheet is not {Template:{} template} sheet)return;
        int Count(TextBox field){double number=Number(field);if(number!=Math.Truncate(number)||number is <1 or >32)throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,Strings.CadItemProblemFormat,FieldName(field),Strings.DrawingZoneCountsWhole));return (int)number;}
        DrawingFrameZones? zones=FrameZonesEnabled.IsChecked==true?new(Count(FrameZoneColumns),Count(FrameZoneRows),FrameZonesReverseColumns.IsChecked==true,FrameZonesReverseRows.IsChecked==true):null;
        if(zones!=template.Zones)await ExecuteAsync(DrawingTemplateCommands.SetZones(sheet.Id,zones));
    }
}
