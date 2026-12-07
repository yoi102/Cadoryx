using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>
/// The red-line marks of a document's review (2026-12-04, after ODA Viewer's markups): rectangles, circles, clouds, free hand
/// lines and notes on one sheet that faces the view the first mark was made in. They belong to the session, not to the
/// document: they are not saved with it and change nothing in it; <see cref="Save"/> and <see cref="Load"/> keep them in a file
/// of their own.
/// </summary>
public sealed partial class ViewMarkupViewModel : ObservableObject
{
    /// <summary>The marks and the camera of their view, or null before the first tool was started.</summary>
    public ViewMarkupSheet? Sheet {get;private set;}
    /// <summary>The tool the left button draws with in the 3D view, or null.</summary>
    public ViewMarkupKind? Tool {get;private set;}
    public bool HasMarks=>Sheet is {Shapes.Length:>0};
    public int Count=>Sheet?.Shapes.Length??0;
    /// <summary>The sheet or the tool changed: the views show the marks and give the left button the tool.</summary>
    public event EventHandler? Changed;
    /// <summary>A tool was asked for and there is no sheet yet: the view used last gives its camera to <see cref="Begin"/>.</summary>
    public event EventHandler<ViewMarkupKind>? ToolRequested;
    /// <summary>The views are to show the sheet from where it was made (after loading marks, or on request).</summary>
    public event EventHandler? SheetViewRequested;

    private void Raise()
    {
        OnPropertyChanged(nameof(Sheet));OnPropertyChanged(nameof(Tool));OnPropertyChanged(nameof(HasMarks));OnPropertyChanged(nameof(Count));
        Changed?.Invoke(this,EventArgs.Empty);
    }

