using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-16, finding of the review of 12-15: "click where the hole goes", "drag a rectangle" and the like stayed in the status bar after the
/// tool had ended, as if the next click were still theirs. What is asked for goes with the one who asked; a result or an error stays.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private static string Asked(string key)=>Strings.ResourceManager.GetString(key,Strings.Culture)!;

    [Fact]
    public async Task ThePromptOfAToolGoesWithTheTool()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        Assert.False(doc.IsToolWaiting);Assert.Null(doc.ToolPrompt);
        await f.Main.StartToolCommand.ExecuteAsync("Box");
        Assert.True(doc.IsToolWaiting);Assert.Equal(doc.ViewportDrawingHint,doc.ToolPrompt);Assert.Equal(doc.ViewportDrawingHint,f.Main.StatusText);
        doc.CancelCommand.Execute(null);
        Assert.False(doc.IsToolWaiting);Assert.Null(doc.ToolPrompt);
        Assert.DoesNotContain(doc.ViewportDrawingHint,new[]{f.Main.StatusText,doc.ToolStatus});

        // A tool started before another has ended asks in its place.
        await f.Main.StartToolCommand.ExecuteAsync("Box");doc.StartViewportSketch("Circle");
        Assert.Equal(Asked("ViewportSketchCircleHint"),doc.ToolPrompt);Assert.Equal(Asked("ViewportSketchCircleHint"),f.Main.StatusText);
        doc.CancelViewportSketch();Assert.NotEqual(Asked("ViewportSketchCircleHint"),f.Main.StatusText);Assert.Null(doc.ToolPrompt);
    }

    [Fact]
    public async Task ThePromptOfAPickGoesWithTheClickAndWithEsc()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        var picking=doc.PickModelAsync(TopologyKind.Face,Strings.HolePickHint);
        Assert.True(doc.IsToolWaiting);Assert.Equal(Strings.HolePickHint,f.Main.StatusText);
        // A click that hit nothing asks again, and that goes as well.
        doc.RejectModelPick();Assert.Equal(Strings.ModelPickMissed,f.Main.StatusText);Assert.Equal(Strings.ModelPickMissed,doc.ToolPrompt);
        doc.CancelModelPick();Assert.Null(await picking);
        Assert.Equal(Strings.Ready,f.Main.StatusText);Assert.Equal(Strings.ToolStatusHint,doc.ToolStatus);

        picking=doc.PickModelAsync(TopologyKind.Face,Strings.HolePickHint);
        doc.ReceiveModelPick(new(new OccurrencePath(doc.Session.Snapshot.Id,[]),BodyId.New(),1,"face",new(1,2,3),new(1,2,3)));
        Assert.NotNull(await picking);Assert.Equal(Strings.Ready,f.Main.StatusText);

        // Said meanwhile by someone else: it is not a prompt of the pick and stays.
        picking=doc.PickModelAsync(TopologyKind.Face,Strings.HolePickHint);f.Main.StatusText="Saved";
        doc.CancelModelPick();await picking;Assert.Equal("Saved",f.Main.StatusText);
        // One who asks for several clicks in a row holds the prompt between them.
        using(doc.HoldToolPrompt())
        {
            picking=doc.PickModelAsync(TopologyKind.Edge,Strings.WeldmentPickPointsHint);
            doc.ReceiveModelPick(new(new OccurrencePath(doc.Session.Snapshot.Id,[]),BodyId.New(),1,"edge",new(1,2,3),new(1,2,3),TopologyKind.Edge));
            await picking;Assert.Equal(Strings.WeldmentPickPointsHint,f.Main.StatusText);
        }
        Assert.Equal(Strings.Ready,f.Main.StatusText);
    }

    [Fact]
    public async Task APickInsideAToolGivesWayToTheToolsOwnHint()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        doc.StartTool("Cylinder");doc.UseTypedValues();Assert.Equal(CadModelingMode.Tool,doc.ModelingMode);Assert.False(doc.IsViewportConstructing);
        var picking=doc.PickModelAsync(TopologyKind.Edge,Asked("RevolveAxisPickHint"));
        Assert.Equal(Asked("RevolveAxisPickHint"),f.Main.StatusText);
        doc.CancelModelPick();await picking;
        Assert.Equal(Strings.ModelingValuesHint,f.Main.StatusText);Assert.Equal(Strings.ModelingValuesHint,doc.ToolPrompt);
        doc.CancelCommand.Execute(null);Assert.NotEqual(Strings.ModelingValuesHint,f.Main.StatusText);Assert.Null(doc.ToolPrompt);
    }

    /// <summary>The tools of the Properties panel and the mate, each ended with Esc, or by the next one, which asks in its place.</summary>
    [Fact]
    public async Task ThePromptsOfThePanelsToolsGoWithEsc()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        var tools=new (string Name,Action Start,Func<bool> Waits)[]
        {
            ("datum",()=>doc.DatumTool.Start(DatumConstructionTarget.Plane),()=>doc.IsDatumToolActive),
            ("conversion to sheet metal",()=>doc.SheetMetalConversionTool.StartCommand.Execute(null),()=>doc.IsSheetMetalConversionActive),
            ("edge flange",()=>doc.EdgeFlangeTool.StartCommand.Execute(null),()=>doc.IsEdgeFlangeToolActive),
            ("sketched bend",()=>doc.SketchedBend.StartCommand.Execute(null),()=>doc.IsSketchedBendActive),
            ("insert component",()=>doc.ComponentInsertion.StartCommand.Execute(null),()=>doc.IsInsertingComponent),
            ("mate",()=>doc.AssemblyConstraints.StartMateCommand.Execute(null),()=>doc.AssemblyConstraints.IsMating)
        };
        var asked=new List<string>();
        foreach(var (name,start,waits) in tools)
        {
            start();Assert.True(waits(),name);Assert.True(doc.IsToolWaiting,name);
            Assert.True(doc.ToolPrompt is {Length:>0},name);Assert.Equal(doc.ToolPrompt,f.Main.StatusText);asked.Add(f.Main.StatusText);
            if(name=="mate")doc.AssemblyConstraints.CancelPick();
            else Assert.True(doc.TryHandlePanelToolKey(isEnter:false,isEscape:true,focusIsComboBox:false,focusIsTextBox:false,_=>{}),name);
            Assert.False(waits(),name);Assert.Null(doc.ToolPrompt);
            Assert.True(f.Main.StatusText==Strings.Ready||f.Main.StatusText==Strings.AssemblyMateCanceled,name+": "+f.Main.StatusText);
        }
        Assert.Equal(tools.Length,asked.Distinct().Count());
        // One started in the other's place.
        for(int i=1;i<tools.Length;i++){tools[i-1].Start();tools[i].Start();Assert.Equal(asked[i],f.Main.StatusText);}
        doc.StartTool("Box");Assert.Equal(doc.ViewportDrawingHint,f.Main.StatusText);doc.CancelModeling();Assert.DoesNotContain(f.Main.StatusText,asked);
    }

    [Fact]
    public async Task AResultAndTheErrorThatEndedAToolStay()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        // Told when nothing waits: no prompt, and the next tool that comes and goes does not take it back by itself.
        doc.ToolStatus="Datum 1 made.";Assert.Null(doc.ToolPrompt);Assert.Equal("Datum 1 made.",f.Main.StatusText);
        var picking=doc.PickModelAsync(TopologyKind.Face,Strings.HolePickHint);doc.CancelModelPick();await picking;
        doc.ToolStatus="That face is not flat.";Assert.Equal("That face is not flat.",f.Main.StatusText);Assert.Null(doc.ToolPrompt);
        // Told while a tool waits, it is the tool's own news and goes with it.
        await f.Main.StartToolCommand.ExecuteAsync("Box");doc.ToolStatus="Width must be positive.";
        Assert.Equal("Width must be positive.",f.Main.StatusText);
        doc.CancelCommand.Execute(null);Assert.NotEqual("Width must be positive.",f.Main.StatusText);
    }

    [Fact]
    public async Task ThePromptsOfTheViewsModesGoWithTheModes()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        doc.ViewRequested+=(_,request)=>{if(request is CadViewRequest.Walk {Active:true} walk)walk.Done=true;};

        // The rectangle is drawn, or given up: "drag a rectangle" goes.
        f.Main.ZoomWindowCommand.Execute(null);Assert.Equal(Strings.ZoomWindowHint,f.Main.StatusText);
        doc.EndZoomWindow();Assert.Equal(Strings.Ready,f.Main.StatusText);
        // The lasso is drawn: the view ends it.
        f.Main.SelectWithShapeCommand.Execute("Lasso");Assert.Equal(Strings.LassoSelectStatus,f.Main.StatusText);
        doc.EndSelectionShape();Assert.Equal(Strings.Ready,f.Main.StatusText);
        // Ended by its own command, it says so; that is news and stays.
        f.Main.SelectWithShapeCommand.Execute("Circle");f.Main.SelectWithShapeCommand.Execute("Circle");Assert.Equal(Strings.ShapeSelectEnded,f.Main.StatusText);
        // The walk, left with Esc in the view.
        f.Main.WalkViewCommand.Execute(null);Assert.Equal(Strings.WalkViewStatus,f.Main.StatusText);
        doc.EndWalk(false);Assert.Equal(Strings.Ready,f.Main.StatusText);
        // Facing a plane, done with the click on a flat face.
        f.Main.AlignViewCommand.Execute(null);Assert.Equal(Strings.AlignViewHint,f.Main.StatusText);
        doc.Review.AcceptViewportPoint(new(new(1,2,3),new(0,0,1)));Assert.Equal(Strings.Ready,f.Main.StatusText);
        // The turntable, stopped from the view.
        f.Main.ToggleTurntableCommand.Execute(null);Assert.Equal(Strings.TurntableOnStatus,f.Main.StatusText);
        // A mode begun beside it asks in front of it, and gives the word back.
        f.Main.ZoomWindowCommand.Execute(null);Assert.Equal(Strings.ZoomWindowHint,f.Main.StatusText);
        doc.EndZoomWindow();Assert.Equal(Strings.TurntableOnStatus,f.Main.StatusText);
        doc.SetTurntable(false);Assert.Equal(Strings.Ready,f.Main.StatusText);
    }

    [Fact]
    public async Task ADocumentGoneBackToAsksAgainAndThePromptOfTheOneLeftGoes()
    {
        await using var f=new Fixture();await New(f.Main);var first=f.Main.ActiveDocument!;
        f.Main.ZoomWindowCommand.Execute(null);Assert.Equal(Strings.ZoomWindowHint,f.Main.StatusText);
        await New(f.Main);var second=f.Main.ActiveDocument!;Assert.NotSame(first,second);
        Assert.NotEqual(Strings.ZoomWindowHint,f.Main.StatusText);
        f.Main.ActiveDocument=first;Assert.Equal(Strings.ZoomWindowHint,f.Main.StatusText);
        // What a document does not wait for does not disturb what is shown.
        f.Main.ActiveDocument=second;f.Main.StatusText="Saved";first.EndZoomWindow();f.Main.ActiveDocument=first;Assert.Equal("Saved",f.Main.StatusText);
    }

    [Fact]
    public async Task APromptFollowsTheInterfaceLanguage()
    {
        var previousUi=CultureInfo.CurrentUICulture;var previousStrings=Strings.Culture;
        try
        {
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("en-US");Strings.Culture=null;
            await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
            f.Main.ZoomWindowCommand.Execute(null);string english=f.Main.StatusText;Assert.Equal(Strings.ZoomWindowHint,english);
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");f.Main.ChangeCultureCommand.Execute("2052");
            Assert.NotEqual(english,f.Main.StatusText);Assert.Equal(Strings.ZoomWindowHint,f.Main.StatusText);
            // It is still the prompt: it goes with the mode.
            doc.EndZoomWindow();Assert.Equal(Strings.Ready,f.Main.StatusText);
            // What is no prompt stays as it was said.
            f.Main.StatusText="Saved";CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("ja-JP");f.Main.ChangeCultureCommand.Execute("1041");Assert.Equal("Saved",f.Main.StatusText);
        }
        finally{CultureInfo.CurrentUICulture=previousUi;Strings.Culture=previousStrings;}
    }

    [Fact]
    public async Task TheNoteAboutAnOpenEditorGoesWithTheEditor()
    {
        var host=new OpenEditor();
        await using var f=new Fixture(parameters:host,editors:new Editors(host));await New(f.Main);
        var editing=f.Main.EditParametersCommand.ExecuteAsync(null);
        await f.Main.StartToolCommand.ExecuteAsync("Box");Assert.Equal(Strings.EditorOpenBlocked,f.Main.StatusText);
        host.Closed.TrySetResult();await editing;
        Assert.Equal(Strings.Ready,f.Main.StatusText);
        // Anything else said meanwhile stays.
        editing=f.Main.EditParametersCommand.ExecuteAsync(null);f.Main.StatusText="Saved";host.Closed.TrySetResult();await editing;Assert.Equal("Saved",f.Main.StatusText);
    }
}

/// <summary>The message of the status bar takes what it needs; the key hints have the rest (2026-12-16).</summary>
public sealed class StatusBarShareTests
{
    [Theory]
    // A short message: the hints start at two fifths, as before; in a narrow bar the message keeps 120.
    [InlineData(860,50,0,344)][InlineData(860,344,0,344)][InlineData(200,50,0,120)]
    // A longer one takes what it needs, up to the whole width.
    [InlineData(860,500,0,500)][InlineData(860,860,0,860)][InlineData(860,1400,0,860)][InlineData(100,400,0,100)]
    // The hints stand still while the message counts along; a text clearly shorter gives the room back.
    [InlineData(860,495,500,500)][InlineData(860,505,500,505)][InlineData(860,460,500,500)][InlineData(860,455,500,455)][InlineData(860,50,500,344)]
    // A width of before that does not fit the bar any more is not kept.
    [InlineData(400,380,410,380)]
    public void TheMessageTakesWhatItNeeds(double free,double needed,double last,double expected)=>
        Assert.Equal(expected,StatusBarShare.Message(free,needed,last),6);
}
