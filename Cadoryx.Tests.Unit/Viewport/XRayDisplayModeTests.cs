using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests.Viewport;

public sealed class XRayDisplayModeTests
{
    [Fact]
    public async Task DisplayCommandsSwitchAndRestoreViewWithoutEditingTheDocument()
    {
        var kernel=new NoGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Display"),assets,kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var before=session.Snapshot;var history=session.HistoryUsage;
            var context=new CadCommandContext(document);var commands=new CadCommandLineService();
            var observed=new List<CadDisplayMode>();int changes=0;
            document.DisplayModeRequested+=(_,mode)=>observed.Add(mode);
            document.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(document.CurrentDisplayMode))changes++;};
            foreach(var (command,expected) in new[]
                {("DISPLAY XRAY",CadDisplayMode.XRay),("DISPLAY WIREFRAME",CadDisplayMode.Wireframe),
                 ("DISPLAY xray",CadDisplayMode.XRay),("DISPLAY SHADED",CadDisplayMode.Shaded)})
            {
                var result=await commands.ExecuteAsync(command,context);
                Assert.True(result.Success,result.Message);Assert.Equal(expected,document.CurrentDisplayMode);
                Assert.Equal(expected.ToString().ToUpperInvariant(),context.DisplayMode);
            }
            Assert.Equal(new[]{CadDisplayMode.XRay,CadDisplayMode.Wireframe,CadDisplayMode.XRay,CadDisplayMode.Shaded},observed);
            Assert.Equal(4,changes);
            Assert.False((await commands.ExecuteAsync("DISPLAY XRAY EXTRA",context)).Success);
            Assert.Throws<ArgumentOutOfRangeException>(()=>document.SetDisplay((CadDisplayMode)99));
            Assert.Same(before,session.Snapshot);Assert.Equal(history,session.HistoryUsage);
            Assert.False(session.CanUndo);Assert.Equal(0,assets.Count);
        }
        finally{document.Detach();}
    }

    private sealed class NoGeometryKernel : IGeometryKernel
    {
        public string Version=>"Display tests must not evaluate geometry";
        public bool Supports(GeometryRecipe recipe)=>false;
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Unexpected geometry evaluation.");
        public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
}
