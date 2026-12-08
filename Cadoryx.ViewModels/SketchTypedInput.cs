using System.Globalization;
using Cadoryx.Db.Features;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>One value that can be typed while drawing: its name and what it is.</summary>
public sealed record SketchTypedField(string Name,NumberQuantity Quantity)
{
    public string Label=>Name switch
    {
        "Length"=>Strings.SketchTypedLength,"Angle"=>Strings.SketchTypedAngle,"Radius"=>Strings.SketchTypedRadius,"Width"=>Strings.SketchTypedWidth,
        "Height"=>Strings.SketchTypedHeight,"Distance"=>Strings.SketchTypedDistance,"Factor"=>Strings.SketchTypedFactor,_=>Name
    };
    public string Unit=>Quantity switch{NumberQuantity.Length=>" mm",NumberQuantity.Angle=>"°",_=>""};
}

/// <summary>
/// The values typed while drawing in the sketcher (2026-12-08; other sketchers show a line's length and angle, a circle's radius and a
/// rectangle's sides at the pointer and take them typed). Once a gesture has its first click, typing gives its values: a line's length and
/// angle, a circle's radius, a rectangle's width and height, a move's distance and angle, a turn's angle and a scale's factor. Tab goes to
/// the next value, Backspace takes a character back, Esc clears what is typed and Enter places the gesture's next point as typed. A value
/// not typed follows the pointer. Each value may be a formula with units and parameters (<see cref="NumberExpression"/>).
/// </summary>
public sealed class SketchTypedInput
{
    public const int MaximumCharacters=64;
    private readonly string[] texts;

    private SketchTypedInput(string tool,IReadOnlyList<SketchTypedField> fields){Tool=tool;Fields=fields;texts=fields.Select(_=>"").ToArray();}

    public string Tool {get;}
    public IReadOnlyList<SketchTypedField> Fields {get;}
    /// <summary>The value being typed.</summary>
    public int Active {get;private set;}

    /// <summary>The values a gesture of <paramref name="tool"/> takes after <paramref name="clicks"/> clicks; empty when none.</summary>
    public static IReadOnlyList<SketchTypedField> FieldsFor(string tool,int clicks)=>(tool,clicks) switch
    {
        ("Line",1)=>[new("Length",NumberQuantity.Length),new("Angle",NumberQuantity.Angle)],
        ("Circle",1)=>[new("Radius",NumberQuantity.Length)],
        ("Rectangle",1)=>[new("Width",NumberQuantity.Length),new("Height",NumberQuantity.Length)],
        ("MoveEntities",1)=>[new("Distance",NumberQuantity.Length),new("Angle",NumberQuantity.Angle)],
        ("RotateEntities",2)=>[new("Angle",NumberQuantity.Angle)],
        ("ScaleEntities",2)=>[new("Factor",NumberQuantity.Plain)],
        _=>[]
    };
    /// <summary>The typed input of a gesture, or null for one that takes no typed values.</summary>
    public static SketchTypedInput? For(string tool,int clicks)=>FieldsFor(tool,clicks) is {Count:>0} fields?new(tool,fields):null;

    public string TextOf(int index)=>texts[index];
    /// <summary>Something is typed in any value.</summary>
    public bool IsTyped=>texts.Any(t=>t.Length>0);
    /// <summary>The typed value, or null while it is empty or not (yet) a value.</summary>
    public double? ValueOf(int index)=>texts[index].Length>0&&NumberExpression.TryEvaluate(texts[index],Fields[index].Quantity,out var value,out _)?value:null;
    /// <summary>Why the first value that is typed is not a value, or null when every typed one is.</summary>
    public string? Error
    {
        get
        {
            for(int i=0;i<texts.Length;i++)
                if(texts[i].Length>0&&!NumberExpression.TryEvaluate(texts[i],Fields[i].Quantity,out _,out var error))return error;
            return null;
        }
    }

    /// <summary>Adds typed characters to the value being typed; false for text that cannot be part of a value (a control key).</summary>
    public bool Type(string text)
    {
        if(string.IsNullOrEmpty(text)||text.Any(char.IsControl))return false;
        if(texts[Active].Length+text.Length>MaximumCharacters)return true;
        texts[Active]+=text;return true;
    }
    /// <summary>Takes the last typed character back; false when the value is empty.</summary>
    public bool Backspace()
    {
        if(texts[Active].Length==0)return false;
        texts[Active]=texts[Active][..^1];return true;
    }
    /// <summary>Goes to the next value (Tab); false when there is only one.</summary>
    public bool Next(){if(Fields.Count<2)return false;Active=(Active+1)%Fields.Count;return true;}
    /// <summary>Clears every typed value (Esc); false when nothing was typed.</summary>
    public bool Clear(){if(!IsTyped)return false;Array.Fill(texts,"");Active=0;return true;}

