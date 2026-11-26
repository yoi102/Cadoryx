using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Pdm;

public enum VaultVersionState { InWork, Released, Obsolete }
public enum VaultRelationKind { Uses, DrawingOf, ExportedFrom }
/// <summary>Document: the link is stored inside the .cadoryx file. Declared: a person entered it.</summary>
public enum VaultLinkOrigin { Document, Declared }
public enum VaultLinkStatus { Resolved, SeveralMatches, NotInVault }
public enum VaultIssueSeverity { Info, Warning, Error }

public readonly record struct VaultVersionRef(Guid ItemId,int Version);
public sealed record VaultRelation(VaultRelationKind Kind,VaultVersionRef Target,string Author,DateTimeOffset TimeUtc);
public sealed record VaultLock(string Holder,DateTimeOffset SinceUtc,int BaseVersion);
public sealed record VaultVersion(int Number,DateTimeOffset TimeUtc,string Author,string Comment,string Sha256,long Length,
    VaultDocument? Document,VaultVersionState State,ImmutableArray<VaultRelation> Relations);
public sealed record VaultItem(Guid Id,string Name,ImmutableArray<VaultVersion> Versions,VaultLock? Lock)
{
    public VaultVersion Latest=>Versions[^1];
    public VaultVersion Version(int number)=>number>=1&&number<=Versions.Length?Versions[number-1]:
        throw CadMessage.Failure("IO.NoVersion",$"{Name} has no version {number}.",Name,number);
    /// <summary>The next released version after a released one; null while it is the current release.</summary>
    public int? SupersededBy(int number)=>Version(number).State!=VaultVersionState.Released?null:
        Versions.FirstOrDefault(v=>v.Number>number&&v.State==VaultVersionState.Released)?.Number;
}
public sealed record VaultHistoryEntry(long Sequence,DateTimeOffset TimeUtc,string Author,string Action,int? Version,string Text);
public sealed record VaultLink(VaultRelationKind Kind,VaultLinkOrigin Origin,VaultVersionRef From,VaultVersionRef? To,
    VaultLinkStatus Status,int Depth,string? SourceName=null,string? SourceSha256=null);
public sealed record VaultIssue(string Code,VaultIssueSeverity Severity,string Message,string? Path=null);
public sealed record VaultVerification(ImmutableArray<VaultIssue> Issues,int Items,int Versions,long Records,long VerifiedBytes)
{
    public bool IsSound=>Issues.All(i=>i.Severity!=VaultIssueSeverity.Error);
}
public sealed record VaultFileReceipt(string Path,Guid ItemId,int Version,string Sha256,long Length,bool AlreadyThere);
/// <summary><paramref name="Notes"/> are facts worth a look (for example that the same document is also in another item); they do not block.</summary>
public sealed record VaultChangeReceipt(VaultItem Item,VaultVersion Version,ImmutableArray<string> Notes);
public sealed record VaultCheckOutReceipt(VaultItem Item,VaultFileReceipt? File);
public sealed record VaultLimits(long MaxFileBytes=2L*1024*1024*1024,int MaxRecordBytes=4*1024*1024,int MaxRecords=200_000,
    int MaxItems=50_000,int MaxVersionsPerItem=10_000,int MaxRelationsPerVersion=4096,int MaxLinks=100_000)
{
    public void Validate()
    {
        if(MaxFileBytes<=0||MaxRecordBytes<=0||MaxRecords<=0||MaxItems<=0||MaxVersionsPerItem<=0||MaxRelationsPerVersion<=0||MaxLinks<=0)
            throw CadMessage.Failure("IO.VaultLimitsPositive","Vault limits must be positive.");
    }
}

/// <summary>Damage found while reading; nothing is repaired and writing is refused.</summary>
public sealed class VaultDamagedException : IOException
{
    public VaultDamagedException(IReadOnlyList<VaultIssue> issues):base(Text(issues,out var message))
    {
        Issues=issues;message.On(this);
    }
    public IReadOnlyList<VaultIssue> Issues { get; }
    // The issues keep their English text: they are the entries of a verification report, named by their codes.
    private static string Text(IReadOnlyList<VaultIssue> issues,out CadMessage message)
    {
        string first=string.Join(" ",issues.Take(3).Select(i=>i.Message));
        message=issues.Count>3?new CadMessage("IO.VaultDamagedMore",$"The vault is damaged: {first} (and {issues.Count-3} more)",first,issues.Count-3):
            new CadMessage("IO.VaultDamaged","The vault is damaged: "+first,first);
        return message.Text;
    }
}
/// <summary>Another process kept the vault lock for longer than the allowed wait.</summary>
public sealed class VaultBusyException : IOException
{
    public VaultBusyException(TimeSpan waited,Exception? inner):base(Busy(waited).Text,inner){Busy(waited).On(this);}
    private static CadMessage Busy(TimeSpan waited)=>
        new CadMessage("IO.VaultInUseGaveUp",$"The vault is in use by another process; gave up after {waited.TotalSeconds:0.#} s.",waited.TotalSeconds);
}

