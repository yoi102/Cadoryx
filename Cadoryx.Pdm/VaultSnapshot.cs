using System.Collections.Immutable;
using Cadoryx.Db;

namespace Cadoryx.Pdm;

/// <summary>The vault after a number of records. Immutable; <see cref="Apply"/> holds every rule, for a new command and for a
/// record read from disk alike, so a stored record that breaks a rule counts as damage.</summary>
public sealed class VaultSnapshot
{
    internal VaultSnapshot(VaultManifest manifest,string manifestHash,VaultLimits limits)
    {Manifest=manifest;Hashes=[manifestHash];Limits=limits;}
    private VaultSnapshot(VaultSnapshot other)
    {Manifest=other.Manifest;Hashes=other.Hashes;Limits=other.Limits;Items=other.Items;Names=other.Names;History=other.History;Contents=other.Contents;Damage=other.Damage;}
    public VaultManifest Manifest { get; }
    public ImmutableSortedDictionary<Guid,VaultItem> Items { get; private init; }=ImmutableSortedDictionary<Guid,VaultItem>.Empty;
    /// <summary>What was found unreadable. The snapshot then holds only what was recorded before it.</summary>
    public ImmutableArray<VaultIssue> Damage { get; private init; }=[];
    public long RecordCount=>Hashes.Count-1;
    internal VaultLimits Limits { get; }
    /// <summary>The hash of the manifest, then of every record.</summary>
    internal ImmutableList<string> Hashes { get; private init; }
    internal string HeadHash=>Hashes[^1];
    /// <summary>Every stored content hash and the versions that have it.</summary>
    internal ImmutableDictionary<string,ImmutableArray<VaultVersionRef>> Contents { get; private init; }=ImmutableDictionary<string,ImmutableArray<VaultVersionRef>>.Empty;
    private ImmutableDictionary<string,Guid> Names { get; init; }=ImmutableDictionary.Create<string,Guid>(StringComparer.OrdinalIgnoreCase);
    private ImmutableDictionary<Guid,ImmutableList<VaultHistoryEntry>> History { get; init; }=ImmutableDictionary<Guid,ImmutableList<VaultHistoryEntry>>.Empty;

    public IEnumerable<VaultItem> ItemsByName=>Items.Values.OrderBy(i=>i.Name,StringComparer.OrdinalIgnoreCase);
    /// <summary>The item with this exact name (ignoring case) or identifier.</summary>
    public VaultItem Item(string nameOrId)=>nameOrId is not null&&(Names.TryGetValue(nameOrId,out var id)||Guid.TryParse(nameOrId,out id))?Item(id):
        throw CadMessage.Failure("IO.VaultNoItem",$"The vault has no item {nameOrId}.",nameOrId??"");
    public VaultItem Item(Guid id)=>Items.GetValueOrDefault(id)??throw CadMessage.Failure("IO.VaultNoItem",$"The vault has no item {id}.",id.ToString());
    public IReadOnlyList<VaultHistoryEntry> HistoryOf(Guid itemId){Item(itemId);return History.GetValueOrDefault(itemId)??[];}

    internal VaultSnapshot WithDamage(IEnumerable<VaultIssue> issues)=>new(this){Damage=[..Damage,..issues]};
    internal VaultSnapshot WithHead(string hash)=>new(this){Hashes=Hashes.SetItem(Hashes.Count-1,hash)};
    internal void RequireSound(){if(!Damage.IsEmpty)throw new VaultDamagedException(Damage);}

