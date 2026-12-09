using System.Collections.Immutable;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands;

/// <summary>
/// A value box's link to the parameters (P12 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09): the formula typed in the box of a
/// driving field, when it names a parameter of the document, or null when a value without one was typed there, which takes away a
/// link the field had.
/// </summary>
public sealed record ParameterLink(ParameterTarget Target,string? Formula);

/// <summary>
/// The parameter book with the links of typed formulas: a formula that is one parameter's name binds that parameter to the field; any
/// other formula becomes a parameter of its own, named after the field, that the field is bound to. A field's earlier binding gives
/// way to the new one, or is taken away when a value without a parameter was typed; the field's own parameter, made for a formula
/// typed before, then takes the new formula or goes, unless something else uses it.
/// </summary>
public static class ParameterLinks
{
    public static ParameterBook Apply(DocumentSnapshot snapshot,IEnumerable<ParameterLink> links)
    {
        var parameters=snapshot.Parameters.Parameters.ToList();var bindings=snapshot.Parameters.Bindings.ToList();
        foreach(var link in links)
        {
            string baseName=NameOf(snapshot,link.Target);
            // The field's own parameter, made for a formula typed in it before: it goes with the field's link, or takes the new formula,
            // unless something else uses it.
            var own=bindings.Where(b=>b.Target==link.Target).Select(b=>parameters.FirstOrDefault(p=>p.Id==b.Parameter)).OfType<CadParameter>()
                .FirstOrDefault(p=>IsOwn(p,baseName)&&bindings.Count(b=>b.Parameter==p.Id)==1&&!parameters.Any(q=>q.Id!=p.Id&&Uses(q,p.Name)));
            bindings.RemoveAll(b=>b.Target==link.Target);
            if(link.Formula is not {} typed){if(own is not null)parameters.Remove(own);continue;}
            string formula=typed.Trim();
            var dimension=Dimension(ParameterTargets.Read(snapshot,link.Target));
            var named=parameters.FirstOrDefault(p=>string.Equals(p.Name,formula,StringComparison.OrdinalIgnoreCase));
            if(named is not null&&named.Reference is null&&named.Dimension==dimension)
            {
                if(own is not null&&own.Id!=named.Id)parameters.Remove(own);
                bindings.Add(new(Guid.NewGuid(),named.Id,link.Target));continue;
            }
            // The value of the formula as the field's quantity: a value box reads a number without a unit as millimetres or degrees.
            var value=ParameterExpressions.Evaluate(formula,name=>Value(snapshot,parameters,name));
            string expression=value.HasDimension(dimension)?formula:
                value.HasDimension(ParameterDimension.Scalar)&&dimension==ParameterDimension.Length?$"({formula})*mm":
                value.HasDimension(ParameterDimension.Scalar)&&dimension==ParameterDimension.Angle?$"({formula})*deg":
                throw CadMessage.Failure("Commands.ParameterLinkDimension",$"The formula {formula} is not a quantity of this value.",formula);
            CadParameter parameter;
            if(own is not null&&!Uses(own with{Expression=formula},own.Name))
            {parameter=own with{Dimension=dimension,Expression=expression};parameters[parameters.IndexOf(own)]=parameter;}
            else{parameter=new(Guid.NewGuid(),UniqueName(parameters,baseName),dimension,expression);parameters.Add(parameter);}
            bindings.Add(new(Guid.NewGuid(),parameter.Id,link.Target));
        }
        return new([..parameters],[..bindings]);
    }
    /// <summary>
    /// What drives a field, as it would be typed in its box: the name of the parameter it is bound to, or the formula of its own parameter
    /// (without the unit a number without one was given); null for a field without a binding.
    /// </summary>
    public static string? DrivenBy(DocumentSnapshot snapshot,ParameterTarget target)
    {
        var book=snapshot.Parameters;
        if(book.Bindings.FirstOrDefault(b=>b.Target==target) is not {} binding||book.Parameters.FirstOrDefault(p=>p.Id==binding.Parameter) is not {} parameter)return null;
        if(!IsOwn(parameter,NameOf(snapshot,target)))return parameter.Name;
        var expression=parameter.Expression;
        foreach(string unit in (ReadOnlySpan<string>)[")*mm",")*deg"])
            if(expression.StartsWith('(')&&expression.EndsWith(unit,StringComparison.Ordinal))return expression[1..^unit.Length];
        return expression;
    }
    /// <summary>Whether <paramref name="parameter"/> is one this class made for the field whose parameters are named <paramref name="baseName"/>.</summary>
    private static bool IsOwn(CadParameter parameter,string baseName)=>parameter.Reference is null&&
        (string.Equals(parameter.Name,baseName,StringComparison.OrdinalIgnoreCase)||
         parameter.Name.Length>baseName.Length+1&&parameter.Name.StartsWith(baseName+"_",StringComparison.OrdinalIgnoreCase)&&int.TryParse(parameter.Name.AsSpan(baseName.Length+1),out _));
    private static bool Uses(CadParameter parameter,string name)=>ParameterExpressions.Dependencies(parameter.Expression).Contains(name,StringComparer.OrdinalIgnoreCase);
    private static ParameterDimension Dimension(ParameterQuantity quantity)=>
        quantity.HasDimension(ParameterDimension.Angle)?ParameterDimension.Angle:quantity.HasDimension(ParameterDimension.Length)?ParameterDimension.Length:ParameterDimension.Scalar;
    private static ParameterQuantity Value(DocumentSnapshot snapshot,List<CadParameter> parameters,string name)
    {
        var parameter=parameters.FirstOrDefault(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase))??
            throw CadMessage.Failure("Db.UnknownParameter",$"Unknown parameter: {name}.",name);
        var values=ParameterGraph.Evaluate(snapshot);
        return values.TryGetValue(parameter.Id,out var value)?value:throw CadMessage.Failure("Db.UnknownParameter",$"Unknown parameter: {name}.",name);
    }
    /// <summary>The name of a field's own parameter: its owner's name and the field, in the letters a parameter name may have.</summary>
    private static string NameOf(DocumentSnapshot snapshot,ParameterTarget target)
    {
        string owner=target.Kind switch
        {
            ParameterTargetKind.Feature when snapshot.Features.TryGetValue(new(target.Owner),out var feature)=>feature.Name,
            ParameterTargetKind.SketchConstraint when snapshot.Sketches.TryGetValue(new(target.Owner),out var sketch)=>
                sketch.Name+"_D"+(sketch.Constraints.Select((c,i)=>(c,i)).FirstOrDefault(v=>v.c.Id.Value==target.Constraint).i+1),
            _=>"value"
        };
        var name=new StringBuilder();
        foreach(char c in owner+(target.Kind==ParameterTargetKind.SketchConstraint?"":"_"+target.Property))
            if(char.IsAsciiLetterOrDigit(c)||c=='_')name.Append(c);
        if(name.Length==0||!char.IsAsciiLetter(name[0])&&name[0]!='_')name.Insert(0,"p_");
        return name.Length>48?name.ToString(0,48):name.ToString();
    }
    private static string UniqueName(List<CadParameter> parameters,string name)
    {
        string candidate=name;
        for(int n=2;parameters.Any(p=>string.Equals(p.Name,candidate,StringComparison.OrdinalIgnoreCase));n++)candidate=name+"_"+n;
        return candidate;
    }
}

/// <summary>
/// A command whose result has the links of typed formulas: <paramref name="inner"/> first, then the parameter book with
/// <paramref name="links"/> (worked out from the document before and after it, since a new feature has its identity only then) and
/// the fields recomputed from it, all in one step of the history.
/// </summary>
public sealed class LinkParametersCommand(ICadDocumentCommand inner,Func<DocumentSnapshot,DocumentSnapshot,IReadOnlyList<ParameterLink>> links):ICadDocumentCommand
{
    public string Name=>inner.Name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var first=await inner.PrepareAsync(context,token).ConfigureAwait(false);
        try
        {
            var chosen=links(context.Snapshot,first.Snapshot);
            if(chosen.Count==0)return first;
            var book=ParameterLinks.Apply(first.Snapshot,chosen);
            var linked=first.Snapshot with{Parameters=book,Configurations=SetParametersCommand.WithoutRemovedParameters(first.Snapshot.Configurations,book)};
            var second=await ParameterRecompute.PrepareAsync(context with{Snapshot=first.Snapshot},linked,token,true).ConfigureAwait(false);
            return PreparedDocumentEdit.Combine(second.Snapshot,[first,second]);
        }
        catch{first.Dispose();throw;}
    }
}
