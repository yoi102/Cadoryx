using System.Globalization;

namespace Cadoryx.Rendering;

/// <summary>A move along an axis (mm) or a turn about it (degrees).</summary>
public enum KeyedTransformKind { Move, Turn }

/// <summary>What a key did to a keyed transform: nothing, changed its axis or value, confirmed it or cancelled it.</summary>
public enum KeyedTransformStep { None, Changed, Confirm, Cancel }

/// <summary>
/// The keys of a move or a turn steered from the keyboard (2026-12-04, as Blender's G and R): X, Y or Z chooses the axis, the
/// digits, the point and the minus sign type the amount, Backspace takes the last character back, Enter confirms and Esc
/// cancels. Until an amount is typed the mouse gives it (<see cref="Followed"/>). The axis is one of the gizmo's own.
/// </summary>
public sealed class KeyedTransformInput(KeyedTransformKind kind)
{
    /// <summary>The largest amount taken: a million mm, or a million degrees.</summary>
    public const double Limit=1e6;
    private const int MaximumCharacters=14;

    public KeyedTransformKind Kind {get;}=Enum.IsDefined(kind)?kind:throw new ArgumentOutOfRangeException(nameof(kind));
    /// <summary>0 X, 1 Y, 2 Z; -1 until one is chosen.</summary>
    public int Axis {get;private set;}=-1;
    /// <summary>The amount as typed so far, with a leading minus sign when it is negative; empty when nothing is typed.</summary>
    public string Text {get;private set;}="";
    /// <summary>The amount the mouse gives while nothing is typed.</summary>
    public double Followed {get;private set;}
    /// <summary>The typed amount, or null while nothing that reads as a number is typed.</summary>
    public double? Typed=>double.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)&&double.IsFinite(value)?Math.Clamp(value,-Limit,Limit):null;
    /// <summary>Something is typed (even only a minus sign or a point): the mouse no longer gives the amount.</summary>
    public bool IsTyped=>Text.Length>0;
    /// <summary>The amount in force: the typed one, the mouse's while nothing is typed, 0 while what is typed is not yet a number.</summary>
    public double Value=>IsTyped?Typed??0:Followed;
    /// <summary>An axis is chosen and the amount is not zero: there is something to confirm.</summary>
    public bool CanConfirm=>Axis>=0&&Math.Abs(Value)>1e-12;

    /// <summary>The mouse moved to an amount along the chosen axis. True when that changed the amount in force.</summary>
    public bool Follow(double amount)
    {
        if(!double.IsFinite(amount))return false;
        amount=Math.Clamp(amount,-Limit,Limit);
        if(Axis<0||IsTyped||amount==Followed)return false;
        Followed=amount;return true;
    }

    /// <summary>A key by its virtual key code (letters, the digits of the main row and of the keypad, OEM minus and period).</summary>
    public KeyedTransformStep Key(int virtualKey)
    {
        switch(virtualKey)
        {
            case 0x58 or 0x59 or 0x5A:
                int axis=virtualKey-0x58;
                if(axis==Axis)return KeyedTransformStep.None;
                // The mouse's amount belonged to the other axis; a typed one stays.
                Axis=axis;Followed=0;return KeyedTransformStep.Changed;
            case >=0x30 and <=0x39:return Type((char)('0'+virtualKey-0x30));
            case >=0x60 and <=0x69:return Type((char)('0'+virtualKey-0x60));
            case 0xBE or 0x6E:return Text.Contains('.')?KeyedTransformStep.None:Type('.');
            case 0xBD or 0x6D:
                if(Axis<0)return KeyedTransformStep.None;
                Text=Text.StartsWith('-')?Text[1..]:"-"+Text;return KeyedTransformStep.Changed;
            case 0x08:
                if(Text.Length==0)return KeyedTransformStep.None;
                Text=Text[..^1];return KeyedTransformStep.Changed;
            // Enter, and Space as in Blender.
            case 0x0D or 0x20:return CanConfirm?KeyedTransformStep.Confirm:KeyedTransformStep.Cancel;
            case 0x1B:return KeyedTransformStep.Cancel;
            default:return KeyedTransformStep.None;
        }
    }

    // An amount is typed once an axis is chosen, so that a digit pressed too early is not taken for one.
    private KeyedTransformStep Type(char character)
    {
        if(Axis<0||Text.Length>=MaximumCharacters)return KeyedTransformStep.None;
        Text+=character;return KeyedTransformStep.Changed;
    }
}
