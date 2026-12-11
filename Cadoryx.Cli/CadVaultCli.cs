using System.Globalization;
using System.Text.Json;
using Cadoryx.IO;
using Cadoryx.Pdm;

namespace Cadoryx.Cli;

public static partial class CadCommandLine
{
    public const string VaultHelp="""
        Cadoryx.Cli vault create VAULT [--author NAME]
        Cadoryx.Cli vault items|locks|verify VAULT
        Cadoryx.Cli vault add VAULT FILE [--name NAME] [--comment TEXT] [--author NAME]
        Cadoryx.Cli vault history VAULT ITEM
        Cadoryx.Cli vault get VAULT ITEM --output FILE [--version N] [--overwrite]
        Cadoryx.Cli vault checkout VAULT ITEM [--output FILE] [--overwrite] [--author NAME]
        Cadoryx.Cli vault checkin VAULT ITEM FILE [--base N] [--comment TEXT] [--author NAME]
        Cadoryx.Cli vault cancel VAULT ITEM [--author NAME]
        Cadoryx.Cli vault release-lock VAULT ITEM --holder NAME --reason TEXT [--author NAME]
        Cadoryx.Cli vault state VAULT ITEM --version N --to Released|Obsolete [--comment TEXT] [--author NAME]
        Cadoryx.Cli vault relate|unrelate VAULT ITEM --version N --kind Uses|DrawingOf|ExportedFrom --target ITEM --target-version N [--author NAME]
        Cadoryx.Cli vault contains|where-used VAULT ITEM [--version N] [--recursive]
        VAULT: a folder. ITEM: item name or identifier. --author defaults to the system user name; there are no accounts.
        Every command takes [--wait SECONDS], the longest wait for another process that is writing to the vault (default 10).
        Exit: 0 success, 1 operation failure or damaged vault, 2 invalid arguments, 130 cancelled.
        """;

