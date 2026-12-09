using System.Globalization;
using System.Text;
using Cadoryx.Db;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>What a typed value is: a plain number, a length (mm) or an angle (degrees); <see cref="Auto"/> takes what it is given.</summary>
public enum NumberQuantity { Auto, Plain, Length, Angle }

/// <summary>
/// Values typed as formulas (2026-12-08, from the comparison with other CAD: a value box takes "=", arithmetic, units and parameters).
/// A leading "=" may be typed or not; + − × ÷ and parentheses; the units mm, cm, m, in, ft, deg (or °) and rad after a number;
/// pi and abs, sqrt, sin, cos, tan, min, max as in the parameters; and the names of the active document's parameters, with the values
/// they have now. The box keeps the number that comes out; the box of a driving value with a <see cref="ParameterLinkSlot"/> also keeps
/// the formula when it names a parameter, as a link (P12, 2026-12-09). Lengths come out in millimetres and angles in degrees, the units of every value box.
/// </summary>
public static class NumberExpression
{
    /// <summary>The value of a parameter of the active document by its name, or null when it has none of that name.</summary>
    public static Func<string,ParameterQuantity?>? Parameters {get;set;}

    private const int MaximumLength=256;

    /// <summary>The text with full-width characters, typographic operators and the degree sign turned into what the parser reads.</summary>
    private static string Normalize(string text)
    {
        var t=text.Normalize(NormalizationForm.FormKC).Trim();
        if(t.StartsWith('='))t=t[1..].TrimStart();
        return t.Replace("°","deg",StringComparison.Ordinal).Replace('×','*').Replace('÷','/').Replace('−','-');
    }

    /// <summary>True for a plain number of the current or the invariant culture (what a value box reads by itself).</summary>
    public static bool IsPlainNumber(string text)=>
        double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out _)||double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out _);

    /// <summary>True when the text is more than a plain number: a formula, a unit, a parameter or a leading "=".</summary>
    public static bool IsExpression(string text)=>!string.IsNullOrWhiteSpace(text)&&!IsPlainNumber(text.Trim());

    /// <summary>The value of <paramref name="text"/> as <paramref name="quantity"/>, or false and why not, in the interface language.</summary>
    public static bool TryEvaluate(string text,NumberQuantity quantity,out double value,out string error)
    {
        value=0;error="";
        if(string.IsNullOrWhiteSpace(text)||text.Length>MaximumLength){error=string.Format(Strings.NumberExpressionInvalidFormat,text);return false;}
        string normalized=Normalize(text);
        ParameterQuantity result;
        try
        {
            result=ParameterExpressions.Evaluate(normalized,name=>Parameters?.Invoke(name)??
                throw CadMessage.Failure("Db.UnknownParameter",$"Unknown parameter: {name}.",name));
        }
        // A refusal with a message of its own (an unknown parameter) says it; the parser's own refusals are in English, so they
        // become "not a number or a formula".
        catch(CadValidationException ex)when(ex.Data[CadMessage.DataKey] is CadMessage){error=CadMessageText.Of(ex);return false;}
        catch(CadValidationException){error=string.Format(Strings.NumberExpressionInvalidFormat,text.Trim());return false;}
        bool scalar=result.HasDimension(ParameterDimension.Scalar),length=result.HasDimension(ParameterDimension.Length),angle=result.HasDimension(ParameterDimension.Angle);
        switch(quantity)
        {
            case NumberQuantity.Plain when scalar:value=result.Value;break;
            case NumberQuantity.Plain:error=string.Format(Strings.NumberExpressionNotPlainFormat,text.Trim());return false;
            case NumberQuantity.Length when scalar||length:value=result.Value;break;
            case NumberQuantity.Length:error=string.Format(Strings.NumberExpressionNotLengthFormat,text.Trim());return false;
            case NumberQuantity.Angle when scalar:value=result.Value;break;
            case NumberQuantity.Angle when angle:value=result.Value*180/Math.PI;break;
            case NumberQuantity.Angle:error=string.Format(Strings.NumberExpressionNotAngleFormat,text.Trim());return false;
            case NumberQuantity.Auto when scalar||length:value=result.Value;break;
            case NumberQuantity.Auto when angle:value=result.Value*180/Math.PI;break;
            default:error=string.Format(Strings.NumberExpressionNoUnitFormat,text.Trim());return false;
        }
        if(!double.IsFinite(value)){error=string.Format(Strings.NumberExpressionInvalidFormat,text.Trim());return false;}
        return true;
    }

    /// <summary>
    /// The formula as a parameter expression when it names a parameter of the active document (P12, 2026-12-09: a box of a driving
    /// value then stays linked to it); null for a number or a formula without parameters.
    /// </summary>
    public static string? LinkedFormula(string text)
    {
        if(Parameters is not {} lookup||string.IsNullOrWhiteSpace(text)||text.Length>MaximumLength)return null;
        string normalized=Normalize(text);
        try{return ParameterExpressions.Dependencies(normalized).Any(name=>lookup(name) is not null)?normalized:null;}
        catch(CadValidationException){return null;}
    }

    /// <summary>The parameters of a document by name, with the values they have now; null for a name it does not have.</summary>
    public static ParameterQuantity? Lookup(DocumentSnapshot snapshot,string name)
    {
        var book=snapshot.Parameters;
        if(book is null||book.Parameters.IsDefaultOrEmpty)return null;
        var parameter=book.Parameters.FirstOrDefault(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase));
        if(parameter is null)return null;
        try{return ParameterGraph.Evaluate(snapshot).TryGetValue(parameter.Id,out var value)?value:null;}
        catch(CadValidationException){return null;}
    }
}
