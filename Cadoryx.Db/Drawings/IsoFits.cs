using System.Globalization;

namespace Cadoryx.Db.Drawings;

/// <summary>Lower and upper limit deviation in millimetres, signed.</summary>
public readonly record struct IsoDeviations(double Lower,double Upper);

/// <summary>
/// ISO 286 tolerance classes for nominal sizes up to 500 mm: shafts d to s, holes D to S, grades 5 to 12. Everything outside these
/// tables is refused, not extrapolated.
/// </summary>
public static class IsoFits
{
    private static readonly double[] Ranges=[3,6,10,18,30,50,80,120,180,250,315,400,500];
    // Standard tolerances in micrometres, grades IT5 to IT12.
    private static readonly int[][] Grades=
    [
        [4,5,6,8,9,11,13,15,18,20,23,25,27],[6,8,9,11,13,16,19,22,25,29,32,36,40],[10,12,15,18,21,25,30,35,40,46,52,57,63],
        [14,18,22,27,33,39,46,54,63,72,81,89,97],[25,30,36,43,52,62,74,87,100,115,130,140,155],[40,48,58,70,84,100,120,140,160,185,210,230,250],
        [60,75,90,110,130,160,190,220,250,290,320,360,400],[100,120,150,180,210,250,300,350,400,460,520,570,630]
    ];
    // Fundamental deviations of shafts in micrometres (upper for d..h, lower for k..s).
    private static readonly Dictionary<string,int[]> Shafts=new()
    {
        ["d"]=[-20,-30,-40,-50,-65,-80,-100,-120,-145,-170,-190,-210,-230],["e"]=[-14,-20,-25,-32,-40,-50,-60,-72,-85,-100,-110,-125,-135],
        ["f"]=[-6,-10,-13,-16,-20,-25,-30,-36,-43,-50,-56,-62,-68],["g"]=[-2,-4,-5,-6,-7,-9,-10,-12,-14,-15,-17,-18,-20],
        ["h"]=[0,0,0,0,0,0,0,0,0,0,0,0,0],["k"]=[0,1,1,1,2,2,2,3,3,4,4,4,5],["m"]=[2,4,6,7,8,9,11,13,15,17,20,21,23],
        ["n"]=[4,8,10,12,15,17,20,23,27,31,34,37,40],["p"]=[6,12,15,18,22,26,32,37,43,50,56,62,68]
    };
    private static readonly double[] FineRanges=[3,6,10,18,30,50,65,80,100,120,140,160,180,200,225,250,280,315,355,400,450,500];
    private static readonly int[] R=[10,15,19,23,28,34,41,43,51,54,63,65,68,77,80,84,94,98,108,114,126,132];
    private static readonly int[] S=[14,19,23,28,35,43,53,59,71,79,92,100,108,122,130,140,158,170,190,208,232,252];

    private static int Range(double nominal)=>Array.FindIndex(Ranges,r=>nominal<=r);
    private static int Grade(int grade,int range)=>Grades[grade-5][range];

    /// <summary>Deviations of one class, such as H7 or g6.</summary>
    public static IsoDeviations Deviations(string code,double nominalMm)
    {
        var (letter,grade)=Parse(code);
        if(!double.IsFinite(nominalMm)||nominalMm<=0||nominalMm>500)throw CadMessage.Failure("Db.TablesCoverNominalSizesUp",$"{code}: the tables cover nominal sizes up to 500 mm.",code);
        int range=Range(nominalMm),it=Grade(grade,range);bool hole=char.IsUpper(letter[0]);string key=letter.ToLowerInvariant();
        if(key=="js")return new(-it/2000d,it/2000d);
        int Shaft()=>key switch
        {
            "r"=>R[Array.FindIndex(FineRanges,r=>nominalMm<=r)],"s"=>S[Array.FindIndex(FineRanges,r=>nominalMm<=r)],
            // The k deviation is zero outside grades 4 to 7.
            "k" when !hole&&grade>7=>0,
            _=>Shafts[key][range]
        };
        int basic=Shaft();
        if(key is "d" or "e" or "f" or "g" or "h")return hole?new(-basic/1000d,(-basic+it)/1000d):new((basic-it)/1000d,basic/1000d);
        if(!hole)return new(basic/1000d,(basic+it)/1000d);
        // Holes K to S: the shaft deviation mirrored, plus the difference to the next finer grade in the tighter grades.
        bool adjusted=nominalMm>3&&(key is "k" or "m" or "n"?grade<=8:grade<=7);
        int upper;
        if(key is "k" or "m" or "n"&&grade>8)
        {
            if(key=="n")upper=nominalMm<=3?-4:0;
            else if(key=="m"&&nominalMm>3)upper=-basic;
            else throw CadMessage.Failure("Db.NotTabulatedSize",$"{code} is not tabulated for this size.",code);
        }
        else upper=-basic+(adjusted?it-(grade==5?IT4(range):Grade(grade-1,range)):0);
        // The one tabulated exception to the rule.
        if(key=="m"&&grade==6&&nominalMm>250&&nominalMm<=315)upper=-9;
        return new((upper-it)/1000d,upper/1000d);
    }
    private static int IT4(int range)=>new[]{3,4,4,5,6,7,8,10,12,14,16,18,20}[range];

    private static (string Letter,int Grade) Parse(string code)
    {
        int digits=code.Length;while(digits>0&&char.IsAsciiDigit(code[digits-1]))digits--;
        string letter=code[..digits];string key=letter.ToLowerInvariant();
        bool known=(Shafts.ContainsKey(key)||key is "r" or "s" or "js")&&(letter==key||letter==key.ToUpperInvariant());
        if(!known||!int.TryParse(code[digits..],NumberStyles.None,CultureInfo.InvariantCulture,out int grade)||grade is <5 or >12||code[digits]=='0')
            throw CadMessage.Failure("Db.UnknownToleranceClassUseClasses",$"Unknown tolerance class \"{code}\"; use classes d to s or D to S, js or JS, with grades 5 to 12, such as H7, g6 or H7/g6.",code);
        return (letter,grade);
    }
    /// <summary>One class, or a hole and a shaft class joined as H7/g6.</summary>
    public static void Validate(string fit,double nominalMm)
    {
        var parts=fit.Split('/');
        if(parts.Length is <1 or >2||parts.Any(p=>p.Length is <2 or >5))throw CadMessage.Failure("Db.UnknownFit",$"Unknown fit \"{fit}\".",fit);
        foreach(var p in parts)_=Deviations(p,nominalMm);
        if(parts.Length==2&&!(char.IsUpper(parts[0][0])&&char.IsLower(parts[1][0])))throw CadMessage.Failure("Db.FitNamesHoleClassFirst","A fit names the hole class first, then the shaft class.");
    }
    /// <summary>The fit as written after a size: a single class with its limit deviations in the sheet's unit, or the joined classes.</summary>
    public static string Text(string fit,double nominalMm,double unit)
    {
        if(fit.Contains('/'))return " "+fit;
        var d=Deviations(fit,nominalMm);
        string Signed(double v)=>v==0?"0":(v>0?"+":"-")+Math.Abs(v*unit).ToString("0.######",CultureInfo.InvariantCulture);
        return $" {fit} ({Signed(d.Upper)}/{Signed(d.Lower)})";
    }
}
