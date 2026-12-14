using System.Collections.Immutable;
using System.Globalization;

namespace Cadoryx.Db;

/// <summary>2026-12-10: what a custom property holds, as the Custom tab of other CAD programs has it.</summary>
public enum CustomPropertyType { Text=0, Number=1, Date=2, YesNo=3 }

/// <summary>
/// 2026-12-10: a value taken from the model instead of typed: the material assigned to the part, its mass, volume or surface area
/// (in the document's units), the part's name or the document's file name. A linked value follows the model.
/// </summary>
public enum CustomPropertyLink { None=0, Material=1, Mass=2, Volume=3, SurfaceArea=4, PartName=5, FileName=6 }

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): one named property of a part, an assembly or the document. A typed
/// value is kept as written in invariant form (numbers with a point, dates yyyy-MM-dd, yes/no as "Yes" or "No"); a linked value
/// keeps no text of its own and is worked out from the model when it is shown. Values for one configuration only are not kept
/// yet: a later list per configuration can sit beside these without changing them.
/// </summary>
public sealed record CustomProperty(string Name,CustomPropertyType Type,string Value,CustomPropertyLink Link=CustomPropertyLink.None)
{
    public const int MaximumNameLength=64,MaximumValueLength=256;
    /// <summary>The names offered when a property is added; any other name may be typed.</summary>
    public static ImmutableArray<string> SuggestedNames {get;}=
        ["Part number","Description","Material","Mass","Revision","Vendor","Finish","Drawn by","Checked by"];
    public const string Yes="Yes",No="No";
    /// <summary>The type a linked value has: mass, volume and area are numbers, the rest text.</summary>
    public static CustomPropertyType TypeOf(CustomPropertyLink link)=>
        link is CustomPropertyLink.Mass or CustomPropertyLink.Volume or CustomPropertyLink.SurfaceArea?CustomPropertyType.Number:CustomPropertyType.Text;
    public static CustomProperty Linked(string name,CustomPropertyLink link)=>new(name,TypeOf(link),"",link);
    public bool IsLinked=>Link!=CustomPropertyLink.None;
    public void Validate()
    {
        if(!IsValidName(Name))
            throw CadMessage.Failure("Db.CustomPropertyNameInvalid","A property name must have 1–64 characters, without quotation marks or line breaks.");
        if(!Enum.IsDefined(Type)||!Enum.IsDefined(Link)||Value is null)
            throw CadMessage.Failure("Db.CustomPropertyValueInvalid","The value of property {0} does not suit its type.",Name);
        if(IsLinked)
        {
            if(Value.Length!=0||Type!=TypeOf(Link))
                throw CadMessage.Failure("Db.CustomPropertyLinkInvalid","Property {0} is linked to the model and keeps no typed value.",Name);
            return;
        }
        if(!IsValidValue(Type,Value))
            throw CadMessage.Failure("Db.CustomPropertyValueInvalid","The value of property {0} does not suit its type.",Name);
    }
    public static bool IsValidName(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=MaximumNameLength&&name.Trim()==name&&
        !name.Any(c=>c=='"'||char.IsControl(c));
    /// <summary>An empty value is allowed for every type: the property is named and filled in later.</summary>
    public static bool IsValidValue(CustomPropertyType type,string value)=>value.Length<=MaximumValueLength&&!value.Any(char.IsControl)&&(value.Length==0||type switch
    {
        CustomPropertyType.Number=>double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number),
        CustomPropertyType.Date=>DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
        CustomPropertyType.YesNo=>value is Yes or No,
        _=>true,
    });
}