    private sealed record VaultCall(string Verb,string Vault,string? Item,string? File,IReadOnlyDictionary<string,string> Options)
    {
        // Positional arguments after the vault: i = item, f = file. Options ending in ! are required, those ending in ? are switches.
        private static readonly Dictionary<string,(string Positional,string[] Options)> Verbs=new(StringComparer.Ordinal)
        {
            ["create"]=("",["--author"]),["items"]=("",[]),["locks"]=("",[]),["verify"]=("",[]),
            ["add"]=("f",["--name","--comment","--author"]),["history"]=("i",[]),
            ["get"]=("i",["--output!","--version","--overwrite?"]),["checkout"]=("i",["--output","--overwrite?","--author"]),
            ["checkin"]=("if",["--base","--comment","--author"]),["cancel"]=("i",["--author"]),
            ["release-lock"]=("i",["--holder!","--reason!","--author"]),["state"]=("i",["--version!","--to!","--comment","--author"]),
            ["relate"]=("i",["--version!","--kind!","--target!","--target-version!","--author"]),
            ["unrelate"]=("i",["--version!","--kind!","--target!","--target-version!","--author"]),
            ["contains"]=("i",["--version","--recursive?"]),["where-used"]=("i",["--version","--recursive?"])
        };
        public static VaultCall Parse(string[] args)
        {
            if(args.Length<3||!Verbs.TryGetValue(args[1],out var verb))throw new ArgumentException(VaultHelp);
            int at=3;string? item=null,file=null;
            foreach(char kind in verb.Positional)
            {
                if(at>=args.Length||args[at].StartsWith("--",StringComparison.Ordinal))throw new ArgumentException($"vault {args[1]} requires {(kind=='i'?"an item":"a file")}.");
                if(kind=='i')item=args[at++];else file=Path.GetFullPath(args[at++]);
            }
            var allowed=verb.Options.Append("--wait").ToArray();var options=new Dictionary<string,string>(StringComparer.Ordinal);
            for(;at<args.Length;at++)
            {
                var key=args[at];bool isSwitch=allowed.Contains(key+"?");
                if(!isSwitch&&!allowed.Contains(key)&&!allowed.Contains(key+"!"))throw new ArgumentException("Unsupported option: "+key);
                if(!isSwitch&&(++at>=args.Length||(key is not ("--comment" or "--reason" or "--name" or "--author" or "--holder")&&args[at].StartsWith("--",StringComparison.Ordinal))))throw new ArgumentException("Missing value for "+key);
                if(!options.TryAdd(key,isSwitch?"":args[at]))throw new ArgumentException("Duplicate option: "+key);
            }
            foreach(var required in allowed.Where(o=>o.EndsWith('!')).Select(o=>o[..^1]))
                if(!options.ContainsKey(required))throw new ArgumentException($"vault {args[1]} requires {required}.");
            var call=new VaultCall(args[1],Path.GetFullPath(args[2]),item,file,options);
            _=call.Number("--version");_=call.Number("--base");_=call.Number("--target-version");_=call.Wait;
            if(options.ContainsKey("--to"))_=call.To;
            if(options.ContainsKey("--kind"))_=call.Kind;
            return call;
        }
        public string? Text(string key)=>Options.GetValueOrDefault(key);
        public bool Has(string key)=>Options.ContainsKey(key);
        public string Author=>Text("--author")??Environment.UserName;
        public int? Number(string key)=>Text(key) is not {} text?null:
            int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n>0?n:throw new ArgumentException($"{key} requires a positive whole number.");
        public TimeSpan Wait=>Text("--wait") is not {} text?TimeSpan.FromSeconds(10):
            int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n<=600?TimeSpan.FromSeconds(n):throw new ArgumentException("--wait requires 0 to 600 seconds.");
        public VaultVersionState To=>Name<VaultVersionState>("--to");
        public VaultRelationKind Kind=>Name<VaultRelationKind>("--kind");
        private T Name<T>(string key) where T:struct,Enum=>Enum.GetNames<T>().Contains(Text(key)!,StringComparer.OrdinalIgnoreCase)?
            Enum.Parse<T>(Text(key)!,true):throw new ArgumentException($"{key} must be one of {string.Join(", ",Enum.GetNames<T>())}.");
    }

