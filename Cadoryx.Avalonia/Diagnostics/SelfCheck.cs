using System.Diagnostics;
using System.Text.Json.Serialization;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Diagnostics;

/// <summary>
/// <c>--self-check &lt;folder&gt; [exchange file]</c>: what the published (NativeAOT) application must be able to do with the kernel, the
/// storage and the native view, checked in the application itself and written to <c>self-check.json</c> in the folder, with a picture of
/// the view (<c>viewport.bmp</c>). A box is made, saved and read back (the document format), an exchange file is read through the
/// import worker (this executable started again), and the box is drawn in the native viewer in a window; then the main window is made
/// from the application's services and draws a box made in a new document in its 3D view (<c>main-window.bmp</c>). The exit code is 0 when every
/// step passed. Run by the tests on a desktop of their own; never by the user.
/// </summary>
internal static partial class SelfCheck
{
    public static Window Start(IClassicDesktopStyleApplicationLifetime desktop,string output,string? exchange)
    {
        Directory.CreateDirectory(output);
        var report=new SelfCheckReport{ProcessPath=Environment.ProcessPath??"",IsDynamicCodeSupported=System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported};
        var assets=new MemoryAssetStore();
        var host=new OcctViewportHost(assets);
        var window=new Window{Width=640,Height=480,Content=host,Title="Cadoryx self-check",ShowActivated=false};
        var clock=Stopwatch.StartNew();
        async Task RunAsync()
        {
            var kernel=new OcctGeometryKernel();
            await using var session=new CadDocumentSession(DocumentSnapshot.Create("Self-check"),assets,kernel,new InlineSessionDispatcher());
            await Step(report,"box",async ()=>
            {
                await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
                return $"{session.Snapshot.Bodies.Count} body";
            });
            await Step(report,"save-and-read",async ()=>
            {
                var path=Path.Combine(output,"self-check.cadoryx");var storage=new CadDocumentStorage();
                await storage.SaveAsync(session.Snapshot,assets,path);
                using var loaded=await storage.LoadAsync(path,new MemoryAssetStore());
                if(loaded.Snapshot.Bodies.Count!=session.Snapshot.Bodies.Count)throw new InvalidOperationException($"{loaded.Snapshot.Bodies.Count} bodies read back.");
                return $"{new FileInfo(path).Length} bytes, {loaded.Snapshot.Bodies.Count} body read back";
            });
            if(exchange is not null)
                await Step(report,"import-worker",async ()=>
                {
                    using var loaded=await new Services.IO.IsolatedExchangeImporter(new CadDocumentStorage()).ImportAsync(exchange,new MemoryAssetStore());
                    if(loaded.Snapshot.Bodies.Count==0)throw new InvalidOperationException("Nothing was read.");
                    return $"{loaded.Snapshot.Bodies.Count} bodies, {loaded.Diagnostics.Length} diagnostics";
                });
            await Step(report,"viewport",async ()=>
            {
                for(int i=0;i<400&&host.Viewport is null;i++)await Task.Delay(25);
                var viewport=host.Viewport??throw new InvalidOperationException("The native view was not made.");
                viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();viewport.Redraw();
                await Task.Delay(200);
                var picture=Path.Combine(output,"viewport.bmp");viewport.SaveScreenshot(picture);
                if(viewport.VisibleBodyCount!=1)throw new InvalidOperationException($"{viewport.VisibleBodyCount} bodies shown.");
                return $"{viewport.VisibleBodyCount} body shown, picture {new FileInfo(picture).Length} bytes";
            });
            await Step(report,"main-window",()=>MainWindowAsync(output));
            // Deleting a body that something still names is refused, and the refusal says what names it. The check walks the document's
            // fields by reflection (Cadoryx.Commands DocumentReferences): without their metadata it would find nothing and let the body go.
            await Step(report,"delete-referenced",async ()=>
            {
                await using var held=new CadDocumentSession(DocumentSnapshot.Create("References"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
                await held.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Block"));
                var block=held.Snapshot.Features.Values.Single(f=>f.Name=="Block");
                var face=TopologyReference.Box(held.Snapshot,block.Id,BoxBoundary.ZMax);
                await held.ExecuteAsync(new EditDocumentCommand("Reference",s=>s with{TopologyReferences=s.TopologyReferences.Add(face.Id,face)}));
                var before=held.Snapshot;
                try{await held.ExecuteAsync(new Cadoryx.Commands.History.DeleteBodyCommand(block.OutputBodyId));}
                catch(CadValidationException refused) when(refused.Message.Contains("TopologyReferences",StringComparison.Ordinal))
                {
                    if(!ReferenceEquals(before,held.Snapshot))throw new InvalidOperationException("The refused deletion changed the document.");
                    return refused.Message;
                }
                throw new InvalidOperationException("The referenced body was deleted.");
            });
            // The mouse and the keys in the main window's 3D view, as window messages to the native view (SelfCheck.ViewportInput.cs).
            await ViewportInputAsync(report,output);
            // The look of the main window and of the key windows, drawn to pictures in both themes and two languages (SelfCheck.Look.cs).
            await LookAsync(report,output);
        }
        window.Opened+=async (_,_)=>
        {
            try{await RunAsync();}
            catch(Exception error){report.Steps.Add(new("run",false,error.ToString()));}
            report.Passed=report.Steps.Count>0&&report.Steps.TrueForAll(s=>s.Passed);report.ElapsedMs=clock.Elapsed.TotalMilliseconds;
            await File.WriteAllTextAsync(Path.Combine(output,"self-check.json"),System.Text.Json.JsonSerializer.Serialize(report,SelfCheckJson.Default.SelfCheckReport));
            Dispatcher.UIThread.Post(()=>{window.Close();desktop.Shutdown(report.Passed?0:1);});
        };
        return window;
    }
    /// <summary>
    /// The application as the user gets it: its services (<see cref="Services.AppComposition"/>; CADORYX_USER_DATA names the user's folder
    /// of the run), its main window with a new document, a box made through the document's session, and the document's 3D view
    /// (<see cref="Views.ViewportPane"/>) drawing it. The picture is the one the view saves for the user (<c>main-window.bmp</c>).
    /// </summary>
    private static async Task<string> MainWindowAsync(string output)
    {
        var collection=new ServiceCollection();
        Services.AppComposition.ConfigureServices(collection);
        var services=collection.BuildServiceProvider();
        var mainWindow=services.GetRequiredService<MainWindow>();
        var main=(ViewModels.MainWindowViewModel)mainWindow.DataContext!;
        try
        {
            mainWindow.OpensWithDocument=true;mainWindow.ShowActivated=false;
            mainWindow.Show();
            for(int i=0;i<400&&main.ActiveDocument is null;i++)await Task.Delay(25);
            var document=main.ActiveDocument??throw new InvalidOperationException("The main window made no document.");
            await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
            Views.ViewportPane? pane=null;
            for(int i=0;i<800;i++)
            {
                pane=mainWindow.GetVisualDescendants().OfType<Views.ViewportPane>().FirstOrDefault(p=>!p.IsSecondary&&ReferenceEquals(p.DataContext,document));
                if(pane?.Viewport is {VisibleBodyCount:1}&&!pane.IsSceneLoading)break;
                await Task.Delay(25);
            }
            if(pane is null)throw new InvalidOperationException("The document has no 3D view in the main window.");
            var viewport=pane.Viewport??throw new InvalidOperationException("The document's native view was not made.");
            if(viewport.VisibleBodyCount!=1)throw new InvalidOperationException($"{viewport.VisibleBodyCount} bodies shown in the main window.");
            // Fit, as the user would (F): the view's eased camera move, then the picture the view saves.
            document.FitView();
            for(int i=0;i<200&&pane.IsCameraAnimationActive;i++)await Task.Delay(25);
            await Task.Delay(200);
            var picture=Path.Combine(output,"main-window.bmp");
            if(!document.SaveViewImage(picture))throw new InvalidOperationException("The 3D view did not take the request for its picture.");
            return $"{viewport.VisibleBodyCount} body shown in the main window's 3D view ({pane.HostsBuilt} native view), picture {new FileInfo(picture).Length} bytes";
        }
        finally
        {
            mainWindow.CloseAfterSmoke();
            // The views let go of their native windows after the window has gone.
            await Task.Delay(200);
            await services.DisposeAsync();
        }
    }
    private static async Task Step(SelfCheckReport report,string name,Func<Task<string>> step)
    {
        try{report.Steps.Add(new(name,true,await step()));}
        catch(Exception error){report.Steps.Add(new(name,false,error.ToString()));}
    }
}

internal sealed class SelfCheckReport
{
    public string ProcessPath {get;set;}="";
    public bool IsDynamicCodeSupported {get;set;}
    public bool Passed {get;set;}
    public double ElapsedMs {get;set;}
    public List<SelfCheckStep> Steps {get;set;}=[];
}
internal sealed record SelfCheckStep(string Name,bool Passed,string Detail);

[JsonSourceGenerationOptions(WriteIndented=true)]
[JsonSerializable(typeof(SelfCheckReport))]
internal sealed partial class SelfCheckJson:JsonSerializerContext;
