using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>A thread with a dispatcher on a desktop of its own. Windows opened there are real but never on the screen and never get the user's input.</summary>
public sealed class HiddenDesktop:IDisposable
{
    private const uint GenericAll=0x10000000;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern nint CreateDesktopW(string name,nint device,nint mode,uint flags,uint access,nint security);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool CloseDesktop(nint desktop);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern nint CreateThread(nint security,nint stack,ThreadStart start,nint parameter,uint flags,nint id);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle,uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);
    // A managed STA thread already owns a COM window when it starts, and such a thread cannot change desktops; a native one can, and becomes STA afterwards.
    private readonly ThreadStart start;private readonly nint thread;private readonly nint desktop;private Exception? failure;
    public Dispatcher Dispatcher {get;private set;}=null!;
    public HiddenDesktop()
    {
        desktop=CreateDesktopW("CadoryxTests"+Environment.ProcessId,0,0,0,GenericAll,0);
        if(desktop==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        using var ready=new ManualResetEventSlim();
        start=()=>
        {
            try
            {
                if(!SetThreadDesktop(desktop))throw new Win32Exception(Marshal.GetLastWin32Error());
                // Every window here may hold a 3D view (an editor with a view of its own does), and the first one loads OpenGL: Mesa has to be
                // loaded before it, or the driver's library stays loaded and no later view gets a context (2026-12-09). Loaded before the
                // thread is on its desktop, it keeps the thread from moving there.
                SoftwareOpenGl.Load();
                if(!Thread.CurrentThread.TrySetApartmentState(ApartmentState.STA))throw new InvalidOperationException("The thread cannot be single-threaded.");
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                StartApplication();
                Dispatcher=Dispatcher.CurrentDispatcher;
            }
            catch(Exception error){failure=error;return;}
            finally{ready.Set();}
            Dispatcher.Run();
        };
        thread=CreateThread(0,0,start,0,0,0);if(thread==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        ready.Wait();
        if(failure is not null)throw new InvalidOperationException("The hidden desktop could not start.",failure);
    }
    /// <summary>
    /// An application with the resources of the real one and nothing else. The real one starts by itself as soon as its thread has a dispatcher: it would open the
    /// main window and read and write the settings, layout and recovery files of the user.
    /// </summary>
    private static void StartApplication([CallerFilePath] string source="")
    {
        // The XAML reader finds XML namespaces only in assemblies that are loaded.
        foreach(var theme in new[]{"MaterialDesign*.dll","MahApps*.dll","*AvalonDock*.dll","Cadoryx.wpf*.dll"}.SelectMany(p=>Directory.GetFiles(AppContext.BaseDirectory,p)))System.Reflection.Assembly.Load(Path.GetFileNameWithoutExtension(theme));
        var app=new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
        var root=System.Xml.Linq.XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","App.xaml")).Root!;
        var resources=root.Elements().Single(e=>e.Name.LocalName=="Application.Resources").Elements().Single();
        System.Windows.ResourceDictionary Parse(System.Xml.Linq.XElement element)
        {
            foreach(var prefix in root.Attributes().Where(a=>a.IsNamespaceDeclaration&&a.Name.LocalName!="xmlns"))
                if(element.Attribute(prefix.Name) is null)element.Add(new System.Xml.Linq.XAttribute(prefix.Name,prefix.Value.Replace("clr-namespace:Cadoryx.wpf","clr-namespace:Cadoryx.wpf;assembly=Cadoryx.wpf")));
            return (System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Parse(element.ToString(),new System.Windows.Markup.ParserContext{BaseUri=new("pack://application:,,,/")});
        }
        // One after the other, as the real application does it: a later dictionary uses the resources of the earlier ones.
        var merged=resources.Elements().Single(e=>e.Name.LocalName=="ResourceDictionary.MergedDictionaries");merged.Remove();
        foreach(var dictionary in merged.Elements().ToArray())app.Resources.MergedDictionaries.Add(Parse(dictionary));
        app.Resources.MergedDictionaries.Add(Parse(resources));
        // What the main window registers when it is made, for the windows the tests open without it.
        Cadoryx.wpf.Controls.NumberBoxExpressions.Register();
    }
    public Task Run(Func<Task> action)=>Dispatcher.InvokeAsync(()=>{ReleaseKeys();return action();}).Task.Unwrap();
    public Task Run(Action action)=>Dispatcher.InvokeAsync(()=>{ReleaseKeys();action();}).Task;
    /// <summary>Lets the layout, rendering and posted work of the thread finish, and no key be down after it.</summary>
    public static async Task Settle(int milliseconds=0)
    {
        await Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        if(milliseconds>0)await Task.Delay(milliseconds);
        ReleaseKeys();
    }
    /// <summary>
    /// Lets go of every key and mouse button in the key state of the thread, which the 3D view and WPF ask for Shift, Ctrl and Alt. A thread starts
    /// with the keys that are down on the keyboard: one the user held on their own desktop just then stayed down here, where no input comes to let
    /// it go, for all tests after it (2026-12-16).
    /// </summary>
    public static void ReleaseKeys()
    {
        var state=new byte[256];
        if(!GetKeyboardState(state)||Array.TrueForAll(state,key=>(key&0x80)==0))return;
        for(int key=0;key<state.Length;key++)state[key]&=0x7F;
        SetKeyboardState(state);
    }
    /// <summary>Puts keys down in the key state of the thread, as if the user had held them when it started.</summary>
    public static void HoldKeys(params int[] keys)
    {
        var state=new byte[256];if(!GetKeyboardState(state))throw new Win32Exception(Marshal.GetLastWin32Error());
        foreach(int key in keys)state[key]|=0x80;
        SetKeyboardState(state);
    }
    public void Dispose(){Dispatcher.InvokeShutdown();WaitForSingleObject(thread,5000);CloseHandle(thread);GC.KeepAlive(start);CloseDesktop(desktop);}
}

[CollectionDefinition("Hidden desktop",DisableParallelization=true)]
public sealed class HiddenDesktopCollection:ICollectionFixture<HiddenDesktop>;
