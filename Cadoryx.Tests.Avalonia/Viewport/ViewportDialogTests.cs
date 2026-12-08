using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cadoryx.Ava.Views;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>The 3D view's dialogs: the numbers of a body feature (BodyEditDialog) and the text of a markup note (TextPromptWindow).</summary>
public sealed class ViewportDialogTests
{
    private static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Near(Vector3d expected,Vector3d actual)
    {
        Assert.Equal(expected.X,actual.X,9);Assert.Equal(expected.Y,actual.Y,9);Assert.Equal(expected.Z,actual.Z,9);
    }

    [AvaloniaFact]
    public void TheNumbersOfAMoveMakeItsRequest()
    {
        var form=new BodyEditForm("Move",null,null);
        Assert.Equal(["dx","dy","dz","angle"],form.Inputs.Keys);
        Assert.Equal(2,form.PlaneChoice!.SelectedIndex);Assert.False(form.Copy!.IsChecked);
        form.Inputs["dx"].Text="10";form.Inputs["dy"].Text="-5";form.Inputs["dz"].Text="2.5";form.Inputs["angle"].Text="90";
        form.PlaneChoice.SelectedIndex=0;form.Copy.IsChecked=true;
        Assert.True(form.TryAccept());
        var move=Assert.IsType<MoveBodyRequest>(form.Result);
        Assert.True(move.Copy);Near(new(10,-5,2.5),move.Delta.Translation);
        // A quarter turn about X takes Y to Z.
        Near(new(0,0,1),move.Delta.Rotation.Rotate(new Vector3d(0,1,0)));
        // Formulas with units as in every number box (2026-12-08): lengths in millimetres, the angle in degrees; one that is not a length
        // says why and makes no request.
        form.Inputs["dx"].Text="=2*5";form.Inputs["dy"].Text="1 in";form.Inputs["dz"].Text="0.5+2";form.Inputs["angle"].Text="pi/2*1rad";
        Assert.True(form.TryAccept());
        move=Assert.IsType<MoveBodyRequest>(form.Result);
        Near(new(10,25.4,2.5),move.Delta.Translation);Near(new(0,0,1),move.Delta.Rotation.Rotate(new Vector3d(0,1,0)));
        form.Inputs["dz"].Text="5deg";
        Assert.False(form.TryAccept());Assert.Null(form.Result);
        Assert.Equal(string.Format(Cadoryx.Lang.Strings.Strings.NumberExpressionNotLengthFormat,"5deg"),form.Error.Text);
    }

    [AvaloniaFact]
    public void AFeatureBeingEditedFillsInItsNumbersAndWrongNumbersSayWhy()
    {
        var scale=new BodyEditForm("Scale",new ScaleRecipe(null!,2.5,new(1,2,3)),null);
        Assert.Equal(2.5.ToString(System.Globalization.CultureInfo.CurrentCulture),scale.Inputs["factor"].Text);
        Assert.Equal(["1","2","3"],new[]{scale.Inputs["cx"].Text??"",scale.Inputs["cy"].Text??"",scale.Inputs["cz"].Text??""});
        Assert.True(scale.TryAccept());
        var request=Assert.IsType<ScaleBodyRequest>(scale.Result);
        Assert.Equal(2.5,request.Factor);Near(new(1,2,3),request.Center);
        // A factor of 0 makes no feature: the reason stands under the fields and nothing is returned.
        scale.Inputs["factor"].Text="0";
        Assert.False(scale.TryAccept());Assert.Null(scale.Result);
        Assert.Equal(BodyEditDialog.Invalid(new ScaleBodyRequest(0,default)),scale.Error.Text);
        // Text that is not a number says so.
        scale.Inputs["factor"].Text="abc";
        Assert.False(scale.TryAccept());Assert.Contains("abc",scale.Error.Text);

        // A split through the XZ plane, 7 mm along Y, comes back as that plane.
        var split=new BodyEditForm("Split",new SplitRecipe(null!,BodyEditDialog.Plane(1,7),true),null);
        Assert.Equal(1,split.PlaneChoice!.SelectedIndex);Assert.Equal("7",split.Inputs["offset"].Text);
        Assert.True(split.TryAccept());
        Assert.Equal(BodyEditDialog.Plane(1,7),Assert.IsType<SplitBodyRequest>(split.Result).Plane);
        Assert.Equal((2,-3.0),BodyEditDialog.PlaneChoice(BodyEditDialog.Plane(2,-3)));

        // A curve pattern needs a sketch of the part to follow: the last one is offered; without any it says what to do.
        var lonely=new BodyEditForm("CurvePattern",null,[]);
        Assert.False(lonely.TryAccept());Assert.NotEmpty(lonely.Error.Text!);
        var sketches=new[]{new BodyEditSketch(SketchId.New(),"Path 1"),new BodyEditSketch(SketchId.New(),"Path 2")};
        var pattern=new BodyEditForm("CurvePattern",null,sketches);
        Assert.Same(sketches[1],pattern.SketchChoice!.SelectedItem);Assert.Equal("4",pattern.Inputs["count"].Text);
        pattern.Inputs["count"].Text="1";Assert.False(pattern.TryAccept());
        pattern.Inputs["count"].Text="6";pattern.SketchChoice.SelectedIndex=0;pattern.Fuse!.IsChecked=true;
        Assert.True(pattern.TryAccept());
        Assert.Equal(new CurvePatternBodyRequest(sketches[0].Id,6,true,true),pattern.Result);

        // The reasons of numbers that make no feature.
        Assert.NotNull(BodyEditDialog.Invalid(new ThickenBodyRequest(-1)));Assert.NotNull(BodyEditDialog.Invalid(new ThinWallBodyRequest(0)));
        Assert.NotNull(BodyEditDialog.Invalid(new RibBodyRequest(default,0,false)));Assert.NotNull(BodyEditDialog.Invalid(new CurvePatternBodyRequest(default,1,true,false)));
        Assert.Null(BodyEditDialog.Invalid(new ScaleBodyRequest(0.5,default)));Assert.Null(BodyEditDialog.Invalid(new CurvePatternBodyRequest(default,2,true,false)));
        Assert.Throws<ArgumentOutOfRangeException>(()=>new BodyEditForm("Unknown",null,null));
    }

