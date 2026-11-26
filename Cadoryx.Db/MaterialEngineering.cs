using System.Collections.Immutable;
using System.Globalization;

namespace Cadoryx.Db;

/// <summary>Mechanical and thermal properties of a material; a missing value is unknown, not zero.</summary>
public sealed record MaterialEngineering
{
    public double? YoungsModulusMPa {get;init;}
    public double? PoissonRatio {get;init;}
    public double? YieldStrengthMPa {get;init;}
    public double? TensileStrengthMPa {get;init;}
    /// <summary>Linear thermal expansion, 1/K.</summary>
    public double? ThermalExpansionPerK {get;init;}
    /// <summary>W/(m·K).</summary>
    public double? ThermalConductivity {get;init;}
    /// <summary>J/(kg·K).</summary>
    public double? SpecificHeat {get;init;}

    public bool IsEmpty=>Values.All(v=>v.Value is null);
    private IEnumerable<(string Key,double? Value)> Values=>[("E_MPa",YoungsModulusMPa),("nu",PoissonRatio),("Re_MPa",YieldStrengthMPa),("Rm_MPa",TensileStrengthMPa),
        ("alpha_1_K",ThermalExpansionPerK),("k_W_mK",ThermalConductivity),("c_J_kgK",SpecificHeat)];
    public void Validate()
    {
        foreach(var (key,value) in Values)
        {
            if(value is not {} v)continue;
            bool valid=double.IsFinite(v)&&key switch{"nu"=>v is >-1 and <.5,"alpha_1_K"=>Math.Abs(v)<1,_=>v>0&&v<1e9};
            if(!valid)throw CadMessage.Failure("Db.InvalidMaterialProperty",$"Invalid material property {key}.",key);
        }
        if(IsEmpty)throw CadMessage.Failure("Db.MaterialEngineeringPropertiesNeedLeast","Material engineering properties need at least one value.");
        if(YieldStrengthMPa>TensileStrengthMPa)throw CadMessage.Failure("Db.YieldStrengthCannotExceedTensile","The yield strength cannot exceed the tensile strength.");
    }

    private const string Prefix="Cadoryx material: ";
    /// <summary>A readable line for the material description of an exchange file; numbers are written exactly.</summary>
    public string ToDescription()=>Prefix+string.Join("; ",Values.Where(v=>v.Value is not null).Select(v=>v.Key+"="+v.Value!.Value.ToString("R",CultureInfo.InvariantCulture)));
    /// <summary>Reads a line this application wrote; null for any other text.</summary>
    public static MaterialEngineering? FromDescription(string? text)
    {
        if(text is null||!text.StartsWith(Prefix,StringComparison.Ordinal)||text.Length>1000)return null;
        var result=new MaterialEngineering();var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in text[Prefix.Length..].Split(';',StringSplitOptions.TrimEntries))
        {
            var parts=item.Split('=');
            if(parts.Length!=2||!seen.Add(parts[0])||!double.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out double v))return null;
            switch(parts[0])
            {
                case "E_MPa":result=result with{YoungsModulusMPa=v};break;case "nu":result=result with{PoissonRatio=v};break;
                case "Re_MPa":result=result with{YieldStrengthMPa=v};break;case "Rm_MPa":result=result with{TensileStrengthMPa=v};break;
                case "alpha_1_K":result=result with{ThermalExpansionPerK=v};break;case "k_W_mK":result=result with{ThermalConductivity=v};break;
                case "c_J_kgK":result=result with{SpecificHeat=v};break;default:return null;
            }
        }
        try{result.Validate();return result;}catch(CadValidationException){return null;}
    }
}

/// <summary>Typical catalogue values at room temperature to start from. They are not a substitute for the certificate of the actual batch.</summary>
public static class MaterialLibrary
{
    public sealed record Entry(string Name,string Family,double DensityKgPerM3,MaterialEngineering Engineering);
    private static Entry Of(string name,string family,double density,double e,double nu,double? re,double? rm,double alpha,double k,double c)=>
        new(name,family,density,new(){YoungsModulusMPa=e,PoissonRatio=nu,YieldStrengthMPa=re,TensileStrengthMPa=rm,ThermalExpansionPerK=alpha*1e-6,ThermalConductivity=k,SpecificHeat=c});
    public static ImmutableArray<Entry> Entries {get;}=
    [
        Of("S235JR","Steel",7850,210000,.3,235,360,12,54,470),Of("S355J2","Steel",7850,210000,.3,355,470,12,50,470),
        Of("C45E","Steel",7850,210000,.3,490,700,11.5,46,470),Of("42CrMo4 +QT","Steel",7850,210000,.3,900,1100,11.5,42,460),
        Of("16MnCr5","Steel",7850,210000,.3,600,900,11.5,44,460),Of("100Cr6","Steel",7830,210000,.3,null,null,12,46,475),
        Of("1.4301 (304)","Stainless steel",7900,200000,.3,210,520,16,15,500),Of("1.4404 (316L)","Stainless steel",8000,200000,.3,220,520,16,15,500),
        Of("EN-GJL-250","Cast iron",7200,110000,.26,null,250,11.5,48,460),Of("EN-GJS-400-15","Cast iron",7100,169000,.275,250,400,12.5,36,515),
        Of("EN AW-1050A H14","Aluminium",2710,69000,.33,85,105,23.5,230,900),Of("EN AW-5083 H111","Aluminium",2660,71000,.33,125,275,23.8,117,900),
        Of("EN AW-6060 T66","Aluminium",2700,69500,.33,160,215,23.4,209,900),Of("EN AW-6061 T6","Aluminium",2700,69000,.33,240,290,23.6,167,896),
        Of("EN AW-7075 T6","Aluminium",2810,71700,.33,460,540,23.6,130,960),
        Of("Cu-ETP R250","Copper alloy",8930,127000,.34,200,250,17,390,385),Of("CuZn39Pb3 (brass)","Copper alloy",8470,97000,.34,250,430,20.9,123,377),
        Of("CuSn8 (bronze)","Copper alloy",8800,115000,.34,300,450,18.5,67,377),Of("Ti-6Al-4V","Titanium",4430,113800,.342,830,900,8.6,6.7,526),
        Of("AZ91D","Magnesium",1810,45000,.35,150,230,26,72,1050),
        Of("ABS","Plastic",1050,2300,.38,42,44,90,.17,1400),Of("PA66 (dry)","Plastic",1140,3000,.39,80,83,80,.25,1700),Of("POM-C","Plastic",1410,2700,.38,65,67,110,.31,1500),
        Of("PC","Plastic",1200,2350,.38,62,65,68,.2,1200),Of("PMMA","Plastic",1190,3200,.37,null,70,70,.19,1470),Of("PEEK","Plastic",1300,3700,.4,98,100,50,.25,1340),
        Of("PP","Plastic",905,1500,.42,32,33,130,.22,1800),Of("PVC-U","Plastic",1390,3000,.38,52,55,70,.16,1000),
    ];
}