/// <summary>
/// 2026-12-10: the custom properties of the document (<see cref="Document"/>) and of its part and assembly definitions, each an
/// ordered list. <see cref="SurfaceAreas"/> keeps the surface area of body geometry the kernel measured for linked areas, by
/// geometry revision, so an area is measured once per shape.
/// </summary>
public sealed record CustomPropertyBook
{
    public const int MaximumProperties=128,MaximumOwners=4096,MaximumAreas=65536;
    public static CustomPropertyBook Empty {get;}=new();
    public ImmutableArray<CustomProperty> Document {get;init;}=[];
    public ImmutableDictionary<DefinitionId,ImmutableArray<CustomProperty>> Definitions {get;init;}=ImmutableDictionary<DefinitionId,ImmutableArray<CustomProperty>>.Empty;
    public ImmutableDictionary<GeometryRevisionId,double> SurfaceAreas {get;init;}=ImmutableDictionary<GeometryRevisionId,double>.Empty;
    public bool IsEmpty=>Document.IsDefaultOrEmpty&&Definitions.Count==0;
    /// <summary>The list of <paramref name="owner"/>, or of the document when it is null.</summary>
    public ImmutableArray<CustomProperty> Of(DefinitionId? owner)=>owner is {} id?Definitions.TryGetValue(id,out var list)?list:[]:Document.IsDefault?[]:Document;
    public CustomPropertyBook With(DefinitionId? owner,ImmutableArray<CustomProperty> properties)
    {
        if(properties.IsDefault)properties=[];
        if(owner is not {} id)return this with{Document=properties};
        return this with{Definitions=properties.IsEmpty?Definitions.Remove(id):Definitions.SetItem(id,properties)};
    }
    public bool UsesLink(CustomPropertyLink link)=>Of(null).Any(p=>p.Link==link)||Definitions.Values.Any(list=>list.Any(p=>p.Link==link));
    public void Validate()
    {
        if(Document.IsDefault||Definitions is null||SurfaceAreas is null)throw CadMessage.Failure("Db.CustomPropertiesMissing","Missing custom properties.");
        if(Definitions.Count>MaximumOwners||SurfaceAreas.Count>MaximumAreas)throw CadMessage.Failure("Db.CustomPropertiesTooMany","Too many custom properties.");
        Check(Document);
        foreach(var (id,list) in Definitions){CadGuard.Id(id);if(list.IsDefaultOrEmpty)throw CadMessage.Failure("Db.CustomPropertiesMissing","Missing custom properties.");Check(list);}
        foreach(var (revision,area) in SurfaceAreas)
        {
            CadGuard.Id(revision);
            if(!double.IsFinite(area)||area<0)throw CadMessage.Failure("Db.InvalidGeometryMetadata","Invalid geometry metadata.");
        }
        static void Check(ImmutableArray<CustomProperty> list)
        {
            if(list.Length>MaximumProperties)throw CadMessage.Failure("Db.CustomPropertiesTooMany","Too many custom properties.");
            foreach(var property in list){if(property is null)throw CadMessage.Failure("Db.CustomPropertiesMissing","Missing custom properties.");property.Validate();}
            if(list.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Length)
                throw CadMessage.Failure("Db.CustomPropertyNameDuplicate","Two properties of one part or document have the same name.");
        }
    }
    /// <summary>Drops the lists of definitions that are gone and areas no body has any longer.</summary>
    public CustomPropertyBook Prune(DocumentSnapshot document)
    {
        var next=this;
        var gone=Definitions.Keys.Where(id=>!document.Definitions.ContainsKey(id)).ToArray();
        if(gone.Length>0)next=next with{Definitions=Definitions.RemoveRange(gone)};
        if(SurfaceAreas.Count>0)
        {
            var revisions=document.Bodies.Values.Select(b=>b.Geometry.Revision).ToHashSet();
            var stale=SurfaceAreas.Keys.Where(r=>!revisions.Contains(r)).ToArray();
            if(stale.Length>0)next=next with{SurfaceAreas=SurfaceAreas.RemoveRange(stale)};
        }
        return ReferenceEquals(next,this)?this:next.IsEmpty&&next.SurfaceAreas.Count==0?Empty:next;
    }
}