    [AvaloniaFact]
    public async Task TheDialogOverItsOwnerGivesTheRequestOnOkAndNothingOnCancel()
    {
        var owner=new Window{Width=600,Height=400};owner.Show();
        try
        {
            var confirmed=BodyEditDialog.ShowAsync(owner,"Thicken",new ThickenRecipe(null!,1.5));
            Dispatcher.UIThread.RunJobs();
            var form=Assert.IsType<BodyEditForm>(Assert.Single(owner.OwnedWindows));
            Assert.True(form.IsVisible);Assert.Equal("1.5".Replace(".",System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator),form.Inputs["t"].Text);
            form.Inputs["t"].Text="3";Click(form.OkButton);
            Assert.Equal(new ThickenBodyRequest(3),await confirmed);

            var cancelled=BodyEditDialog.ShowAsync(owner,"Thicken");
            Dispatcher.UIThread.RunJobs();
            Click(Assert.IsType<BodyEditForm>(Assert.Single(owner.OwnedWindows)).CancelButton);
            Assert.Null(await cancelled);

            // Wrong numbers keep the dialog open.
            var wrong=BodyEditDialog.ShowAsync(owner,"Thicken");
            Dispatcher.UIThread.RunJobs();
            var open=Assert.IsType<BodyEditForm>(Assert.Single(owner.OwnedWindows));
            open.Inputs["t"].Text="-2";Click(open.OkButton);Dispatcher.UIThread.RunJobs();
            Assert.False(wrong.IsCompleted);Assert.True(open.IsVisible);
            Click(open.CancelButton);Assert.Null(await wrong);
        }
        finally{owner.Close();}
    }

    [AvaloniaFact]
    public async Task TheTextPromptGivesTheTrimmedTextOnlyWhenThereIsSome()
    {
        var prompt=new TextPromptWindow(new TextPromptViewModel("Note"));
        prompt.Show();Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Equal("Note",prompt.Title);
            // Blank text cannot be accepted.
            Assert.False(prompt.OkButton.IsEnabled);
            prompt.NoteInput.Text="   ";Dispatcher.UIThread.RunJobs();Assert.False(prompt.OkButton.IsEnabled);
            prompt.NoteInput.Text="Check";Dispatcher.UIThread.RunJobs();
            Assert.True(prompt.OkButton.IsEnabled);Assert.Equal("Check",prompt.Prompt.Text);
            Assert.Equal(400,prompt.NoteInput.MaxLength);
        }
        finally{prompt.Close();}

        var owner=new Window{Width=600,Height=400};owner.Show();
        try
        {
            var asked=TextPromptWindow.AskAsync(owner,"Markup","  first  ");
            Dispatcher.UIThread.RunJobs();
            var window=Assert.IsType<TextPromptWindow>(Assert.Single(owner.OwnedWindows));
            Assert.Equal("  first  ",window.NoteInput.Text);
            window.NoteInput.Text="  A note  ";Dispatcher.UIThread.RunJobs();
            Click(window.OkButton);
            Assert.Equal("A note",await asked);

            var cancelled=TextPromptWindow.AskAsync(owner,"Markup","kept");
            Dispatcher.UIThread.RunJobs();
            Click(Assert.IsType<TextPromptWindow>(Assert.Single(owner.OwnedWindows)).CancelButton);
            Assert.Null(await cancelled);
        }
        finally{owner.Close();}
    }
}
