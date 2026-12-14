using System.Collections.Immutable;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Db;

/// <summary>One parameter value of a configuration: the expression the named parameter takes (for example "30 mm").</summary>
public sealed record ConfigurationValue(Guid Parameter,string Expression);

/// <summary>
/// A named configuration (one row of the part family table): parameter expressions plus, optionally, the suppression it sets.
/// 2026-12-14: a list that was never captured (<c>default</c>) leaves the suppression as it is when the configuration is activated; a captured
/// list, also an empty one, is the whole state: what it names is suppressed and everything else is restored. Until then an empty list meant
/// "leave it" or "restore everything" depending on whether another row of the table had a list. Features and instances are captured
/// together, by "New configuration" and "Capture suppression"; a component's suppression is <see cref="ComponentSlot.IsSuppressed"/>, not its visibility.
/// </summary>
public sealed record ParameterConfiguration(Guid Id,string Name,ImmutableArray<ConfigurationValue> Values,
    ImmutableArray<FeatureId> SuppressedFeatures=default,ImmutableArray<ComponentSlotId> SuppressedSlots=default)
{
    public ImmutableArray<FeatureId> EffectiveSuppressedFeatures=>SuppressedFeatures.IsDefault?[]:SuppressedFeatures;
    public ImmutableArray<ComponentSlotId> EffectiveSuppressedSlots=>SuppressedSlots.IsDefault?[]:SuppressedSlots;
    /// <summary>Whether activating the configuration sets which features are suppressed (its list was captured, even if empty).</summary>
    public bool SetsFeatureSuppression=>!SuppressedFeatures.IsDefault;
    /// <summary>Whether activating the configuration sets which instances are suppressed (its list was captured, even if empty).</summary>
    public bool SetsSlotSuppression=>!SuppressedSlots.IsDefault;
    public bool HasSuppressionOverrides=>SetsFeatureSuppression||SetsSlotSuppression;
    public bool SameAs(ParameterConfiguration other)=>Id==other.Id&&Name==other.Name&&Values.SequenceEqual(other.Values)&&
        SetsFeatureSuppression==other.SetsFeatureSuppression&&SetsSlotSuppression==other.SetsSlotSuppression&&
        EffectiveSuppressedFeatures.SequenceEqual(other.EffectiveSuppressedFeatures)&&
        EffectiveSuppressedSlots.SequenceEqual(other.EffectiveSuppressedSlots);
}

/// <summary>
/// Part family / design table. Each configuration overrides some document parameters; activating one writes its expressions into
/// the parameter book and recomputes the model. <see cref="Active"/> records which configuration the parameters were last set from.
/// </summary>
public sealed record ConfigurationBook(ImmutableArray<ParameterConfiguration> Configurations,Guid? Active=null)
{
    public const int MaxConfigurations=256;
    public static ConfigurationBook Empty {get;}=new([]);
    public bool IsEmpty=>Configurations.IsDefaultOrEmpty;