    private static async Task<int> RunVaultAsync(string[] args,TextWriter output,TextWriter error,CancellationToken token)
    {
        VaultCall call;
        if(args is ["vault"] or ["vault","--help"] or ["vault","help"]){await output.WriteLineAsync(VaultHelp);return 0;}
        try{call=VaultCall.Parse(args);}
        catch(ArgumentException ex){await error.WriteLineAsync(ex.Message);return 2;}
        Task Write(object value)=>output.WriteLineAsync(JsonSerializer.Serialize(value,Json));
        try
        {
            token.ThrowIfCancellationRequested();
            var options=new VaultOptions(LockWait:call.Wait);var identities=new CadDocumentStorage();
            if(call.Verb=="create")
            {
                var made=await VaultStore.CreateAsync(call.Vault,call.Author,identities,options,token);
                await Write(new{vault=made.Root,(await made.ReadAsync(token)).Manifest});return 0;
            }
            var store=await VaultStore.OpenAsync(call.Vault,identities,options,token);
            if(call.Verb=="verify")
            {
                var result=await store.VerifyAsync(token);await Write(result);return result.IsSound?0:1;
            }
            var vault=await store.ReadAsync(token);
            foreach(var damage in vault.Damage)await error.WriteLineAsync(damage.Code+": "+damage.Message);
            if(call.Verb is "items" or "locks")
            {
                await Write(vault.ItemsByName.Where(i=>call.Verb=="items"||i.Lock is not null).Select(i=>new{i.Id,i.Name,latest=i.Latest.Number,state=i.Latest.State,
                    i.Latest.TimeUtc,i.Latest.Author,i.Latest.Sha256,i.Latest.Length,i.Lock}));
                return vault.Damage.IsEmpty?0:1;
            }
            if(call.Verb=="add")
            {
                await WriteChange(await store.AddAsync(call.File!,call.Author,call.Text("--comment"),call.Text("--name"),token));return 0;
            }
            var item=vault.Item(call.Item!);
            switch(call.Verb)
            {
                case "history":
                    await Write(new{item.Id,item.Name,item.Lock,versions=item.Versions.Select(v=>new{v.Number,v.State,supersededBy=item.SupersededBy(v.Number),v.TimeUtc,v.Author,v.Comment,v.Sha256,v.Length,v.Document}),
                        records=vault.HistoryOf(item.Id)});
                    return vault.Damage.IsEmpty?0:1;
                case "get":await Write(await store.GetAsync(item.Id,call.Number("--version")??item.Latest.Number,Path.GetFullPath(call.Text("--output")!),call.Has("--overwrite"),token));return 0;
                case "checkout":
                {
                    var receipt=await store.CheckOutAsync(item.Id,call.Author,call.Text("--output") is {} path?Path.GetFullPath(path):null,call.Has("--overwrite"),token);
                    await Write(new{receipt.Item.Id,receipt.Item.Name,receipt.Item.Lock,receipt.File});return 0;
                }
                case "checkin":await WriteChange(await store.CheckInAsync(item.Id,call.File!,call.Author,call.Text("--comment"),call.Number("--base"),token));return 0;
                case "cancel":await WriteLock(await store.CancelCheckOutAsync(item.Id,call.Author,token));return 0;
                case "release-lock":await WriteLock(await store.ReleaseLockAsync(item.Id,call.Text("--holder")!,call.Author,call.Text("--reason")!,token));return 0;
                case "state":await WriteChange(await store.SetStateAsync(item.Id,call.Number("--version")!.Value,call.To,call.Author,call.Text("--comment"),token));return 0;
                case "relate" or "unrelate":
                {
                    var from=new VaultVersionRef(item.Id,call.Number("--version")!.Value);var to=new VaultVersionRef(vault.Item(call.Text("--target")!).Id,call.Number("--target-version")!.Value);
                    if(call.Verb=="relate")await store.AddRelationAsync(from,call.Kind,to,call.Author,token);else await store.RemoveRelationAsync(from,call.Kind,to,call.Author,token);
                    var updated=await store.ReadAsync(token);
                    await WriteLinks(VaultRelations.Contains(updated,item.Id,from.Version),updated);return 0;
                }
                default:
                {
                    int version=call.Number("--version")??item.Latest.Number;bool recursive=call.Has("--recursive");
                    await WriteLinks(call.Verb=="contains"?VaultRelations.Contains(vault,item.Id,version,recursive):VaultRelations.WhereUsed(vault,item.Id,version,recursive),vault);
                    return vault.Damage.IsEmpty?0:1;
                }
            }
        }
        catch(OperationCanceledException){await error.WriteLineAsync("Cancelled.");return 130;}
        catch(Exception ex){await error.WriteLineAsync(ex.Message);return 1;}

        Task WriteLock(VaultItem item)=>Write(new{item.Id,item.Name,item.Lock});
        Task WriteChange(VaultChangeReceipt receipt)=>Write(new{receipt.Item.Id,receipt.Item.Name,receipt.Item.Lock,
            version=new{receipt.Version.Number,receipt.Version.State,receipt.Version.TimeUtc,receipt.Version.Author,receipt.Version.Comment,receipt.Version.Sha256,receipt.Version.Length,receipt.Version.Document},receipt.Notes});
        Task WriteLinks(IReadOnlyList<VaultLink> links,VaultSnapshot vault)=>Write(links.Select(l=>new{l.Depth,l.Kind,l.Origin,l.Status,
            from=Named(vault,l.From),to=l.To is {} to?Named(vault,to):null,l.SourceName,l.SourceSha256,identity=new{l.From,l.To}}));
    }
    private static string Named(VaultSnapshot vault,VaultVersionRef r)=>vault.Item(r.ItemId).Name+" "+r.Version.ToString(CultureInfo.InvariantCulture);
}
