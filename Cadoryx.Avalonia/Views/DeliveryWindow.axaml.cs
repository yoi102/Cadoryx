using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The delivery window (Cadoryx.wpf/Views/DeliveryWindow). Export checks the options, asks where to write the file (a ZIP for a package or
/// the exchange measurement, CSV or HTML for the list) and closes with the request; a refused option is said under the list and the window
/// stays open. Cancel and Esc close it without a request.
/// </summary>
public partial class DeliveryWindow : Window
{
    private readonly string documentName="";
    public DeliveryRequest? Request {get;private set;}
    /// <summary>Asks where to write the file (the window, the title, the suggested name, the extension without its dot); null when cancelled.</summary>
    public Func<DeliveryWindow,string,string,string,Task<string?>> ChoosePath {get;set;}=ChoosePathAsync;

    public DeliveryWindow()=>InitializeComponent();
    public DeliveryWindow(DeliveryViewModel model,string name):this(){DataContext=model;documentName=name;}

    internal async Task WriteAsync()
    {
        try
        {
            var options=((DeliveryViewModel)DataContext!).GetOptions();
            var extension=options.Output switch{DeliveryOutput.Package or DeliveryOutput.ExchangeAudit=>"zip",DeliveryOutput.BomCsv=>"csv",_=>"html"};
            if(await ChoosePath(this,Strings.EngineeringDelivery,CadFileDialogs.SafeName(documentName),extension) is not {} path)return;
            Request=new(path,options);
            Close(true);
        }
        catch(Exception ex){ErrorText.Text=CadMessageText.Of(ex);}
    }
    private async void WriteClicked(object? sender,RoutedEventArgs e)=>await WriteAsync();
    private void CancelClicked(object? sender,RoutedEventArgs e)=>Close(false);

    private static async Task<string?> ChoosePathAsync(DeliveryWindow window,string title,string name,string extension)
    {
        var file=await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title=title,SuggestedFileName=name,DefaultExtension=extension,ShowOverwritePrompt=true,
            FileTypeChoices=CadFileDialogs.Types($"{extension.ToUpperInvariant()}|*.{extension}")
        });
        return file?.TryGetLocalPath();
    }
}

/// <summary>The order of the bill of materials by its columns, as the WPF grid sorts them.</summary>
public static class DeliveryColumns
{
    public static readonly Dialogs.RowComparer<Db.Assemblies.BomPart> Name=new(p=>p.Name),Quantity=new(p=>p.Quantity),Mass=new(p=>p.TotalMassKg);
}

/// <summary>
/// Opens the delivery window modal to the main window (Cadoryx.wpf/Views/DeliveryWindow.xaml.cs, DeliveryHost): the bill of materials is
/// made away from the UI thread first; the answer is the request of Export, or null.
/// </summary>
public sealed class DeliveryHost : IDeliveryHost
{
    /// <summary>The window being shown, for the tests.</summary>
    internal static DeliveryWindow? Current {get;private set;}
    public async Task<DeliveryRequest?> ShowAsync(DocumentSnapshot snapshot)
    {
        var model=await Task.Run(()=>new DeliveryViewModel(snapshot));
        var window=new DeliveryWindow(model,snapshot.Name);
        Current=window;
        try{await ModalWindows.ShowAsync(window);}
        finally{if(ReferenceEquals(Current,window))Current=null;}
        return window.Request;
    }
}