/// <summary>The identity a .cadoryx file declared when its bytes were checked in.</summary>
public sealed record VaultDocument(Guid DocumentId,Guid StateId,string WriterVersion,ImmutableArray<string> Capabilities,
    ImmutableArray<VaultDocumentSource> ExternalSources)
{
    public static VaultDocument From(DocumentIdentity identity)=>new(identity.DocumentId.Value,identity.StateId.Value,identity.WriterVersion,
        identity.Capabilities,[..identity.ExternalSources.Select(s=>new VaultDocumentSource(s.DocumentId.Value,s.StateId.Value,s.Sha256,s.FileName,s.Parts))]);
    internal bool Same(VaultDocument other)=>DocumentId==other.DocumentId&&StateId==other.StateId&&WriterVersion==other.WriterVersion&&
        Capabilities.SequenceEqual(other.Capabilities)&&ExternalSources.SequenceEqual(other.ExternalSources);
    internal void Validate()
    {
        CadGuard.Id(new DocumentId(DocumentId));CadGuard.Id(new DocumentStateId(StateId));
        if(string.IsNullOrWhiteSpace(WriterVersion)||WriterVersion.Length>64||Capabilities.IsDefault||Capabilities.Length>4096||
            Capabilities.Any(c=>string.IsNullOrWhiteSpace(c)||c.Length>256)||ExternalSources.IsDefault||ExternalSources.Length>4096)
            throw CadMessage.Failure("IO.InvalidDocumentIdentity","Invalid document identity.");
        foreach(var source in ExternalSources)source.Validate();
    }
}
/// <summary>A frozen external part source recorded in the document; <paramref name="FileName"/> is only a label.</summary>
public sealed record VaultDocumentSource(Guid DocumentId,Guid StateId,string Sha256,string FileName,int Parts)
{
    internal void Validate()
    {
        if(DocumentId==Guid.Empty||StateId==Guid.Empty||!VaultText.IsHash(Sha256)||FileName is null||FileName.Length>260||Parts is <1 or >4096)
            throw CadMessage.Failure("IO.InvalidExternalSource","Invalid external source.");
    }
}

internal static class VaultText
{
    public static string Author(string? value)
    {
        value=value?.Trim()??"";
        if(value.Length is 0 or >128||value.Any(char.IsControl))throw CadMessage.Failure("IO.AuthorName1128Characters","An author name of 1–128 characters without control characters is required.");
        return value;
    }
    public static string Comment(string? value,bool required=false)
    {
        value=value?.Trim()??"";
        if(value.Length>4000||value.Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')))throw CadMessage.Failure("IO.CommentMost4000CharactersNo","A comment has at most 4000 characters and no control characters.");
        if(required&&value.Length==0)throw CadMessage.Failure("IO.ReasonRequired","A reason is required.");
        return value;
    }
    private static readonly char[] Forbidden=['<','>',':','"','/','\\','|','?','*'];
    /// <summary>An item name is one portable file name: the same rules on every system that shares the folder.</summary>
    public static string ItemName(string? value)
    {
        value??="";
        var stem=value.Split('.')[0].TrimEnd().ToUpperInvariant();
        if(value.Length is 0 or >200||value!=value.Trim()||value.EndsWith('.')||value.IndexOfAny(Forbidden)>=0||value.Any(char.IsControl)||
            stem is "CON" or "PRN" or "AUX" or "NUL" or ""||stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&char.IsAsciiDigit(stem[3]))
            throw CadMessage.Failure("IO.ItemNameNotPortableFile","The item name is not a portable file name of 1–200 characters.");
        return value;
    }
    public static bool IsHash(string? value)=>value is {Length:64}&&value.All(c=>c is >='0' and <='9' or >='a' and <='f');
    /// <summary>The holder is the name people typed; there are no accounts, so case is not significant.</summary>
    public static bool SameHolder(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    public static bool IsDocument(string name)=>Path.GetExtension(name).Equals(".cadoryx",StringComparison.OrdinalIgnoreCase);
}
