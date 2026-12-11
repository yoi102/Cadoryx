namespace Cadoryx.wpf;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--native-drawing-worker",var drawingDirectory])
            return Cadoryx.Kernel.Occt.Workers.IsolatedDrawingExecutor.RunWorkerAsync(drawingDirectory).GetAwaiter().GetResult();
        if(args is ["--native-thread-worker",var threadDirectory])
            return Cadoryx.Kernel.Occt.Workers.IsolatedMetricThreadExecutor.RunWorkerAsync(threadDirectory).GetAwaiter().GetResult();
        if (args is ["--import-worker", var source, var directory])
            return Cadoryx.Kernel.Occt.Workers.IsolatedExchangeImporter.RunWorkerAsync(source, directory, new Cadoryx.IO.CadDocumentStorage()).GetAwaiter().GetResult();
        var app = new App();app.InitializeComponent();return app.Run();
    }
}
