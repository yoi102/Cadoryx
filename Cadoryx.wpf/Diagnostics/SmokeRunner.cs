using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Db;
using Cadoryx.Rendering;
using Cadoryx.wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Cadoryx.Kernel.Abstractions.Assets;
namespace Cadoryx.wpf.Diagnostics;

/// <summary>Opt-in integration smoke: real window, native viewer, modeling, IO and lifecycle.</summary>
internal static class SmokeRunner
{
    internal static async Task RunAsync(MainWindow window,IServiceProvider services,string output)
    {
        output=Path.GetFullPath(output);Directory.CreateDirectory(output);
        using var bindingOutput=new StreamWriter(Path.Combine(output,"bindings.log"));
        using var listener=new TextWriterTraceListener(bindingOutput);
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level=SourceLevels.Error;
        string stage="initialization";bool expectedClose=false;
        void Stage(string value){stage=value;File.AppendAllText(Path.Combine(output,"progress.log"),$"{DateTimeOffset.Now:O} {value}{Environment.NewLine}");}
        window.Closed+=(_,_)=>Stage($"main window closed; expected={expectedClose}; during "+stage);
        try
        {
            Stage("viewport and progressive input");
            await Idle();var vm=(MainWindowViewModel)window.DataContext;
            var first=vm.ActiveDocument??throw new InvalidOperationException("No active dock document.");
            first.StartTool("Box");await first.PreviewCommand.ExecuteAsync(null);
            if(!first.HasPreview)throw new InvalidOperationException(first.ToolStatus);
            await first.ConfirmCommand.ExecuteAsync(null);
            if(first.Session.Snapshot.Bodies.Count!=1)throw new InvalidOperationException("Preview did not commit.");
            await Idle();
            var host=Find<OcctViewportHost>(window)??throw new InvalidOperationException("No native viewport in the window.");
            var viewport=host.Viewport??throw new InvalidOperationException("Native viewer did not initialize.");
            viewport.FitAll();viewport.SaveScreenshot(Path.Combine(output,"viewport.png"));
            var pane=Find<ViewportPane>(window)??throw new InvalidOperationException("No viewport pane.");
            var ordinary=first.Scene;var sample=ordinary.Items.Single();
            var repeated=new CadScene(ordinary.DocumentId,ordinary.StateId,[..Enumerable.Range(0,1000).Select(i=>sample with{
                Path=new OccurrencePath(ordinary.DocumentId,[ComponentSlotId.New()]),
                WorldTransform=RigidTransform3d.Translate(i%40*15,i/40*15,0)*sample.WorldTransform})]);
            pane.ShowSceneForSmoke(new(ordinary.DocumentId,ordinary.StateId,[]));
            pane.ShowSceneForSmoke(repeated);
            if(!pane.IsSceneLoading||!vm.StatusText.Contains("0/1000",StringComparison.Ordinal))
                throw new InvalidOperationException("Progress was not visible before the first native batch.");
            bool inputServiced=false;
            _=window.Dispatcher.BeginInvoke(()=>inputServiced=true,DispatcherPriority.Input);
            await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Background);
            if(!inputServiced||viewport.VisibleBodyCount is <=0 or >=1000)
                throw new InvalidOperationException("Progressive scene did not yield to input after its first partial frame.");
            pane.ShowSceneForSmoke(ordinary);
            if(pane.IsSceneLoading||viewport.VisibleBodyCount!=ordinary.Items.Length||viewport.NativeGeometryCount!=1)
                throw new InvalidOperationException("Cancelling a partial viewport load did not restore the original scene.");
            if(vm.ModelTree.Items.Count==0)throw new InvalidOperationException("Model tree was not updated.");
            Stage("workspace tools");await WorkspaceToolsSmokeRunner.RunAsync(window,vm,output);
            Stage("review tools");await ReviewToolsSmokeRunner.RunAsync(window,vm,output);
            Stage("section analysis");await SectionAnalysisSmokeRunner.RunAsync(window,vm,services,output);
            Stage("engineering review");await EngineeringReviewSmokeRunner.RunAsync(window,vm,services,output);
            Stage("delivery tools");await DeliverySmokeRunner.RunAsync(window,vm,services,output);
            var storage=services.GetRequiredService<IDocumentStorage>();var kernel=services.GetRequiredService<IGeometryKernel>();
            await first.Session.SaveAsync(storage,Path.Combine(output,"smoke.cadoryx"));
            foreach(var ext in new[]{"step","iges","stl"})await kernel.ExportAsync(first.Session.Snapshot,first.Session.Assets,Path.Combine(output,"smoke."+ext));
            Stage("progress and notification dialogs");await ProgressDialogSmokeRunner.RunAsync(window,vm,services,output);
            await NotificationSmokeRunner.RunAsync(services,output);
            Stage("exchange import");await ExchangeImportSmokeRunner.RunAsync(vm,services,output);
            await vm.OpenPathAsync(Path.Combine(output,"smoke.step"));await Idle();
            var imported=vm.ActiveDocument!;
            if(ReferenceEquals(first,imported)||imported.Session.Snapshot.Bodies.Count==0)throw new InvalidOperationException("Exchange document failed to open.");
            var importedHost=Find<OcctViewportHost>(window)??throw new InvalidOperationException("No imported document viewport.");
            importedHost.Viewport!.FitAll();importedHost.Viewport.SaveScreenshot(Path.Combine(output,"imported.png"));
            await imported.Session.SaveAsync(storage,Path.Combine(output,"imported.cadoryx"));
            first.IsActive=true;await Idle();
            if(!ReferenceEquals(vm.ActiveDocument,first))throw new InvalidOperationException("Dock activation did not route to the first document.");
            await first.Session.UndoAsync();await first.Session.RedoAsync();await Idle();
            Stage("resources");await ResourceSmokeRunner.RunAsync(window,vm,storage,output);
            Stage("sketch");await SketchSmokeRunner.RunAsync(window,services,output);
            Stage("topology");await TopologySmokeRunner.RunAsync(services,output);
            Stage("history");await HistorySmokeRunner.RunAsync(services,output);
            Stage("local feature window");await LocalFeatureSmokeRunner.RunAsync(window,services,output);
            Stage("command and agent windows");await CommandAndAgentSmokeRunner.RunAsync(window,vm,services,output);
            OcctViewportHost.SuspendAll(true);await Idle();OcctViewportHost.SuspendAll(false);await Idle();
            var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(output,"shell.png")))encoder.Save(file);
            Stage("close documents");if(!await vm.CloseAllAsync())throw new InvalidOperationException("Documents did not close cleanly.");
            await ExchangeImportSmokeRunner.RunShutdownAsync(vm,services,output);
            await ((App)System.Windows.Application.Current).StopRecoveryAsync();
            await Idle();
            int assets=((IAssetStoreStatistics)services.GetRequiredService<IAssetStore>()).Count;
            if(assets!=0)throw new InvalidOperationException($"{assets} assets remain after document close.");
            listener.Flush();bindingOutput.Flush();
            await File.WriteAllTextAsync(Path.Combine(output,"result.txt"),"PASS: native viewport, progressive first-frame feedback/input/cancel, preview/commit, tree, STEP import, document switching, undo/redo, MessagePack save, STEP/IGES/STL export, resource dialog and density bindings, target part/layer/material creation, instance position bindings, visibility, DialogHost dialogs, three-language layouts, modal airspace suspension, sketch solver/undo/redo/conflict/serialization and real frozen-profile extrusion, zero remaining assets.");
            expectedClose=true;window.CloseAfterSmoke();
        }
        catch(Exception ex)
        {
            Stage("failed during "+stage);await File.WriteAllTextAsync(Path.Combine(output,"result.txt"),"FAIL: "+stage+" / "+ex);
            expectedClose=true;System.Windows.Application.Current.Shutdown(1);
        }
        finally{PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);}
    }
    private static async Task Idle([System.Runtime.CompilerServices.CallerFilePath] string file="",[System.Runtime.CompilerServices.CallerLineNumber] int line=0){await SmokeIdle.WaitAt(file,line);await Task.Delay(150);}
    private static T? Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T found)return found;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)if(Find<T>(VisualTreeHelper.GetChild(root,i)) is {} child)return child;
        return null;
    }
}
