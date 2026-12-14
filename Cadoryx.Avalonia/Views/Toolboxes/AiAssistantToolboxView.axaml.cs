using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Cadoryx.AI.Contracts;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Panels;
using Cadoryx.Db;
using Cadoryx.ViewModels.Toolboxes;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The AI assistant (Cadoryx.wpf/Views/Toolboxes/AiAssistantToolboxView.xaml.cs): Enter sends and Shift+Enter starts a new line; files are
/// attached with the paper clip or pasted (Ctrl+V: files, or an image as PNG); the settings open in a window of their own; the conversation
/// follows its last line.
/// </summary>
public partial class AiAssistantToolboxView : UserControl
{
    private INotifyCollectionChanged? messages;
    private bool scrollPending;

    public AiAssistantToolboxView()
    {
        InitializeComponent();
        EditorLock.Attach(this);
        Loaded+=(_,_)=>Attach(DataContext as AiAssistantToolboxViewModel);
        Unloaded+=(_,_)=>Attach(null);
        DataContextChanged+=(_,_)=>Attach(IsLoaded?DataContext as AiAssistantToolboxViewModel:null);
        // On the way in: the multi-line box would take Enter and Ctrl+V itself.
        PromptInput.AddHandler(KeyDownEvent,OnPromptKeyDown,RoutingStrategies.Tunnel);
    }

    private void Attach(AiAssistantToolboxViewModel? model)
    {
        if(messages is not null)messages.CollectionChanged-=OnMessagesChanged;
        messages=model?.Messages;
        if(messages is not null)messages.CollectionChanged+=OnMessagesChanged;
    }

    private void OnMessagesChanged(object? sender,NotifyCollectionChangedEventArgs e)
    {
        if(scrollPending)return;
        scrollPending=true;
        Dispatcher.UIThread.Post(()=>
        {
            scrollPending=false;
            if(IsLoaded&&ChatList.ItemCount>0)ChatList.ScrollIntoView(ChatList.ItemCount-1);
        },DispatcherPriority.Background);
    }

    private Window? OwnerWindow=>TopLevel.GetTopLevel(this) as Window??MainWindows.Main;

    private async void OnSettingsClick(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not AiAssistantToolboxViewModel model||model.IsBusy||OwnerWindow is not {} owner)return;
        await new AiAssistantSettingsWindow{DataContext=model}.ShowDialog<bool?>(owner);
    }

    /// <summary>The kinds of file the assistant takes, as the file dialog offers them (named in the language shown now).</summary>
    internal static IReadOnlyList<FilePickerFileType> AttachmentTypes=>
    [
        new(Strings.AiAttachmentFilesSupported){Patterns=["*.png","*.jpg","*.jpeg","*.txt","*.md","*.csv","*.json"]},
        new(Strings.AiAttachmentFilesImages){Patterns=["*.png","*.jpg","*.jpeg"]},
        new(Strings.AiAttachmentFilesText){Patterns=["*.txt","*.md","*.csv","*.json"]},
    ];

    private async void OnAttachClick(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not AiAssistantToolboxViewModel model||model.IsBusy||TopLevel.GetTopLevel(this) is not {} top)return;
        var files=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{AllowMultiple=true,FileTypeFilter=AttachmentTypes});
        var paths=files.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
        if(paths.Length==0)return;
        await AttachFilesAsync(model,paths);
    }

    /// <summary>Adds up to five files: images (PNG, JPEG, up to 8 MB) and texts (up to 1 MB, UTF-8); each refusal is said in the conversation.</summary>
    internal static async Task AttachFilesAsync(AiAssistantToolboxViewModel model,IEnumerable<string> files)
    {
        foreach(var file in files.Take(5))
        {
            try
            {
                var extension=Path.GetExtension(file).ToLowerInvariant();
                var isImage=extension is ".png" or ".jpg" or ".jpeg";
                if(!isImage&&extension is not (".txt" or ".md" or ".csv" or ".json"))
                    throw new CadMessage("Ui.UnsupportedAttachmentType","Unsupported attachment type.").On(new InvalidDataException("Unsupported attachment type."));
                var maxBytes=isImage?8_000_000:1_000_000;
                var info=new FileInfo(file);
                if(info.Length==0||info.Length>maxBytes)
                    throw new CadMessage("Ui.AttachmentSizeRange",$"Attachment must be between 1 byte and {maxBytes/1_000_000} MB.",maxBytes/1_000_000).On(new InvalidDataException($"Attachment must be between 1 byte and {maxBytes/1_000_000} MB."));
                byte[] bytes=await File.ReadAllBytesAsync(file);
                if(bytes.Length>maxBytes)throw new CadMessage("Ui.AttachmentChangedWhileLoading","Attachment changed while loading.").On(new InvalidDataException("Attachment changed while loading."));
                var name=Path.GetFileName(file);
                AiChatContentPart part=isImage
                    ?AiChatContentPart.Image($"data:{(extension==".png"?"image/png":"image/jpeg")};base64,{Convert.ToBase64String(bytes)}")
                    :AiChatContentPart.FileText(name,"text/plain",new System.Text.UTF8Encoding(false,true).GetString(bytes));
                if(!model.AddAttachment(new CadChatAttachment(name,part)))
                {
                    model.ReportAttachmentError(Strings.AiAttachmentLimitBusy);
                    break;
                }
            }
            catch(Exception exception){model.ReportAttachmentError($"{Path.GetFileName(file)}: {Cadoryx.ViewModels.CadMessageText.Of(exception)}");}
        }
    }

    private void OnPromptKeyDown(object? sender,KeyEventArgs e)
    {
        if(e.Key==Key.V&&e.KeyModifiers==KeyModifiers.Control&&DataContext is AiAssistantToolboxViewModel pasteModel&&!pasteModel.IsBusy)
        {
            // The clipboard is read asynchronously here: the key is taken, and a paste that is neither files nor an image is the box's own.
            e.Handled=true;
            _=PasteAsync(pasteModel);
            return;
        }
        if(e.Key!=Key.Enter||e.KeyModifiers.HasFlag(KeyModifiers.Shift))return;
        if(DataContext is AiAssistantToolboxViewModel model&&model.SendCommand.CanExecute(null))model.SendCommand.Execute(null);
        e.Handled=true;
    }

    private async Task PasteAsync(AiAssistantToolboxViewModel model)
    {
        try
        {
            if(TopLevel.GetTopLevel(this)?.Clipboard is not {} clipboard){PromptInput.Paste();return;}
            if(await clipboard.TryGetFilesAsync() is {Length:>0} items&&items.Select(i=>i.TryGetLocalPath()).OfType<string>().ToArray() is {Length:>0} paths)
            {
                await AttachFilesAsync(model,paths);
                return;
            }
            if(await clipboard.TryGetBitmapAsync() is {} image)
            {
                using var output=new MemoryStream();
                image.Save(output,Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                if(output.Length>8_000_000)
                    throw new CadMessage("Ui.PastedImageTooLarge","Pasted image exceeds 8 MB.").On(new InvalidDataException("Pasted image exceeds 8 MB."));
                var part=AiChatContentPart.Image($"data:image/png;base64,{Convert.ToBase64String(output.ToArray())}");
                if(!model.AddAttachment(new CadChatAttachment("clipboard.png",part)))
                    model.ReportAttachmentError(Strings.AiAttachmentLimit);
                return;
            }
            PromptInput.Paste();
        }
        catch(Exception exception)
        {
            model.ReportAttachmentError(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.AiClipboardErrorFormat,Cadoryx.ViewModels.CadMessageText.Of(exception)));
        }
    }
}
