using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AvalonDock;
using AvalonDock.Layout;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Services.Application;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>
    /// Regression test for startup primitive drawing issues (2026-12-13):
    /// 1) Viewport mouse construction must not raise spurious PreviewChanged scene redraws on every move.
    /// 2) Deeply nested single-child AvalonDock LayoutPanel chains in toolbox-layout-2.json self-heal on restore.
    /// 3) Focusing a NumericUpDown in ModelingToolboxView without editing must not cancel viewport construction.
    /// 4) Restarting the same primitive tool resets its default dimensions.
    /// 5) Degenerate 0px moves on Torus/Cone must not throw CadValidationException or abort construction.
    /// 6) Stage-2 height drags above the workplane horizon in perspective view must still commit on click 3.
    /// </summary>
    [ViewportFact]
    public async Task StartupPrimitiveDrawingStaysSmoothRecoversFocusAndHandlesEdgeCases()
    {
        var root = Directory.CreateTempSubdirectory("cadoryx-prim-reg-").FullName;
        // Seed a bloated 16-level single-child LayoutPanel layout file to verify startup self-healing.
        string nestedLayout = """{"_type":"LayoutDocumentPaneGroupDto","Orientation":"Horizontal","Children":[{"_type":"LayoutDocumentPaneDto","ShowHeader":true,"Children":[]}]}""";
        for (int i = 0; i < 16; i++)
        {
            string orient = i % 2 == 0 ? "Horizontal" : "Vertical";
            nestedLayout = $"{{\"_type\":\"LayoutPanelDto\",\"Orientation\":\"{orient}\",\"CanDock\":true,\"Children\":[{nestedLayout}]}}";
        }
        File.WriteAllText(Path.Combine(root, "toolbox-layout-2.json"),
            $"{{\"RootPanel\":{nestedLayout},\"TopSide\":{{\"Children\":[]}},\"RightSide\":{{\"Children\":[]}},\"LeftSide\":{{\"Children\":[]}},\"BottomSide\":{{\"Children\":[]}},\"FloatingWindows\":[],\"Hidden\":[]}}");

        Environment.SetEnvironmentVariable("CADORYX_USER_DATA", root);
        Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE", "memory");
        try
        {
            await desktop.Run(async () =>
            {
                Assert.True(SoftwareOpenGl.Load());
                var services = new ServiceCollection();
                App.ConfigureServices(services);
                await using var provider = services.BuildServiceProvider();
                provider.GetRequiredService<IApplicationCultureService>().ChangeCulture(2052);

                var log = provider.GetRequiredService<ICadMessageLog>();
                Exception? thrown = null;
                void Unhandled(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                { thrown ??= e.Exception; e.Handled = true; }
                Application.Current.DispatcherUnhandledException += Unhandled;

                var window = provider.GetRequiredService<MainWindow>();
                window.OpensWithDocument = false;
                var main = (MainWindowViewModel)window.DataContext;
                NumberExpression.Parameters = name => main.ActiveDocument is { } d ? NumberExpression.Lookup(d.Session.Snapshot, name) : null;
                try
                {
                    Application.Current.MainWindow = window;
                    window.ShowActivated = false;
                    window.Width = 1400;
                    window.Height = 900;
                    window.Show();
                    await HiddenDesktop.Settle(200);

                    // Nested single-child LayoutPanel chain should have collapsed on restore.
                    var dock = (ToggleDockingManager)window.FindName("dockManager");
                    int panelCount = dock.Layout.Descendents().OfType<LayoutPanel>().Count();
                    Assert.True(panelCount <= 4, $"Expected collapsed dock LayoutPanels (<=4), found {panelCount}.");

                    // 1. Click ModelingTab -> PrimitiveCylinder from Start Page.
                    var modelingTab = Tree(window).OfType<TabItem>().First(i => i.Name == "ModelingTab");
                    modelingTab.IsSelected = true;
                    await HiddenDesktop.Settle(80);
                    var cylBtn = Tree(window).OfType<Button>().First(b => AutomationProperties.GetAutomationId(b) == "PrimitiveCylinder");
                    await Press(cylBtn);

                    await Until(() => main.ActiveDocument is not null);
                    var doc = main.ActiveDocument!;
                    var host = await Ready(window);
                    await HiddenDesktop.Settle(100);
                    Exception? hostError = null;
                    host.Error += (_, e) => hostError ??= e;

                    var (w, h) = Size(host);
                    int cx = w / 2, cy = h / 2;

                    // 2. Draw Cylinder #1 and assert zero spurious PreviewChanged events during mouse moves/commits.
                    int previewEvents = 0;
                    doc.PreviewChanged += (_, _) => previewEvents++;

                    await Click(host, cx, cy);
                    for (int i = 1; i <= 20; i++)
                        SendMessageW(host.Handle, 0x200, 0, At(cx + i * 3, cy + i));
                    await HiddenDesktop.Settle(60);
                    await Click(host, cx + 60, cy + 20);
                    for (int i = 1; i <= 20; i++)
                        SendMessageW(host.Handle, 0x200, 0, At(cx + 60, cy + 20 - i * 3));
                    await HiddenDesktop.Settle(60);
                    await Click(host, cx + 60, cy - 40);

                    await Until(() => doc.Session.Snapshot.Bodies.Count == 1 && !doc.IsWorking, () => doc.ToolStatus);
                    Assert.Equal(0, previewEvents);
                    Assert.IsType<CylinderRecipe>(doc.Session.Snapshot.Features.Values.Single().Recipe);

                    // 3. Restart Cylinder (same ToolKind) -> defaults reset; focusing SizeX without typing keeps construction active.
                    await main.StartToolCommand.ExecuteAsync("Cylinder");
                    await HiddenDesktop.Settle(60);
                    Assert.True(doc.IsViewportConstructing);
                    Assert.Equal(15, doc.SizeX, 6);
                    Assert.Equal(40, doc.SizeZ, 6);

                    var sizeXBox = Tree(window).OfType<FrameworkElement>().First(e => e.Name == "ModelingSizeXInput");
                    sizeXBox.Focus();
                    await HiddenDesktop.Settle(50);
                    Assert.True(doc.IsViewportConstructing, "Focusing ModelingSizeXInput without editing must not cancel viewport drawing.");

                    await Click(host, cx - 90, cy);
                    await Move(host, cx - 40, cy + 20);
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx - 40, cy + 20);
                    await Move(host, cx - 40, cy - 40);
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx - 40, cy - 40);
                    await Until(() => doc.Session.Snapshot.Bodies.Count == 2 && !doc.IsWorking, () => doc.ToolStatus);

                    // 4. Torus 0px move after click 1 must not throw CadValidationException from NumericUpDown Minimum clamping.
                    await main.StartToolCommand.ExecuteAsync("Torus");
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx + 100, cy + 60);
                    SendMessageW(host.Handle, 0x200, 0, At(cx + 100, cy + 60)); // 0px move!
                    await HiddenDesktop.Settle(50);
                    Assert.True(doc.IsViewportConstructing, "Torus 0px move must not abort construction: " + doc.ToolStatus);
                    await Move(host, cx + 140, cy + 80);
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx + 140, cy + 80);
                    await Until(() => doc.Session.Snapshot.Bodies.Count == 3 && !doc.IsWorking, () => doc.ToolStatus);

                    // 5. Perspective Stage-2 height drag above the workplane horizon still commits on click 3.
                    doc.SetPerspective(true);
                    await HiddenDesktop.Settle(80);
                    await main.StartToolCommand.ExecuteAsync("Cylinder");
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx - 20, cy + 80);
                    await Move(host, cx + 20, cy + 95);
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx + 20, cy + 95);
                    Assert.True(doc.IsConstructionHeightStage);
                    // Move near very top of viewport (above horizon in perspective) and click 3.
                    await Move(host, cx + 20, 2);
                    await HiddenDesktop.Settle(50);
                    await Click(host, cx + 20, 2);
                    await Until(() => doc.Session.Snapshot.Bodies.Count == 4 && !doc.IsWorking, () => doc.ToolStatus);

                    Assert.Null(hostError);
                    Assert.Null(thrown);
                    Assert.DoesNotContain(log.Entries, e => e.Level == CadMessageLevel.Error);
                }
                finally
                {
                    window.CloseAfterSmoke();
                    await HiddenDesktop.Settle(100);
                    Application.Current.DispatcherUnhandledException -= Unhandled;
                    provider.GetRequiredService<IApplicationCultureService>().ChangeCulture(1033);
                }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("CADORYX_USER_DATA", null);
            Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE", null);
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