    private static Point2d Along(Point2d from,double angle,double length)=>new(from.X+length*Math.Cos(angle),from.Y+length*Math.Sin(angle));
    /// <summary>The direction from <paramref name="from"/> to the pointer in radians, kept on the nearest axis within 3° as a drawn line is.</summary>
    private static double Direction(Point2d from,Point2d pointer)
    {
        double dx=pointer.X-from.X,dy=pointer.Y-from.Y;if(double.Hypot(dx,dy)<1e-12)return 0;
        double angle=Math.Atan2(dy,dx),quarter=Math.Round(angle/(Math.PI/2))*(Math.PI/2);
        return Math.Abs(angle-quarter)<=3*Math.PI/180?quarter:angle;
    }

    /// <summary>
    /// Where the gesture's next point goes: given by the typed values, and by the pointer for those not typed. <paramref name="clicks"/> are
    /// the gesture's clicks so far, <paramref name="pointer"/> where the pointer is in the sketch.
    /// </summary>
    public Point2d Target(IReadOnlyList<Point2d> clicks,Point2d pointer)
    {
        var first=clicks[0];
        switch(Tool)
        {
            case "Line" or "MoveEntities":
            {
                double angle=ValueOf(1) is {} degrees?degrees*Math.PI/180:Direction(first,pointer);
                double length=ValueOf(0)??double.Hypot(pointer.X-first.X,pointer.Y-first.Y);
                return Along(first,angle,length);
            }
            case "Circle":
            {
                double radius=ValueOf(0) is {} r?Math.Abs(r):double.Hypot(pointer.X-first.X,pointer.Y-first.Y);
                return Along(first,Direction(first,pointer),radius);
            }
            case "Rectangle":
            {
                double sx=pointer.X>=first.X?1:-1,sy=pointer.Y>=first.Y?1:-1;
                double width=ValueOf(0) is {} w?sx*Math.Abs(w):pointer.X-first.X,height=ValueOf(1) is {} h?sy*Math.Abs(h):pointer.Y-first.Y;
                return new(first.X+width,first.Y+height);
            }
            case "RotateEntities" when ValueOf(0) is {} degrees:
            {
                var reference=clicks[1];double a=degrees*Math.PI/180,x=reference.X-first.X,y=reference.Y-first.Y;
                return new(first.X+x*Math.Cos(a)-y*Math.Sin(a),first.Y+x*Math.Sin(a)+y*Math.Cos(a));
            }
            case "ScaleEntities" when ValueOf(0) is {} factor:
            {
                var reference=clicks[1];return new(first.X+(reference.X-first.X)*factor,first.Y+(reference.Y-first.Y)*factor);
            }
            default:return pointer;
        }
    }

    /// <summary>The value of each field as it is now: typed, or what the pointer gives.</summary>
    public double Current(int index,IReadOnlyList<Point2d> clicks,Point2d pointer)
    {
        if(ValueOf(index) is {} typed)return typed;
        var first=clicks[0];var target=Target(clicks,pointer);
        double dx=target.X-first.X,dy=target.Y-first.Y;
        return (Tool,Fields[index].Name) switch
        {
            (_,"Length" or "Distance" or "Radius")=>double.Hypot(dx,dy),
            ("Line" or "MoveEntities","Angle")=>Math.Atan2(dy,dx)*180/Math.PI,
            (_,"Width")=>Math.Abs(dx),(_,"Height")=>Math.Abs(dy),
            ("RotateEntities","Angle")=>Turn(first,clicks[1],pointer),
            ("ScaleEntities","Factor")=>Scale(first,clicks[1],pointer),
            _=>0
        };
    }
    private static double Turn(Point2d center,Point2d from,Point2d to)
    {
        double ax=from.X-center.X,ay=from.Y-center.Y,bx=to.X-center.X,by=to.Y-center.Y;
        return Math.Atan2(ax*by-ay*bx,ax*bx+ay*by)*180/Math.PI;
    }
    private static double Scale(Point2d center,Point2d from,Point2d to)
    {
        double reference=double.Hypot(from.X-center.X,from.Y-center.Y);
        return reference<1e-12?1:double.Hypot(to.X-center.X,to.Y-center.Y)/reference;
    }

    /// <summary>
    /// What the pointer shows: each value with its name and unit, the typed ones as typed and the one being typed in brackets
    /// (for example "[Length 25|]   Angle 30°").
    /// </summary>
    public string Describe(IReadOnlyList<Point2d> clicks,Point2d pointer)=>string.Join("   ",Fields.Select((field,i)=>
    {
        string value=texts[i].Length>0?texts[i]:Current(i,clicks,pointer).ToString("0.###",CultureInfo.CurrentCulture)+field.Unit;
        return i==Active?$"[{field.Label} {value}|]":$"{field.Label} {value}";
    }));
}
