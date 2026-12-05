using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Cadoryx.wpf.Views.Dialogs;
using MahApps.Metro.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06: exporting asked twice. After the file was chosen a second dialog came, for STEP and IGES with nothing but one
/// ticked box ("Only visible objects"); for OBJ and 3MF it was titled "STL mesh" and offered "Binary STL"; and the fineness of a
/// mesh went back to 0.1 mm and 30° at every export. An exact format is written at once now, and a mesh is asked under its own
/// name with the values of the last export.
/// </summary>
[Collection("Hidden desktop")]
public sealed class ExportOptionsWindowTests(HiddenDesktop desktop)
{
    [Fact]
    public Task AnExactFormatIsWrittenAtOnceAndAMeshIsAskedWithTheLastValues()=>desktop.Run(async ()=>
    {
        ExportOptionsDialog.ForgetLast();
        var windows=new List<Window>();
        async Task<ExportOptionsDialog> Shown(string path)
        {
            var dialog=new ExportOptionsDialog(path);
            var window=new Window{Width=520,Height=460,Content=dialog,ShowActivated=false};windows.Add(window);
            window.Show();await HiddenDesktop.Settle(50);return dialog;
        }
        static T Part<T>(ExportOptionsDialog dialog,string name) where T:class=>Assert.IsType<T>(dialog.FindName(name),exactMatch:false);
        try
        {
            // STEP and IGES have nothing to ask: the visible bodies are written.
            foreach(var name in new[]{"part.step","part.stp","part.STEP","part.iges","part.igs"})Assert.False(ExportOptionsDialog.AsksFor(name),name);
            foreach(var name in new[]{"part.stl","part.OBJ","part.3mf"})Assert.True(ExportOptionsDialog.AsksFor(name),name);
            var direct=ExportOptionsDialog.Direct(@"C:\out\part.step");
            Assert.Equal(@"C:\out\part.step",direct.Path);Assert.True(direct.VisibleOnly);

            // The first mesh starts from the round numbers, and STL has its binary choice.
            var stl=await Shown(@"C:\out\part.stl");
            var linear=Part<NumericUpDown>(stl,"LinearInput");var angle=Part<NumericUpDown>(stl,"AngleInput");var binary=Part<CheckBox>(stl,"BinaryCheck");
            Assert.Equal(0.1,linear.Value);Assert.Equal(30,angle.Value);Assert.True(binary.IsChecked);Assert.Equal(Visibility.Visible,binary.Visibility);
            Assert.Equal(Visibility.Visible,Part<StackPanel>(stl,"StlSettings").Visibility);
            linear.Value=0.02;angle.Value=10;binary.IsChecked=false;
            Part<Button>(stl,"ExportButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var request=Assert.IsType<Cadoryx.ViewModels.Services.Platform.CadExportRequest>(stl.Request);
            Assert.Equal(0.02,request.LinearDeflectionMm);Assert.Equal(10*Math.PI/180,request.AngularDeflectionRad,12);Assert.False(request.BinaryStl);Assert.True(request.VisibleOnly);

            // The next mesh is offered the same fineness; an OBJ is not called an STL and has no binary STL to choose.
            var obj=await Shown(@"C:\out\part.obj");
            Assert.Equal(0.02,Part<NumericUpDown>(obj,"LinearInput").Value);Assert.Equal(10,Part<NumericUpDown>(obj,"AngleInput").Value);
            Assert.Equal(Visibility.Collapsed,Part<CheckBox>(obj,"BinaryCheck").Visibility);
            var title=Part<TextBlock>(obj,"FormatText").Text;
            Assert.Contains("OBJ",title);Assert.DoesNotContain("STL",title);
            Assert.DoesNotContain("STL",Part<TextBlock>(obj,"SemanticsText").Text);

            // And the STL's own choice is remembered as well.
            var again=await Shown(@"C:\out\other.stl");
            Assert.False(Part<CheckBox>(again,"BinaryCheck").IsChecked);Assert.Equal(Visibility.Visible,Part<CheckBox>(again,"BinaryCheck").Visibility);
            Assert.Contains("STL",Part<TextBlock>(again,"FormatText").Text);
        }
        finally{foreach(var window in windows)window.Close();ExportOptionsDialog.ForgetLast();}
    });
}