/// <summary>2026-12-10: the values of custom properties as they are shown: typed ones as written, linked ones from the model.</summary>
public static class CustomPropertyValues
{
    /// <summary>
    /// The value of <paramref name="property"/> of <paramref name="owner"/> (null: the document, whose model is the root assembly).
    /// A linked value that cannot be known (a part without material, a body not measured) is empty. <paramref name="fileName"/> is
    /// the document's file name without its extension; without one the document's name stands in.
    /// </summary>
    public static string Evaluate(DocumentSnapshot document,DefinitionId? owner,CustomProperty property,string? fileName=null)
    {
        if(!property.IsLinked)return property.Value;
        var definition=owner??document.RootAssemblyId;
        if(!document.Definitions.TryGetValue(definition,out var model))return "";
        var invariant=CultureInfo.InvariantCulture;
        string Number(double value,string unit)=>value.ToString("F"+Math.Clamp(document.Settings.DecimalPlaces,0,12),invariant)+" "+unit;
        var unitName=document.Settings.DisplayUnit switch{LengthUnit.Centimeter=>"cm",LengthUnit.Meter=>"m",LengthUnit.Inch=>"in",_=>"mm"};
        var unit=DocumentSettings.MillimetersPerUnit(document.Settings.DisplayUnit);
        switch(property.Link)
        {
            case CustomPropertyLink.PartName:return owner is null?document.Name:model.Name;
            case CustomPropertyLink.FileName:return string.IsNullOrWhiteSpace(fileName)?document.Name:fileName;
            case CustomPropertyLink.Material:
                return string.Join(", ",Bodies(document,definition).Select(b=>b.MaterialId is {} id&&document.Materials.TryGetValue(id,out var m)?m.Name:null)
                    .OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCulture));
            case CustomPropertyLink.Mass:
            {
                var bodies=Bodies(document,definition).ToArray();
                if(bodies.Length==0||bodies.Any(b=>!Measurable(document,b)||b.MaterialId is not {} id||!document.Materials.ContainsKey(id)))return "";
                return Number(bodies.Sum(b=>b.Geometry.VolumeMm3*document.Materials[b.MaterialId!.Value].DensityKgPerMm3),"kg");
            }
            case CustomPropertyLink.Volume:
            {
                var bodies=Bodies(document,definition).ToArray();
                if(bodies.Length==0||bodies.Any(b=>!Measurable(document,b)))return "";
                return Number(bodies.Sum(b=>b.Geometry.VolumeMm3)/(unit*unit*unit),unitName+"³");
            }
            case CustomPropertyLink.SurfaceArea:
            {
                var bodies=Bodies(document,definition).ToArray();var areas=document.CustomProperties.SurfaceAreas;
                if(bodies.Length==0||bodies.Any(b=>!Measurable(document,b)||!areas.ContainsKey(b.Geometry.Revision)))return "";
                return Number(bodies.Sum(b=>areas[b.Geometry.Revision])/(unit*unit),unitName+"²");
            }
            default:return "";
        }
    }
    /// <summary>The value of the property named <paramref name="name"/> (case ignored) of <paramref name="owner"/>, or null when it has none.</summary>
    public static string? Find(DocumentSnapshot document,DefinitionId? owner,string name,string? fileName=null)=>
        document.CustomProperties.Of(owner).FirstOrDefault(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)) is {} property?
            Evaluate(document,owner,property,fileName):null;
    /// <summary>The names of the properties <paramref name="owners"/> have, each once (case ignored), in the order they first come.</summary>
    public static ImmutableArray<string> NamesOf(DocumentSnapshot document,IEnumerable<DefinitionId> owners)=>
        [..owners.SelectMany(id=>document.CustomProperties.Of(id)).Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase)];
    /// <summary>The bodies of a part, or of every part under an assembly once per instance.</summary>
    public static IEnumerable<CadBody> Bodies(DocumentSnapshot document,DefinitionId definition)
    {
        var stack=new Stack<(DefinitionId Id,int Depth)>();stack.Push((definition,0));
        while(stack.Count>0)
        {
            var (id,depth)=stack.Pop();
            if(depth>128||!document.Definitions.TryGetValue(id,out var current))continue;
            if(current is PartDefinition part){foreach(var body in part.Bodies)if(document.Bodies.TryGetValue(body,out var found))yield return found;}
            // A suppressed instance is out of the model: its mass, volume and area count nowhere.
            else if(current is AssemblyDefinition assembly)foreach(var child in assembly.Children)if(!child.IsSuppressed)stack.Push((child.DefinitionId,depth+1));
        }
    }
    private static bool Measurable(DocumentSnapshot document,CadBody body)=>body.Geometry.Kind==BodyKind.Solid&&
        (body.Producer is not {} producer||!document.Features.TryGetValue(producer,out var feature)||!feature.IsStale);
    /// <summary>The geometry whose surface area a linked area needs and that has not been measured yet.</summary>
    public static IEnumerable<CadBody> UnmeasuredAreas(DocumentSnapshot document)
    {
        var book=document.CustomProperties;
        if(!book.UsesLink(CustomPropertyLink.SurfaceArea))return [];
        var owners=book.Of(null).Any(p=>p.Link==CustomPropertyLink.SurfaceArea)?new[]{document.RootAssemblyId}:[];
        return owners.Concat(book.Definitions.Where(e=>e.Value.Any(p=>p.Link==CustomPropertyLink.SurfaceArea)).Select(e=>e.Key))
            .SelectMany(id=>Bodies(document,id)).Where(b=>Measurable(document,b)&&!book.SurfaceAreas.ContainsKey(b.Geometry.Revision))
            .DistinctBy(b=>b.Geometry.Revision);
    }
}
