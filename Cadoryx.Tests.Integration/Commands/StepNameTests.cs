using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cadoryx.Agent;
using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Commands;

/// <summary>
/// 2026-12-16: the command log and the undo list name a step as the user's own command is named, in the user's language: a drawing made by
/// hand, what the assistant did and what was typed as DRAWING or MODEL. In a Chinese or Japanese window they said "Create drawing view",
/// "Drawing create" and "Model edit". Here the steps are done on a real part and read from the log.
/// </summary>
[Collection("ModelAgentNativeGates")]
public sealed partial class StepNameTests
{
    [GeneratedRegex("[A-Za-z]{3,}")] private static partial Regex EnglishWord();
    private sealed class Icons:IToolboxIconProvider
    {public object ModelTree=>"";public object Properties=>"";public object Modeling=>"";public object Messages=>"";}

    /// <summary>A part with a block, its command log, the assistant's tools and the command line. The names the user gives are Chinese.</summary>
    private sealed class Scene:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}public CadAgentToolset Tools {get;}
        public CommandLineToolboxViewModel Terminal {get;}
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public Scene()
        {
            Session=new(DocumentSnapshot.Create("泵体"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());
            Tools=new(new CadCommandLineService(),Document);
            Terminal=new(new CadCommandLineService(),new Icons(),new CadMessageLog());Terminal.Bind(Document);
        }
        public CadBody Body=>Session.Snapshot.Bodies.Values.Single();
        /// <summary>What the log says was done, newest last.</summary>
        public string[] Logged=>[..Terminal.Entries.Where(e=>e.Kind=="Action").Select(e=>e.Text)];
        public async Task<JsonObject> Ask(string tool,JsonObject request)
        {
            request["documentId"]=Session.Snapshot.Id.ToString();request["stateId"]=Session.Snapshot.StateId.ToString();
            var reply=JsonNode.Parse(await Tools.ExecuteAsync(new("1",tool,request.ToJsonString()),default))!.AsObject();
            Assert.True(reply["success"]!.GetValue<bool>(),reply.ToJsonString());return reply;
        }
        /// <summary>One line typed into the command line.</summary>
        public async Task Type(string line)
        {
            Terminal.CommandText=line;await Terminal.ExecuteCommand.ExecuteAsync(null);
            Assert.DoesNotContain(Terminal.Entries,e=>e.Kind=="Error");
        }
        public async ValueTask DisposeAsync()
        {leaks.BeginDispose();Terminal.Bind(null);Document.Detach();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }
    private static async Task In(string culture,Func<Task> run)
    {
        var previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(culture);
        try{await run();}finally{CultureInfo.CurrentUICulture=previous;}
    }
    private static JsonObject Author(object value)=>JsonSerializer.SerializeToNode(value)!.AsObject();

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public Task TheStepsOfADrawingAreLoggedUnderTheirNamesInTheUsersLanguage(string culture)=>In(culture,async()=>
    {
        await using var s=new Scene();await s.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,10,RigidTransform3d.Identity),"底板"));
        int before=s.Logged.Length;
        var sheet=DrawingSheetTemplate.Create("图纸");Guid view=Guid.NewGuid();
        ICadDocumentCommand[] steps=
        [
            TechnicalDrawingCommands.AddSheet(sheet),TechnicalDrawingCommands.AddView(sheet.Id,view,"俯视图",DrawingViewKind.Top,new(80,60),2),
            DrawingSheetNoteCommands.AddNote(sheet.Id,Guid.NewGuid(),"去毛刺",new(25,110),3.5),
            DrawingAnnotationCommands.SetPartsTable(sheet.Id,new Point2d(20,200)),TechnicalDrawingCommands.Refresh(),
            DrawingAnnotationCommands.SetPartsTable(sheet.Id,null),TechnicalDrawingCommands.DeleteView(sheet.Id,view)
        ];
        foreach(var step in steps)await s.Session.ExecuteAsync(step);
        await s.Session.UndoAsync();await s.Session.RedoAsync();
        var names=steps.Select(step=>step.Name).ToArray();
        Assert.Equal(steps.Length,names.Distinct().Count());
        Assert.Equal([..names.Select(n=>Strings.TerminalExecuted+": "+n+" · 泵体"),Strings.Undo+": "+names[^1]+" · 泵体",Strings.Redo+": "+names[^1]+" · 泵体"],s.Logged[before..]);
        Assert.Equal(names.Reverse(),s.Session.UndoNames.Take(names.Length));
        if(culture!="en-US")Assert.All(s.Logged,line=>Assert.DoesNotMatch(EnglishWord(),line));
        else Assert.Equal("Create drawing view",names[1]);
    });

    /// <summary>The assistant's step is named as the same step done by hand, whatever was asked for: made, changed, deleted, brought up to date.</summary>
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public Task TheAssistantsStepsAreNamedAsTheUsersOwn(string culture)=>In(culture,async()=>
    {
        await using var s=new Scene();await s.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,10,RigidTransform3d.Identity),"底板"));
        var sheet=DrawingSheetTemplate.Create("图纸");await s.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var byHand=new List<string>();int before=s.Logged.Length;

        // A view and a note made, the view changed and deleted, the drawing brought up to date.
        var view=(await s.Ask("cad_drawing",new(){["action"]="create",["type"]="view",["sheetId"]=sheet.Id.ToString(),
            ["authorJson"]=Author(new{name="俯视图",kind="Top",centerMm=new{x=80,y=60},scale=2}).ToJsonString()}))["id"]!.GetValue<Guid>();
        byHand.Add(TechnicalDrawingCommands.AddView(sheet.Id,view,"俯视图",DrawingViewKind.Top,new(80,60),2).Name);
        await s.Ask("cad_drawing",new(){["action"]="create",["type"]="note",["sheetId"]=sheet.Id.ToString(),
            ["authorJson"]=Author(new{text="去毛刺",positionMm=new{x=25,y=110},widthMm=70}).ToJsonString()});
        byHand.Add(DrawingTemplateCommands.PutNote(sheet.Id,null!).Name);
        await s.Ask("cad_drawing",new(){["action"]="delete",["type"]="view",["sheetId"]=sheet.Id.ToString(),["id"]=view.ToString()});
        byHand.Add(TechnicalDrawingCommands.DeleteView(sheet.Id,view).Name);

        // A hole made in the block, then made wider.
        var block=s.Session.Snapshot.Features[s.Body.Producer!.Value];
        JsonObject Hole(double diameter)=>Author(new{type="hole",input=new{featureId=block.Id.ToString(),revision=block.Result.Revision.ToString()},
            plane=CadDatumJson.Frame(RigidTransform3d.Translate(0,0,10)),position=new{x=10d,y=10d},diameter});
        var made=await s.Ask("cad_model",new(){["action"]="create",["partId"]=block.PartId.ToString(),["name"]="定位孔",["authorJson"]=Hole(5).ToJsonString()});
        var hole=s.Session.Snapshot.Features[new FeatureId(made["id"]!.GetValue<Guid>())];
        byHand.Add(new AddHoleCommand(s.Body.Id,(HoleRecipe)hole.Recipe,"定位孔").Name);
        await s.Ask("cad_model",new(){["action"]="edit",["id"]=hole.Id.ToString(),["revision"]=hole.Result.Revision.ToString(),["authorJson"]=Hole(6).ToJsonString()});
        Assert.Equal(6,((HoleRecipe)s.Session.Snapshot.Features[hole.Id].Recipe).Diameter);
        byHand.Add(new RecomputeCommand(hole.Id,hole.Recipe).Name);

        Assert.Equal(byHand.Select(n=>Strings.TerminalExecuted+": "+n+" · 泵体"),s.Logged[before..]);
        Assert.Equal(byHand.AsEnumerable().Reverse(),s.Session.UndoNames.Take(byHand.Count));
        Assert.All(s.Logged[before..],line=>{Assert.DoesNotContain("Drawing create",line);Assert.DoesNotContain("Model edit",line);});
        if(culture!="en-US")Assert.All(s.Logged,line=>Assert.DoesNotMatch(EnglishWord(),line));
    });

    /// <summary>DRAWING and MODEL typed into the command line are steps of the undo list under the same names.</summary>
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    public Task WhatIsTypedIsUndoneUnderTheSameNames(string culture)=>In(culture,async()=>
    {
        await using var s=new Scene();await s.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,10,RigidTransform3d.Identity),"底板"));
        var sheet=DrawingSheetTemplate.Create("图纸");await s.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await s.Type("DRAWING "+new JsonObject{["action"]="create",["type"]="note",["sheetId"]=sheet.Id.ToString(),
            ["author"]=Author(new{text="去毛刺",positionMm=new{x=25,y=110},widthMm=70})}.ToJsonString());
        Assert.Equal(DrawingTemplateCommands.PutNote(sheet.Id,null!).Name,s.Session.UndoNames[0]);
        var block=s.Session.Snapshot.Features[s.Body.Producer!.Value];
        await s.Type("MODEL "+new JsonObject{["action"]="create",["partId"]=block.PartId.ToString(),["name"]="定位孔",
            ["author"]=Author(new{type="hole",input=new{featureId=block.Id.ToString(),revision=block.Result.Revision.ToString()},
                plane=CadDatumJson.Frame(RigidTransform3d.Translate(0,0,10)),position=new{x=10d,y=10d},diameter=5d})}.ToJsonString());
        var hole=s.Session.Snapshot.Features.Values.Single(f=>f.Recipe is HoleRecipe);
        Assert.Equal(new AddHoleCommand(s.Body.Id,(HoleRecipe)hole.Recipe,"定位孔").Name,s.Session.UndoNames[0]);
        Assert.All(s.Session.UndoNames,name=>Assert.DoesNotMatch(EnglishWord(),name));
        // Undone from the menu, the log names it too.
        await s.Session.UndoAsync();Assert.Equal(Strings.Undo+": "+s.Session.RedoNames[0]+" · 泵体",s.Logged[^1]);
    });
}