    internal VaultSnapshot Apply(VaultEvent e,string hash)
    {
        if(e.VaultId!=Manifest.Id)throw CadMessage.Failure("IO.RecordBelongsAnotherVault","The record belongs to another vault.");
        if(e.Sequence!=RecordCount+1||e.Previous!=HeadHash)throw CadMessage.Failure("IO.RecordNotContinueJournal","The record does not continue the journal.");
        if(RecordCount>=Limits.MaxRecords)throw CadMessage.Failure("IO.VaultReachedRecordLimit","The vault has reached its record limit.");
        if(VaultText.Author(e.Author)!=e.Author||e.TimeUtc.Offset!=TimeSpan.Zero||e.TimeUtc==default)throw CadMessage.Failure("IO.RecordNoValidAuthorUTC","The record has no valid author or UTC time.");
        if(e.ItemId==Guid.Empty)throw CadMessage.Failure("IO.RecordNoItem","The record has no item.");
        VaultItem item;int? version=null;string text="";var names=Names;var contents=Contents;
        if(e is ItemAdded added)
        {
            if(VaultText.ItemName(added.Name)!=added.Name||Items.ContainsKey(e.ItemId))throw CadMessage.Failure("IO.ItemIdentityInvalidAlreadyExists","The item identity is invalid or already exists.");
            if(Names.ContainsKey(added.Name))throw CadMessage.Failure("IO.VaultAlreadyItemNamed",$"The vault already has an item named {added.Name}.",added.Name);
            if(Items.Count>=Limits.MaxItems)throw CadMessage.Failure("IO.VaultReachedItemLimit","The vault has reached its item limit.");
            item=Add(new(e.ItemId,added.Name,[],null),added.Content,e,ref contents);names=names.Add(added.Name,e.ItemId);
            (version,text)=(1,added.Content.Comment);
        }
        else
        {
            item=Item(e.ItemId);
            switch(e)
            {
                case VersionAdded v:
                    RequireLock(item,e.Author);
                    RequireBase(item,item.Lock!.BaseVersion);
                    if(v.Content.Sha256==item.Latest.Sha256)throw CadMessage.Failure("IO.NotChangeSinceVersion",$"{item.Name} did not change since version {item.Latest.Number}.",item.Name,item.Latest.Number);
                    item=Add(item,v.Content,e,ref contents) with{Lock=null};(version,text)=(v.Content.Number,v.Content.Comment);break;
                case CheckedOut o:
                    RequireFree(item,e.Author);RequireBase(item,o.BaseVersion);
                    item=item with{Lock=new(e.Author,e.TimeUtc,o.BaseVersion)};version=o.BaseVersion;break;
                case CheckOutCancelled:
                    RequireLock(item,e.Author);version=item.Lock!.BaseVersion;item=item with{Lock=null};break;
                case LockReleased r:
                    if(item.Lock is not {} current)throw CadMessage.Failure("IO.NotCheckedOut",$"{item.Name} is not checked out.",item.Name);
                    if(current.Holder!=r.Holder)throw CadMessage.Failure("IO.CheckedOutNot",$"{item.Name} is checked out by {current.Holder}, not by {r.Holder}.",item.Name,current.Holder,r.Holder);
                    if(VaultText.Comment(r.Reason,true)!=r.Reason)throw CadMessage.Failure("IO.InvalidReason","Invalid reason.");
                    text=$"{r.Holder}: {r.Reason}";version=current.BaseVersion;item=item with{Lock=null};break;
                case StateChanged s:
                    if(VaultText.Comment(s.Comment)!=s.Comment)throw CadMessage.Failure("IO.InvalidComment","Invalid comment.");
                    item=Change(item,s);(version,text)=(s.Version,$"{s.From} → {s.To}"+(s.Comment.Length>0?": "+s.Comment:""));break;
                case RelationAdded r:
                {
                    var source=RelationSource(item,r.Version,e.Author);var target=new VaultVersionRef(r.TargetItem,r.TargetVersion);
                    if(!Enum.IsDefined(r.Relation))throw CadMessage.Failure("IO.UnknownRelationKind","Unknown relation kind.");
                    var other=Item(r.TargetItem);
                    if(other.Version(r.TargetVersion).State==VaultVersionState.Obsolete)throw CadMessage.Failure("VaultTargetObsoleteFormat",$"{other.Name} version {r.TargetVersion} is obsolete.",other.Name,r.TargetVersion);
                    if(source.Relations.Any(x=>x.Kind==r.Relation&&x.Target==target))throw CadMessage.Failure("VaultRelationExists","The relation is already declared.");
                    if(source.Relations.Length>=Limits.MaxRelationsPerVersion)throw CadMessage.Failure("VaultRelationLimit","The version has reached its relation limit.");
                    if(VaultRelations.Reaches(this,target,new(item.Id,r.Version),r.Relation))throw CadMessage.Failure("VaultRelationCycle","The relation would form a cycle.");
                    item=Set(item,source with{Relations=source.Relations.Add(new(r.Relation,target,e.Author,e.TimeUtc))});
                    (version,text)=(r.Version,$"{r.Relation} {other.Name} {r.TargetVersion}");break;
                }
                case RelationRemoved r:
                {
                    var source=RelationSource(item,r.Version,e.Author);var target=new VaultVersionRef(r.TargetItem,r.TargetVersion);
                    var found=source.Relations.FirstOrDefault(x=>x.Kind==r.Relation&&x.Target==target)??throw CadMessage.Failure("IO.RelationNotDeclared","The relation is not declared.");
                    item=Set(item,source with{Relations=source.Relations.Remove(found)});
                    (version,text)=(r.Version,$"{r.Relation} {Item(r.TargetItem).Name} {r.TargetVersion}");break;
                }
                default:throw CadMessage.Failure("IO.UnknownRecord","Unknown record.");
            }
        }
        var entry=new VaultHistoryEntry(e.Sequence,e.TimeUtc,e.Author,Action(e),version,text);
        return new(this){Items=Items.SetItem(item.Id,item),Names=names,Contents=contents,Hashes=Hashes.Add(hash),
            History=History.SetItem(item.Id,(History.GetValueOrDefault(item.Id)??[]).Add(entry))};
    }
    private VaultItem Add(VaultItem item,VaultContent content,VaultEvent e,ref ImmutableDictionary<string,ImmutableArray<VaultVersionRef>> contents)
    {
        if(content.Number!=item.Versions.Length+1)throw CadMessage.Failure("IO.VersionNumbersFollowEachOther","Version numbers must follow each other.");
        if(item.Versions.Length>=Limits.MaxVersionsPerItem)throw CadMessage.Failure("IO.ItemReachedVersionLimit","The item has reached its version limit.");
        if(!VaultText.IsHash(content.Sha256)||content.Length<0||content.Length>Limits.MaxFileBytes)throw CadMessage.Failure("IO.VersionNoValidContent","The version has no valid content.");
        if(VaultText.Comment(content.Comment)!=content.Comment)throw CadMessage.Failure("IO.InvalidComment","Invalid comment.");
        var same=contents.GetValueOrDefault(content.Sha256,[]);
        if(same.Length>0&&Item(same[0].ItemId).Version(same[0].Version).Length!=content.Length)throw CadMessage.Failure("IO.OneContentHashTwoLengths","One content hash has two lengths.");
        if(VaultText.IsDocument(item.Name)!=(content.Document is not null))throw CadMessage.Failure("IO.CadoryxItemNeedsIdentityDocument","A .cadoryx item needs the identity of its document; another file has none.");
        content.Document?.Validate();
        if(content.Document is {} document&&item.Versions.Length>0&&item.Latest.Document!.DocumentId!=document.DocumentId)
            throw CadMessage.Failure("IO.HoldsDocumentFileDocumentAdd",$"{item.Name} holds document {item.Latest.Document.DocumentId}; the file is document {document.DocumentId}. Add it as another item.",item.Name,item.Latest.Document.DocumentId.ToString(),document.DocumentId.ToString());
        contents=contents.SetItem(content.Sha256,same.Add(new(item.Id,content.Number)));
        return item with{Versions=item.Versions.Add(new(content.Number,e.TimeUtc,e.Author,content.Comment,content.Sha256,content.Length,content.Document,VaultVersionState.InWork,[]))};
    }
    internal static void RequireLock(VaultItem item,string author)
    {
        if(item.Lock is not {} held)throw CadMessage.Failure("IO.NotCheckedOut",$"{item.Name} is not checked out.",item.Name);
        if(!VaultText.SameHolder(held.Holder,author))throw HeldBy(item,held);
    }
    internal static void RequireFree(VaultItem item,string author)
    {
        if(item.Lock is {} held)throw VaultText.SameHolder(held.Holder,author)?
            CadMessage.Failure("IO.AlreadyCheckedOutYouSince",$"{item.Name} is already checked out by you since {held.SinceUtc:u}.",item.Name,held.SinceUtc):HeldBy(item,held);
    }
    internal static void RequireBase(VaultItem item,int version)
    {
        if(version!=item.Latest.Number)throw CadMessage.Failure("IO.VersionNotLatestOne",$"{item.Name}: version {version} is not the latest one, which is {item.Latest.Number}.",item.Name,version,item.Latest.Number);
    }
    private static CadValidationException HeldBy(VaultItem item,VaultLock held)=>CadMessage.Failure("IO.CheckedOutBySince",$"{item.Name} is checked out by {held.Holder} since {held.SinceUtc:u}.",item.Name,held.Holder,held.SinceUtc);
    private static VaultItem Change(VaultItem item,StateChanged change)
    {
        var version=item.Version(change.Version);
        if(version.State!=change.From)throw CadMessage.Failure("IO.VersionNot",$"{item.Name} version {change.Version} is {version.State}, not {change.From}.",item.Name,change.Version,version.State,change.From);
        if((change.From,change.To) is not ((VaultVersionState.InWork,VaultVersionState.Released) or (VaultVersionState.InWork,VaultVersionState.Obsolete) or (VaultVersionState.Released,VaultVersionState.Obsolete)))
            throw CadMessage.Failure("IO.VersionCannotGoReleasedVersion",$"{item.Name} version {change.Version} cannot go from {change.From} to {change.To}; a released version is superseded by a new version.",item.Name,change.Version,change.From,change.To);
        if(change.To==VaultVersionState.Released&&item.Versions.FirstOrDefault(v=>v.Number>change.Version&&v.State==VaultVersionState.Released) is {} newer)
            throw CadMessage.Failure("IO.VersionNewerAlreadyReleased",$"{item.Name} version {newer.Number} is newer and already released.",item.Name,newer.Number);
        return Set(item,version with{State=change.To});
    }
    private static VaultVersion RelationSource(VaultItem item,int number,string author)
    {
        if(item.Lock is {} held&&!VaultText.SameHolder(held.Holder,author))throw HeldBy(item,held);
        var version=item.Version(number);
        return version.State==VaultVersionState.InWork?version:throw CadMessage.Failure("IO.VersionRelationsFixed",$"{item.Name} version {number} is {version.State}; its relations are fixed.",item.Name,number,version.State);
    }
    private static VaultItem Set(VaultItem item,VaultVersion version)=>item with{Versions=item.Versions.SetItem(version.Number-1,version)};
    private static string Action(VaultEvent e)=>e switch
    {
        ItemAdded=>"item-added",VersionAdded=>"version-added",CheckedOut=>"checked-out",CheckOutCancelled=>"check-out-cancelled",
        LockReleased=>"lock-released",StateChanged=>"state-changed",RelationAdded=>"relation-added",RelationRemoved=>"relation-removed",_=>"unknown"
    };
}
