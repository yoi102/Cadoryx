using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Serialization;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Diagnostics;

/// <summary>
/// <c>--self-check &lt;folder&gt; [exchange file]</c>: what the published (NativeAOT) application must be able to do with the kernel, the
/// storage and the native view, checked in the application itself and written to <c>self-check.json</c> in the folder, with a picture of
/// the view (<c>viewport.bmp</c>). A box is made, saved and read back (the document format), an exchange file is read through the
/// import worker (this executable started again), and the box is drawn in the native viewer in a window; then the main window is made
/// from the application's services and draws a box made in a new document in its 3D view (<c>main-window.bmp</c>). The deletion of a body
/// something still names is refused; a drawing sheet is exported to DWG (ACadSharp) and DXF and both are read again; the parameter editor's
/// table (Avalonia.Controls.DataGrid) is sorted by a column. The exit code is 0 when every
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
                    using var loaded=await new Cadoryx.Kernel.Occt.Workers.IsolatedExchangeImporter(new CadDocumentStorage(),Services.AppComposition.WorkerExecutable).ImportAsync(exchange,new MemoryAssetStore());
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
            // A drawing sheet exported as the drawing window exports it: DWG through ACadSharp (Cadoryx.Dwg writes the file, reads it back
            // and compares every line and text before it saves it) and DXF; both files then read as the sketch editor imports them.
            await Step(report,"dwg",async ()=>
            {
                await using var drawn=new CadDocumentSession(DocumentSnapshot.Create("Drawing"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
                await drawn.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
                var sheet=DrawingSheetTemplate.Create("Self-check");await drawn.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
                await drawn.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Top",DrawingViewKind.Top,new(100,75),1));
                var layout=DrawingPageLayout.Create(drawn.Snapshot.DrawingSheets[sheet.Id],1,1);
                var dwg=Path.Combine(output,"self-check.dwg");var dxf=Path.Combine(output,"self-check.dxf");
                Cadoryx.Dwg.TechnicalDrawingDwg.Write(drawn.Snapshot,dwg);TechnicalDrawingDxf.Write(drawn.Snapshot,dxf);
                var fromDwg=Cadoryx.Dwg.SketchDwgImport.Read(dwg);var fromDxf=SketchDxfImport.Read(File.ReadAllText(dxf));
                // The DWG states millimetres ($INSUNITS); the drawing's DXF writes no header, so the reader takes its millimetre default.
                if(fromDwg.Entities.IsDefaultOrEmpty||fromDwg.Entities.Length>layout.Lines.Length||fromDwg.Entities.Length!=fromDxf.Entities.Length||
                   fromDwg.Unit!="mm"||fromDxf.Unit!="mm (not stated)")
                    throw new InvalidOperationException($"{layout.Lines.Length} lines drawn; DWG read as {fromDwg.Entities.Length} entities ({fromDwg.Unit}; left out: {fromDwg.SkippedText}), "+
                        $"DXF as {fromDxf.Entities.Length} ({fromDxf.Unit}; left out: {fromDxf.SkippedText}).");
                return $"{layout.Lines.Length} lines and {layout.Labels.Count(l=>!string.IsNullOrWhiteSpace(l.Text))} texts drawn; DWG {new FileInfo(dwg).Length} bytes read as "+
                    $"{fromDwg.Entities.Length} entities (left out: {fromDwg.SkippedText}), DXF {new FileInfo(dxf).Length} bytes as {fromDxf.Entities.Length} (left out: {fromDxf.SkippedText})";
            });
            await Step(report,"datagrid",()=>DataGridAsync(kernel));
            // The main window's own title bar as Windows takes it: caption, commands, double click, full screen (TitleBarCheck.cs).
            await Step(report,"title-bar",TitleBarCheck.RunAsync);
            // The mouse and the keys in the main window's 3D view, as window messages to the native view (SelfCheck.ViewportInput.cs).
            await ViewportInputAsync(report,output);
            // The look of the main window and of the key windows, drawn to pictures in both themes and two languages (SelfCheck.Look.cs).
            await LookAsync(report,output);
            // An agent's MCP requests through the published Cadoryx.Mcp.exe to the main window's CAD tools (McpCheck.cs). Last: it turns the
            // settings' HTTP service off, which the settings pictures above show on.
            await Step(report,"mcp",McpCheck.RunAsync);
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
            // The side panels: the toolboxes AppComposition registers through AvalonDock.DependencyInjection (AddToolbox, made by the
            // service provider from their constructors).
            var toolboxes=main.LayoutService.Anchorables.OfType<AvalonDock.Core.IToolbox>().Select(t=>t.GetType().Name).ToArray();
            string[] expected=["ModelTreeToolboxViewModel","PropertiesToolboxViewModel","ReviewToolboxViewModel","BomToolboxViewModel","AiAssistantToolboxViewModel",
                "CommandLineToolboxViewModel","MessagesToolboxViewModel"];
            if(!expected.All(toolboxes.Contains))throw new InvalidOperationException("The side panels are "+string.Join(", ",toolboxes)+".");
            return $"{viewport.VisibleBodyCount} body shown in the main window's 3D view ({pane.HostsBuilt} native view), picture {new FileInfo(picture).Length} bytes, "+
                $"{toolboxes.Length} side panels";
        }
        finally
        {
            mainWindow.CloseAfterSmoke();
            // The views let go of their native windows after the window has gone.
            await Task.Delay(200);
            await services.DisposeAsync();
        }
    }
    /// <summary>
    /// The tables of the editors (Avalonia.Controls.DataGrid): the parameter editor's window with three parameters in its table, sorted by
    /// the name column both ways as a click on the column's header sorts it. The grid sorts by the path of the column's binding, which it
    /// reads from the rows by reflection, and finds by reflection which bound columns can be edited; the rows are those of the shared view
    /// models.
    /// </summary>
    private static async Task<string> DataGridAsync(OcctGeometryKernel kernel)
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Parameters"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var document=new global::Cadoryx.ViewModels.CadDocumentViewModel(session,kernel,new CadMessageLog());
        var editor=new global::Cadoryx.ViewModels.ParameterEditorViewModel(document,kernel);
        string[] names=["height","width","depth"];
        foreach(var name in names){editor.NewParameterCommand.Execute(null);editor.ParameterName=name;editor.ApplyParameterCommand.Execute(null);}
        if(!editor.Parameters.Select(p=>p.Name).SequenceEqual(names))throw new InvalidOperationException("The parameters were not added: "+editor.Status);
        var window=new Views.ParameterEditorWindow(editor){ShowActivated=false};
        try
        {
            window.Show();
            var grid=window.FindControl<DataGrid>("ParameterList")??throw new InvalidOperationException("The parameter editor has no table.");
            for(int i=0;i<400&&grid.GetVisualDescendants().OfType<DataGridRow>().Count()<names.Length;i++)await Task.Delay(25);
            string[] Order()=>grid.CollectionView.Cast<global::Cadoryx.ViewModels.ParameterRow>().Select(r=>r.Name).ToArray();
            string[] Shown()=>grid.GetVisualDescendants().OfType<DataGridRow>().Where(r=>r.IsVisible).OrderBy(r=>r.Index)
                .Select(r=>((global::Cadoryx.ViewModels.ParameterRow)r.DataContext!).Name).ToArray();
            // Whether a bound column can be edited is read from the row's property by reflection too: of the four, only the value has a
            // setter (without the property the grid takes every column as read-only, and an editable table could not be edited).
            bool[] readOnly=[..grid.Columns.Select(c=>c.IsReadOnly)];
            if(!readOnly.SequenceEqual([true,true,true,false]))throw new InvalidOperationException("Read-only columns: "+string.Join(", ",readOnly)+".");
            var column=grid.Columns[0];
            column.Sort(ListSortDirection.Ascending);await Task.Delay(100);
            string[] ascending=Order(),shownAscending=Shown();
            column.Sort(ListSortDirection.Descending);await Task.Delay(100);
            string[] descending=Order(),shownDescending=Shown();
            string[] expected=[..names.Order(StringComparer.Ordinal)];
            if(!ascending.SequenceEqual(expected)||!shownAscending.SequenceEqual(expected)||
               !descending.SequenceEqual(Enumerable.Reverse(expected))||!shownDescending.SequenceEqual(Enumerable.Reverse(expected)))
                throw new InvalidOperationException($"Sorted by {column.Header}: [{string.Join(", ",ascending)}] shown [{string.Join(", ",shownAscending)}], "+
                    $"then [{string.Join(", ",descending)}] shown [{string.Join(", ",shownDescending)}].");
            return $"{names.Length} rows sorted by the {column.Header} column: {string.Join(", ",ascending)}, then {string.Join(", ",descending)}; "+
                $"read-only columns {string.Join(", ",readOnly)}";
        }
        finally
        {
            // Closing the window disposes the editor (EditorClosing); disposing it again does nothing.
            window.Close();
            for(int i=0;i<200&&window.IsVisible;i++)await Task.Delay(25);
            await editor.DisposeAsync();document.Detach();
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