    /// <summary>Structure only: unique ids and names, known parameters, non-empty expressions and a valid active row.</summary>
    public void Validate(ParameterBook parameters)
    {
        if(Configurations.IsDefault||Configurations.Length>MaxConfigurations)throw CadMessage.Failure("Db.InvalidConfigurationTable","Invalid configuration table.");
        var known=parameters.Parameters.Select(p=>p.Id).ToHashSet();
        if(Configurations.Select(c=>c?.Id).Distinct().Count()!=Configurations.Length)throw CadMessage.Failure("Db.ConfigurationIdsUnique","Configuration ids must be unique.");
        if(Configurations.Select(c=>c?.Name?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Configurations.Length)
            throw CadMessage.Failure("Db.ConfigurationNamesUnique","Configuration names must be unique.");
        foreach(var configuration in Configurations)
        {
            if(configuration is null||configuration.Id==Guid.Empty||configuration.Values.IsDefault)throw CadMessage.Failure("Db.InvalidConfiguration","Invalid configuration.");
            CadGuard.Name(configuration.Name);
            if(configuration.Values.Select(v=>v?.Parameter).Distinct().Count()!=configuration.Values.Length)
                throw CadMessage.Failure("Db.ConfigurationSetsParameterTwice",$"Configuration {configuration.Name} sets a parameter twice.",configuration.Name);
            foreach(var value in configuration.Values)
            {
                if(value is null||!known.Contains(value.Parameter))throw CadMessage.Failure("Db.ConfigurationRefersMissingParameter",$"Configuration {configuration.Name} refers to a missing parameter.",configuration.Name);
                if(string.IsNullOrWhiteSpace(value.Expression)||value.Expression.Length>1024)throw CadMessage.Failure("Db.ConfigurationEmptyExpression",$"Configuration {configuration.Name} has an empty expression.",configuration.Name);
            }
        }
        if(Active is {} active&&Configurations.All(c=>c.Id!=active))throw CadMessage.Failure("Db.ActiveConfigurationMissing","The active configuration is missing.");
    }

    /// <summary>The parameter book with the configuration's expressions applied (other parameters keep theirs).</summary>
    public static ParameterBook Apply(ParameterBook parameters,ParameterConfiguration configuration)
    {
        var values=configuration.Values.ToDictionary(v=>v.Parameter,v=>v.Expression.Trim());
        return parameters with{Parameters=[..parameters.Parameters.Select(p=>values.TryGetValue(p.Id,out var expression)?p with{Expression=expression}:p)]};
    }

    /// <summary>A configuration that captures every current parameter expression.</summary>
    public static ParameterConfiguration Capture(ParameterBook parameters,string name)=>
        new(Guid.NewGuid(),name.Trim(),[..parameters.Parameters.Select(p=>new ConfigurationValue(p.Id,p.Expression))]);

    /// <summary>
    /// The suppression of <paramref name="document"/> as a configuration captures it: the suppressed features and the suppressed instances.
    /// A hidden instance is only hidden (2026-12-14: hidden ones were captured as suppressed).
    /// </summary>
    public static (ImmutableArray<FeatureId> Features,ImmutableArray<ComponentSlotId> Slots) CaptureSuppression(DocumentSnapshot document)=>
        ([..document.Features.Values.Where(f=>f.IsSuppressed).Select(f=>f.Id).OrderBy(id=>id.Value)],
         [..document.Definitions.Values.OfType<AssemblyDefinition>().SelectMany(a=>a.Children).Where(s=>s.IsSuppressed).Select(s=>s.Id).Distinct().OrderBy(id=>id.Value)]);
}

/// <summary>One BOM line of one configuration: a part with its quantity, unit volume and mass (null when unknown).</summary>
public sealed record ConfigurationBomRow(string Configuration,string Part,int Quantity,double? UnitVolumeMm3,double? UnitMassKg,double? TotalMassKg);

/// <summary>Bill of materials per configuration of a part family, with the parameter values that define each configuration.</summary>
public sealed record ConfigurationBom(ImmutableArray<string> Parameters,ImmutableArray<(string Configuration,ImmutableArray<string> Values)> Settings,ImmutableArray<ConfigurationBomRow> Rows)
{
    /// <summary>Builds the BOM from each configuration's recomputed document (in table order).</summary>
    public static ConfigurationBom Create(ConfigurationBook book,IReadOnlyList<DocumentSnapshot> recomputed,CancellationToken token=default)
    {
        if(recomputed.Count!=book.Configurations.Length)throw CadMessage.Failure("Db.ConfigurationNeedsRecomputedDocument","Each configuration needs its recomputed document.");
        var parameters=recomputed.Count==0?ImmutableArray<CadParameter>.Empty:recomputed[0].Parameters.Parameters;
        var rows=ImmutableArray.CreateBuilder<ConfigurationBomRow>();var settings=ImmutableArray.CreateBuilder<(string,ImmutableArray<string>)>();
        for(int i=0;i<recomputed.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            var name=book.Configurations[i].Name;var doc=recomputed[i];
            var expressions=doc.Parameters.Parameters.ToDictionary(p=>p.Id,p=>p.Expression);
            settings.Add((name,[..parameters.Select(p=>expressions.GetValueOrDefault(p.Id,""))]));
            foreach(var part in BillOfMaterials.Create(doc,true,token).Parts)
                rows.Add(new(name,part.Name,part.Quantity,part.UnitVolumeMm3,part.UnitMassKg,part.TotalMassKg));
        }
        return new([..parameters.Select(p=>p.Name)],settings.ToImmutable(),rows.ToImmutable());
    }
    /// <summary>CSV with the configuration table first (configuration, parameter values) and the BOM lines after a blank line.</summary>
    public string ToCsv()
    {
        // A name or an expression a spreadsheet would run as a formula is written as text (2026-12-14).
        static string Cell(string value)=>CsvText.Cell(value);
        static string Number(double? value)=>value is {} v?v.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture):"";
        var text=new System.Text.StringBuilder();
        text.AppendLine(string.Join(',',new[]{"Configuration"}.Concat(Parameters).Select(Cell)));
        foreach(var (configuration,values) in Settings)text.AppendLine(string.Join(',',new[]{configuration}.Concat(values).Select(Cell)));
        text.AppendLine();
        text.AppendLine("Configuration,Part,Quantity,Unit volume (mm3),Unit mass (kg),Total mass (kg)");
        foreach(var row in Rows)text.AppendLine(string.Join(',',Cell(row.Configuration),Cell(row.Part),
            row.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture),Number(row.UnitVolumeMm3),Number(row.UnitMassKg),Number(row.TotalMassKg)));
        return text.ToString();
    }
}