    /// <summary>
    /// Starts a tool. With marks on the sheet it draws on that sheet; otherwise a view is asked for its camera and the sheet
    /// faces that view (<see cref="Begin"/>). The same tool again ends it. Returns false when no view answered.
    /// </summary>
    public bool StartTool(ViewMarkupKind kind)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        if(Tool==kind){EndTool();return true;}
        if(HasMarks){Tool=kind;Raise();return true;}
        ToolRequested?.Invoke(this,kind);
        return Tool==kind;
    }

    /// <summary>A view's answer to <see cref="ToolRequested"/>: an empty sheet facing its camera, with the tool on.</summary>
    public void Begin(ViewMarkupKind kind,CadCamera camera)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        if(HasMarks){Tool=kind;Raise();return;}
        var sheet=new ViewMarkupSheet(camera,[]);sheet.Validate();
        Sheet=sheet;Tool=kind;Raise();
    }

    public void EndTool(){if(Tool is null)return;Tool=null;Raise();}

    /// <summary>Adds a mark drawn in a view to the sheet.</summary>
    public void Add(ViewMarkupShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);shape.Validate();
        if(Sheet is not {} sheet)throw new InvalidOperationException("A mark needs a sheet; start a markup tool first.");
        if(sheet.Shapes.Length>=ViewMarkupSheet.MaximumShapes)throw new CadValidationException("MarkupTooMany");
        Sheet=sheet with{Shapes=sheet.Shapes.Add(shape)};Raise();
    }

    /// <summary>Adds a note at a point of the sheet; text that is empty adds nothing.</summary>
    public bool AddText(Point2d at,string? text)
    {
        text=text?.Trim();
        if(string.IsNullOrEmpty(text))return false;
        if(text.Length>ViewMarkupShape.MaximumTextLength)text=text[..ViewMarkupShape.MaximumTextLength];
        // One line: a note is short, and the view draws one line.
        text=text.ReplaceLineEndings(" ");
        Add(new(ViewMarkupKind.Text,[at],text));return true;
    }

    /// <summary>Takes the mark made last off the sheet.</summary>
    public bool RemoveLast()
    {
        if(Sheet is not {Shapes.Length:>0} sheet)return false;
        Sheet=sheet with{Shapes=sheet.Shapes.RemoveAt(sheet.Shapes.Length-1)};Raise();return true;
    }

    /// <summary>Removes every mark and the sheet, and ends the tool.</summary>
    public bool Clear()
    {
        if(Sheet is null&&Tool is null)return false;
        Sheet=null;Tool=null;Raise();return true;
    }

    /// <summary>Asks the views to show the sheet from where it was made.</summary>
    public void ShowSheetView(){if(Sheet is not null)SheetViewRequested?.Invoke(this,EventArgs.Empty);}

    public const string FileFormat="cadoryx-markup";
    public const int FileVersion=1;

    /// <summary>The marks as a file's text: the camera of their view and each mark in the sheet's coordinates (mm).</summary>
    public string Save()
    {
        if(Sheet is not {} sheet)throw new CadValidationException("MarkupNothingToSave");
        // Each coordinate through JsonNode's conversion from double (as the points below), not JsonArray.Add<double>, which needs reflection.
        static JsonArray Vector(Vector3d v)=>new(v.X,v.Y,v.Z);
        var camera=sheet.Camera;
        var root=new JsonObject
        {
            ["format"]=FileFormat,["version"]=FileVersion,
            ["camera"]=new JsonObject
            {
                ["eye"]=Vector(camera.Eye),["target"]=Vector(camera.Target),["up"]=Vector(camera.Up),["aspect"]=camera.Aspect,["scale"]=camera.Scale,
                ["fieldOfViewY"]=camera.FieldOfViewY,["near"]=camera.NearPlane,["far"]=camera.FarPlane,["perspective"]=camera.Perspective
            },
            ["marks"]=new JsonArray([..sheet.Shapes.Select(shape=>(JsonNode)new JsonObject
            {
                ["kind"]=shape.Kind.ToString(),["text"]=shape.Text,
                ["points"]=new JsonArray([..shape.Points.Select(p=>(JsonNode)new JsonArray(p.X,p.Y))])
            })])
        };
        return root.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    }

    /// <summary>
    /// Replaces the marks by those of a file's text and asks the views to show them from where they were made. Text that is
    /// not a markup file of a known version, or holds an invalid mark, changes nothing and is refused with a message.
    /// </summary>
    public void Load(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ViewMarkupSheet sheet;
        try
        {
            if(JsonNode.Parse(text) is not JsonObject root||(string?)root["format"]!=FileFormat)throw new CadValidationException("MarkupNotAFile");
            if((int?)root["version"]!=FileVersion)throw new CadValidationException("MarkupUnknownVersion");
            static double Number(JsonNode? node)=>node is JsonValue value&&value.TryGetValue<double>(out var number)?number:throw new CadValidationException("MarkupInvalid");
            static string Word(JsonNode? node)=>node is JsonValue value&&value.TryGetValue<string>(out var word)?word:throw new CadValidationException("MarkupInvalid");
            static Vector3d Vector(JsonNode? node)=>node is JsonArray{Count:3} a?new(Number(a[0]),Number(a[1]),Number(a[2])):throw new CadValidationException("MarkupInvalid");
            if(root["camera"] is not JsonObject c||root["marks"] is not JsonArray marks)throw new CadValidationException("MarkupInvalid");
            bool perspective=c["perspective"] is JsonValue flag&&flag.TryGetValue<bool>(out var on)?on:throw new CadValidationException("MarkupInvalid");
            var camera=new CadCamera(Vector(c["eye"]),Vector(c["target"]),Vector(c["up"]),Number(c["aspect"]),Number(c["scale"]),
                Number(c["fieldOfViewY"]),Number(c["near"]),Number(c["far"]),perspective,true);
            var shapes=ImmutableArray.CreateBuilder<ViewMarkupShape>();
            foreach(var mark in marks)
            {
                if(mark is not JsonObject m||!Enum.TryParse<ViewMarkupKind>(Word(m["kind"]),out var kind)||!Enum.IsDefined(kind)||m["points"] is not JsonArray points)
                    throw new CadValidationException("MarkupInvalid");
                shapes.Add(new(kind,[..points.Select(p=>p is JsonArray{Count:2} xy?new Point2d(Number(xy[0]),Number(xy[1])):throw new CadValidationException("MarkupInvalid"))],
                    m["text"] is null?"":Word(m["text"])));
            }
            sheet=new(camera,shapes.ToImmutable());sheet.Validate();
        }
        catch(JsonException){throw new CadValidationException("MarkupNotAFile");}
        // A value of another type than expected (a word where a number belongs).
        catch(Exception error) when(error is InvalidOperationException or FormatException){throw new CadValidationException("MarkupInvalid");}
        Sheet=sheet;Tool=null;Raise();SheetViewRequested?.Invoke(this,EventArgs.Empty);
    }
}
