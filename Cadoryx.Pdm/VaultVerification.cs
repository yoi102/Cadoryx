using System.Collections.Immutable;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Pdm;

public sealed partial class VaultStore
{
    /// <summary>Reads every record and the bytes of every version again and reports what does not match. Changes nothing.</summary>
    public Task<VaultVerification> VerifyAsync(CancellationToken token=default)=>Task.Run(async()=>
    {
        var issues=ImmutableArray.CreateBuilder<VaultIssue>();
        void Add(string code,VaultIssueSeverity severity,string message,string? path=null)=>issues.Add(new(code,severity,message,path));
        VaultSnapshot vault;string[] records,contents,staged;long headCount=-1;
        // The file lists and the records are taken together, then writers may go on: what is listed no longer changes.
        using(Acquire(token))
        {
            try{vault=ReadAll(null,token);}
            catch(VaultDamagedException e){return new VaultVerification([..e.Issues],0,0,0,0);}
            if(vault.Damage.IsEmpty)headCount=ReadHead().Count;
            records=Files(JournalFolder);contents=Files(ContentFolder);staged=Files(StagingFolder);
            foreach(var entry in Directory.EnumerateFileSystemEntries(Root))
                if(Path.GetFileName(entry) is not (ManifestFile or HeadFile or LockFile or JournalFolder or ContentFolder or StagingFolder))
                    Add("VAULT.UNKNOWN_FILE",VaultIssueSeverity.Warning,"The file does not belong to the vault.",Path.GetFileName(entry));
        }
        issues.AddRange(vault.Damage);
        lock(gate)
        {
            // A record that was changed after this process had read it.
            if(cached is {} known&&vault.Damage.IsEmpty&&(known.RecordCount>vault.RecordCount||known.Hashes.Where((h,i)=>vault.Hashes[i]!=h).Any()))
                Add("VAULT.JOURNAL_REPLACED",VaultIssueSeverity.Error,"The journal is not the one that was read before.",JournalFolder);
        }
        if(headCount>=0&&headCount<vault.RecordCount)
            Add("VAULT.HEAD_BEHIND",headCount==vault.RecordCount-1?VaultIssueSeverity.Info:VaultIssueSeverity.Warning,$"The head file names record {headCount}, the journal has {vault.RecordCount}; the next change completes it.",HeadFile);
        var expected=Enumerable.Range(1,(int)vault.RecordCount).Select(i=>RecordName(i)).ToHashSet(StringComparer.Ordinal);
        foreach(var name in records.Where(r=>!expected.Contains(r)))
            Add(vault.Damage.IsEmpty?"VAULT.RECORD_STRAY":"VAULT.RECORD_UNREAD",vault.Damage.IsEmpty?VaultIssueSeverity.Error:VaultIssueSeverity.Warning,
                vault.Damage.IsEmpty?"The record does not continue the journal.":"The record follows a damaged one and was not read.",name);
        long bytes=0;
        foreach(var (hash,users) in vault.Contents.OrderBy(c=>c.Key,StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var item=vault.Item(users[0].ItemId);var version=item.Version(users[0].Version);
            var names=string.Join(", ",users.Take(3).Select(u=>$"{vault.Item(u.ItemId).Name} version {u.Version}"))+(users.Length>3?"…":"");
            VaultIssue? issue;
            try{issue=ContentIssue(hash,version.Length,token);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){issue=new("VAULT.CONTENT_UNREADABLE",VaultIssueSeverity.Error,e.Message,ContentName(hash));}
            if(issue is not null){issues.Add(issue with{Message=$"{names}: {issue.Message}"});continue;}
            bytes+=version.Length;
            if(version.Document is null)continue;
            try
            {
                if(!VaultDocument.From(await identities.ReadIdentityAsync(ContentPath(hash),token).ConfigureAwait(false)).Same(version.Document))
                    Add("VAULT.IDENTITY",VaultIssueSeverity.Error,$"{names}: the recorded document identity is not the one in the file.",ContentName(hash));
            }
            catch(Exception e) when(e is InvalidDataException or NotSupportedException or System.Text.Json.JsonException)
            {Add("VAULT.IDENTITY_UNREADABLE",VaultIssueSeverity.Warning,$"{names}: this version of Cadoryx cannot read the document: {e.Message}",ContentName(hash));}
        }
        var referenced=vault.Contents.Keys.Select(ContentName).ToHashSet(StringComparer.Ordinal);
        foreach(var name in contents.Where(c=>!referenced.Contains(c)))
            Add("VAULT.CONTENT_UNREFERENCED",VaultIssueSeverity.Warning,"No version read from the journal refers to this content.",name);
        foreach(var name in staged)Add("VAULT.STAGING",VaultIssueSeverity.Info,"An unfinished write of a running or interrupted process.",name);
        return new VaultVerification(issues.ToImmutable(),vault.Items.Count,vault.Items.Values.Sum(i=>i.Versions.Length),vault.RecordCount,bytes);
    },token);
    private string[] Files(string folder)=>[..Directory.EnumerateFiles(At(folder),"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})
        .Select(p=>Path.GetRelativePath(Root,p).Replace('\\','/')).Order(StringComparer.Ordinal)];
}
