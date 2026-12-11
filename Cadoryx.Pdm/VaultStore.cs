using System.Collections.Immutable;
using System.Security.Cryptography;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Pdm;

/// <param name="LockWait">How long a change waits for another process before it gives up.</param>
/// <param name="RecordWait">How long a reader waits for a record the head file already names; null: 6 s on a network folder
/// (its clients may remember a missing file that long), no wait on a local one.</param>
public sealed record VaultOptions(TimeSpan? LockWait=null,TimeSpan? RecordWait=null,VaultLimits? Limits=null,TimeProvider? Clock=null);

/// <summary>
/// A version vault in one folder: cadoryx-vault.json (manifest), journal/ (one hashed, chained record per change), head.json (the
/// number and hash of the last record), content/ (file versions named by their SHA-256), staging/ (unfinished writes) and vault.lock
/// (held while one process writes). A change is made by the rename that publishes its record: everything it needs is on disk before,
/// and a crash leaves only unreferenced files behind. Damage is reported and never repaired.
/// </summary>
public sealed partial class VaultStore
{
    public const string ManifestFile="cadoryx-vault.json";
    private const string HeadFile="head.json",LockFile="vault.lock",JournalFolder="journal",ContentFolder="content",StagingFolder="staging";
    private readonly IDocumentIdentityReader identities;
    private readonly VaultLimits limits;
    private readonly TimeProvider clock;
    private readonly TimeSpan lockWait,recordWait;
    private readonly Lock gate=new();
    private VaultSnapshot? cached;
    public string Root { get; }
    /// <summary>Tests stop a change at a named point, as a crash would.</summary>
    internal Action<string>? Fault { get; set; }

    private VaultStore(string root,IDocumentIdentityReader identities,VaultOptions? options)
    {
        ArgumentNullException.ThrowIfNull(identities);
        if(string.IsNullOrWhiteSpace(root)||root.Length>4096||!Path.IsPathFullyQualified(root))throw CadMessage.Failure("IO.AbsoluteVaultFolderRequired","An absolute vault folder is required.");
        Root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));this.identities=identities;
        limits=options?.Limits??new();limits.Validate();clock=options?.Clock??TimeProvider.System;
        lockWait=options?.LockWait??TimeSpan.FromSeconds(10);
        recordWait=options?.RecordWait??(IsNetwork(Root)?TimeSpan.FromSeconds(6):TimeSpan.Zero);
        if(lockWait<TimeSpan.Zero||lockWait>TimeSpan.FromMinutes(10)||recordWait<TimeSpan.Zero||recordWait>TimeSpan.FromMinutes(1))
            throw CadMessage.Failure("IO.VaultWaitingTimeOutRange","The vault waiting time is out of range.");
    }
    private static bool IsNetwork(string root)
    {
        if(root.StartsWith(@"\\",StringComparison.Ordinal))return true;
        try{return new DriveInfo(Path.GetPathRoot(root)!).DriveType==DriveType.Network;}catch(Exception e) when(e is ArgumentException or IOException){return false;}
    }

    /// <summary>Makes a new vault in a missing or empty folder.</summary>
    public static Task<VaultStore> CreateAsync(string root,string author,IDocumentIdentityReader identities,VaultOptions? options=null,CancellationToken token=default)=>Task.Run(()=>
    {
        author=VaultText.Author(author);var store=new VaultStore(root,identities,options);
        Directory.CreateDirectory(store.Root);
        // What an interrupted creation leaves behind: no manifest, no record, no content.
        bool Leftover(string path)=>Path.GetFileName(path) is LockFile or HeadFile or JournalFolder or ContentFolder or StagingFolder&&
            (!Directory.Exists(path)||Path.GetFileName(path)==StagingFolder||!Directory.EnumerateFileSystemEntries(path).Any());
        if(Directory.EnumerateFileSystemEntries(store.Root).Any(p=>!Leftover(p)))throw CadMessage.Failure("IO.VaultCreatedEmptyFolder","A vault is created in an empty folder.");
        using(store.Acquire(token))
        {
            if(File.Exists(store.At(ManifestFile)))throw CadMessage.Failure("IO.FolderAlreadyHoldsVault","The folder already holds a vault.");
            foreach(var folder in new[]{JournalFolder,ContentFolder,StagingFolder})Directory.CreateDirectory(store.At(folder));
            var manifest=new VaultManifest(VaultManifest.FormatName,VaultManifest.CurrentSchema,Guid.NewGuid(),store.Now(),author,[VaultManifest.Capability]);
            var (bytes,hash)=VaultRecords.Encode(manifest);
            store.WriteHead(new VaultSnapshot(manifest,hash,store.limits));
            store.Publish(bytes,store.At(ManifestFile),false);
        }
        store.Load(token);return store;
    },token);

    /// <summary>Opens an existing vault. A damaged journal still opens, see <see cref="VaultSnapshot.Damage"/>.</summary>
    public static Task<VaultStore> OpenAsync(string root,IDocumentIdentityReader identities,VaultOptions? options=null,CancellationToken token=default)=>Task.Run(()=>
    {
        var store=new VaultStore(root,identities,options);
        if(!File.Exists(store.At(ManifestFile)))throw new CadMessage("IO.FolderHoldsNoCadoryxVault","The folder holds no Cadoryx vault.").As(t=>new FileNotFoundException(t,store.At(ManifestFile)));
        store.Load(token);return store;
    },token);

    /// <summary>The current content of the vault. Records read before are not read again; <see cref="VerifyAsync"/> reads everything.</summary>
    public Task<VaultSnapshot> ReadAsync(CancellationToken token=default)=>Task.Run(()=>Load(token),token);

    /// <summary>Adds a file as a new item with version 1.</summary>
    public Task<VaultChangeReceipt> AddAsync(string path,string author,string? comment=null,string? name=null,CancellationToken token=default)=>Task.Run(async()=>
    {
        author=VaultText.Author(author);var text=VaultText.Comment(comment);path=Outside(path);name=VaultText.ItemName(name??Path.GetFileName(path));
        if(!Path.GetExtension(name).Equals(Path.GetExtension(path),StringComparison.OrdinalIgnoreCase))throw CadMessage.Failure("IO.ItemNameNeedsExtensionFile","The item name needs the extension of the file.");
        Load(token).RequireSound();
        return await StoreAsync(path,name,(s,content)=>(new ItemAdded(Guid.NewGuid(),name,content with{Number=1,Comment=text}){Author=author}),token).ConfigureAwait(false);
    },token);

    /// <summary>Locks the latest version for <paramref name="author"/> and, when a path is given, writes the file to work on there.</summary>
    public Task<VaultCheckOutReceipt> CheckOutAsync(Guid itemId,string author,string? workingPath=null,bool overwrite=false,CancellationToken token=default)=>Task.Run(()=>
    {
        author=VaultText.Author(author);var vault=Load(token);vault.RequireSound();
        var item=vault.Item(itemId);VaultSnapshot.RequireFree(item,author);var number=item.Latest.Number;
        // The verified copy is made before the lock, so a full disk or a refused target leaves no lock behind.
        var copy=workingPath is null?null:Prepare(item,number,workingPath,overwrite,token);
        try
        {
            vault=Commit(_=>new CheckedOut(itemId,number){Author=author},token);
            try{return new VaultCheckOutReceipt(vault.Item(itemId),copy?.Publish());}
            catch{Commit(_=>new CheckOutCancelled(itemId){Author=author},CancellationToken.None);throw;}
        }
        finally{copy?.Dispose();}
    },token);

    /// <summary>Stores the changed working file as the next version and ends the check-out. <paramref name="baseVersion"/> is the
    /// version the file was made from; when it is not given, it is the one that was checked out.</summary>
    public Task<VaultChangeReceipt> CheckInAsync(Guid itemId,string path,string author,string? comment=null,int? baseVersion=null,CancellationToken token=default)=>Task.Run(async()=>
    {
        author=VaultText.Author(author);var text=VaultText.Comment(comment);path=Outside(path);
        var vault=Load(token);vault.RequireSound();var item=vault.Item(itemId);Check(item);
        if(!Path.GetExtension(item.Name).Equals(Path.GetExtension(path),StringComparison.OrdinalIgnoreCase))throw CadMessage.Failure("IO.FileNeedsExtensionItem","The file needs the extension of the item.");
        void Check(VaultItem i){VaultSnapshot.RequireLock(i,author);VaultSnapshot.RequireBase(i,baseVersion??i.Lock!.BaseVersion);}
        return await StoreAsync(path,item.Name,(s,content)=>
        {
            var now=s.Item(itemId);Check(now);
            return new VersionAdded(itemId,content with{Number=now.Latest.Number+1,Comment=text}){Author=author};
        },token).ConfigureAwait(false);
    },token);

    public Task<VaultItem> CancelCheckOutAsync(Guid itemId,string author,CancellationToken token=default)=>Task.Run(()=>
    {author=VaultText.Author(author);return Commit(_=>new CheckOutCancelled(itemId){Author=author},token).Item(itemId);},token);

    /// <summary>Ends the check-out of another person. The person doing it, the holder and the reason are recorded.</summary>
    public Task<VaultItem> ReleaseLockAsync(Guid itemId,string holder,string administrator,string reason,CancellationToken token=default)=>Task.Run(()=>
    {
        administrator=VaultText.Author(administrator);var text=VaultText.Comment(reason,true);
        return Commit(_=>new LockReleased(itemId,holder,text){Author=administrator},token).Item(itemId);
    },token);

    public Task<VaultChangeReceipt> SetStateAsync(Guid itemId,int version,VaultVersionState state,string author,string? comment=null,CancellationToken token=default)=>Task.Run(()=>
    {
        author=VaultText.Author(author);var text=VaultText.Comment(comment);
        var vault=Commit(s=>new StateChanged(itemId,version,s.Item(itemId).Version(version).State,state,text){Author=author},token);
        var item=vault.Item(itemId);var notes=ImmutableArray.CreateBuilder<string>();
        if(state==VaultVersionState.Released)
            foreach(var link in VaultRelations.Contains(vault,itemId,version).Where(l=>l.Kind==VaultRelationKind.Uses))
                if(link.To is not {} to)notes.Add($"Uses {link.SourceName}, whose exact bytes are not in the vault.");
                else if(vault.Item(to.ItemId).Version(to.Version) is {State:not VaultVersionState.Released} used)notes.Add($"Uses {vault.Item(to.ItemId).Name} version {to.Version}, which is {used.State}.");
        return new VaultChangeReceipt(item,item.Version(version),notes.ToImmutable());
    },token);

    /// <summary>Declares that a version in work uses, draws or was exported from one exact other version.</summary>
    public Task<VaultItem> AddRelationAsync(VaultVersionRef from,VaultRelationKind kind,VaultVersionRef to,string author,CancellationToken token=default)=>Task.Run(()=>
    {author=VaultText.Author(author);return Commit(_=>new RelationAdded(from.ItemId,from.Version,kind,to.ItemId,to.Version){Author=author},token).Item(from.ItemId);},token);
    public Task<VaultItem> RemoveRelationAsync(VaultVersionRef from,VaultRelationKind kind,VaultVersionRef to,string author,CancellationToken token=default)=>Task.Run(()=>
    {author=VaultText.Author(author);return Commit(_=>new RelationRemoved(from.ItemId,from.Version,kind,to.ItemId,to.Version){Author=author},token).Item(from.ItemId);},token);

    /// <summary>Writes a version to a file after checking its length and hash. An existing file with the same bytes is kept; a
    /// different one is replaced only with <paramref name="overwrite"/>. No lock is taken.</summary>
    public Task<VaultFileReceipt> GetAsync(Guid itemId,int version,string path,bool overwrite=false,CancellationToken token=default)=>Task.Run(()=>
    {
        using var copy=Prepare(Load(token).Item(itemId),version,path,overwrite,token);return copy.Publish();
    },token);

    private async Task<VaultChangeReceipt> StoreAsync(string path,string name,Func<VaultSnapshot,VaultContent,VaultEvent> build,CancellationToken token)
    {
        var temp=Staged();
        try
        {
            string hash;long length=0;
            // No other program may change the file while it is copied; the identity is read from the copied bytes.
            using(var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1<<16,FileOptions.SequentialScan))
            using(var target=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                if(source.Length>limits.MaxFileBytes)throw CadMessage.Failure("IO.FileLargerBytes",$"The file is larger than {limits.MaxFileBytes} bytes.",limits.MaxFileBytes);
                var buffer=new byte[1<<16];int count;
                while((count=source.Read(buffer))>0)
                {
                    token.ThrowIfCancellationRequested();
                    if((length+=count)>limits.MaxFileBytes)throw CadMessage.Failure("IO.FileLargerBytes",$"The file is larger than {limits.MaxFileBytes} bytes.",limits.MaxFileBytes);
                    sha.AppendData(buffer,0,count);target.Write(buffer,0,count);
                }
                target.Flush(true);hash=Convert.ToHexStringLower(sha.GetHashAndReset());
            }
            VaultDocument? document=null;
            if(VaultText.IsDocument(name))
                try{document=VaultDocument.From(await identities.ReadIdentityAsync(temp,token).ConfigureAwait(false));}
                catch(Exception e) when(e is InvalidDataException or NotSupportedException or System.Text.Json.JsonException)
                {throw CadMessage.Failure("IO.NotReadableCadoryxDocument",$"{Path.GetFileName(path)} is not a readable .cadoryx document: {e.Message}",Path.GetFileName(path),VaultRefusals.Reason(e));}
            Fault?.Invoke("content-staged");
            Guid itemId=default;
            var vault=Commit(s=>
            {
                var change=build(s,new(0,"",hash,length,document));itemId=change.ItemId;
                // The rules are checked before the content is published, so a refused change leaves nothing behind.
                s.Apply(Complete(s,change),"");
                PublishContent(s,temp,hash,length);Fault?.Invoke("content-published");
                return change;
            },token);
            var item=vault.Item(itemId);
            return new(item,item.Latest,Notes(vault,item));
        }
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private static ImmutableArray<string> Notes(VaultSnapshot vault,VaultItem item)
    {
        var notes=ImmutableArray.CreateBuilder<string>();var latest=item.Latest;
        if(item.Versions.FirstOrDefault(v=>v.Number<latest.Number&&v.Sha256==latest.Sha256) is {} older)notes.Add($"The bytes equal version {older.Number}.");
        if(latest.Document is {} document)
        {
            foreach(var other in vault.Items.Values.Where(i=>i.Id!=item.Id&&i.Versions.Any(v=>v.Document?.DocumentId==document.DocumentId)))
                notes.Add($"{other.Name} holds the same document identity.");
            foreach(var link in VaultRelations.Contains(vault,item.Id,latest.Number).Where(l=>l.To is null))
                notes.Add($"The exact bytes of the external source {link.SourceName} are not in the vault.");
        }
        return notes.ToImmutable();
    }

    private void PublishContent(VaultSnapshot vault,string temp,string hash,long length)
    {
        var path=ContentPath(hash);
        if(File.Exists(path))
        {
            if(ContentIssue(hash,length,CancellationToken.None) is {} issue)throw new VaultDamagedException([issue]);
            return;
        }
        if(vault.Contents.ContainsKey(hash))throw new VaultDamagedException([ContentIssue(hash,length,CancellationToken.None)!]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.Move(temp,path);
    }

    /// <summary>One change: lock, read, check, publish the record, then move the head. The record is the change; if the head cannot
    /// be written the next writer does it.</summary>
    private VaultSnapshot Commit(Func<VaultSnapshot,VaultEvent> build,CancellationToken token)
    {
        using var held=Acquire(token);
        var vault=Load(token);vault.RequireSound();
        if(ReadHead().Count<vault.RecordCount)WriteHead(vault);
        token.ThrowIfCancellationRequested();
        var change=Complete(vault,build(vault));
        var next=vault.Apply(change,"");var (bytes,hash)=VaultRecords.Encode(change);next=next.WithHead(hash);
        if(bytes.Length>limits.MaxRecordBytes)throw CadMessage.Failure("IO.RecordExceedsSizeLimit","The record exceeds its size limit.");
        Publish(bytes,RecordPath(change.Sequence),false);
        lock(gate)cached=next;
        Fault?.Invoke("record-published");
        try{WriteHead(next);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        return next;
    }
    private VaultEvent Complete(VaultSnapshot vault,VaultEvent change)=>
        change with{VaultId=vault.Manifest.Id,Sequence=vault.RecordCount+1,Previous=vault.HeadHash,TimeUtc=Now()};
    private DateTimeOffset Now()=>clock.GetUtcNow().ToUniversalTime();

    private FileStream Acquire(CancellationToken token)
    {
        var start=Environment.TickCount64;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            // The lock ends with the process, so a crash never leaves it behind.
            try{return new FileStream(At(LockFile),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1);}
            catch(IOException e) when(IsSharing(e))
            {if(Environment.TickCount64-start>=lockWait.TotalMilliseconds)throw new VaultBusyException(lockWait,e);}
            Thread.Sleep(Random.Shared.Next(10,40));
        }
    }
    private static bool IsSharing(IOException e)=>(e.HResult&0xFFFF) is 32 or 33;

    private VaultSnapshot Load(CancellationToken token)
    {
        lock(gate)
        {
            var result=ReadAll(cached,token);
            // Damage is looked at again on the next read: a file may have been restored.
            if(result.Damage.IsEmpty)cached=result;
            return result;
        }
    }
    private VaultSnapshot ReadAll(VaultSnapshot? known,CancellationToken token)
    {
        var (manifest,manifestHash)=ReadManifest();
        var vault=known??new VaultSnapshot(manifest,manifestHash,limits);
        if(vault.Hashes[0]!=manifestHash)throw new VaultDamagedException([new("VAULT.MANIFEST",VaultIssueSeverity.Error,"The manifest changed since the vault was opened.",ManifestFile)]);
        if(known is {RecordCount:>0}&&!File.Exists(RecordPath(known.RecordCount)))
            return known.WithDamage([new("VAULT.JOURNAL_REPLACED",VaultIssueSeverity.Error,"A record that was read before is gone.",RecordName(known.RecordCount))]);
        VaultHead head;
        try{head=ReadHead();}
        catch(Exception e) when(e is InvalidDataException or FileNotFoundException or DirectoryNotFoundException)
        {return Folded(vault,long.MaxValue,token).WithDamage([new("VAULT.HEAD",VaultIssueSeverity.Error,"The head file is missing or damaged: "+e.Message,HeadFile)]);}
        var start=Environment.TickCount64;
        while(true)
        {
            vault=Folded(vault,long.MaxValue,token);
            if(!vault.Damage.IsEmpty||vault.RecordCount>=head.Count)break;
            if(Environment.TickCount64-start>=recordWait.TotalMilliseconds)
                return vault.WithDamage([new("VAULT.RECORD_MISSING",VaultIssueSeverity.Error,$"Record {vault.RecordCount+1} of {head.Count} is missing.",RecordName(vault.RecordCount+1))]);
            token.ThrowIfCancellationRequested();Thread.Sleep(100);
        }
        if(vault.Damage.IsEmpty)
        {
            if(head.VaultId!=manifest.Id||vault.Hashes[(int)head.Count]!=head.Hash)
                return vault.WithDamage([new("VAULT.HEAD",VaultIssueSeverity.Error,"The head file does not match the journal.",HeadFile)]);
        }
        return vault;
    }
    private VaultSnapshot Folded(VaultSnapshot vault,long limit,CancellationToken token)
    {
        while(vault.RecordCount<limit)
        {
            token.ThrowIfCancellationRequested();
            var sequence=vault.RecordCount+1;var path=RecordPath(sequence);
            if(!File.Exists(path))return vault;
            try
            {
                var (change,hash)=VaultRecords.Decode<VaultEvent>(ReadBounded(path,limits.MaxRecordBytes));
                vault=vault.Apply(change,hash);
            }
            catch(Exception e) when(e is InvalidDataException or CadValidationException)
            {return vault.WithDamage([new("VAULT.RECORD",VaultIssueSeverity.Error,$"Record {sequence} is damaged: {e.Message}",RecordName(sequence))]);}
        }
        return vault;
    }
    private (VaultManifest Manifest,string Hash) ReadManifest()
    {
        VaultManifest manifest;string hash;
        try{(manifest,hash)=VaultRecords.Decode<VaultManifest>(ReadBounded(At(ManifestFile),65536));}
        catch(InvalidDataException e){throw new VaultDamagedException([new("VAULT.MANIFEST",VaultIssueSeverity.Error,"The manifest is damaged: "+e.Message,ManifestFile)]);}
        catch(FileNotFoundException){throw new VaultDamagedException([new("VAULT.MANIFEST",VaultIssueSeverity.Error,"The manifest is missing.",ManifestFile)]);}
        if(manifest.Format!=VaultManifest.FormatName)throw new CadMessage("IO.FolderNotHoldCadoryxVault","The folder does not hold a Cadoryx vault.").Unsupported();
        if(manifest.SchemaVersion!=VaultManifest.CurrentSchema||manifest.RequiredCapabilities.IsDefault||manifest.RequiredCapabilities.Except([VaultManifest.Capability]).Any())
            throw new CadMessage("IO.VaultSchemaCapabilitiesVersionNot",$"The vault has schema {manifest.SchemaVersion} or capabilities this version does not know.",manifest.SchemaVersion).Unsupported();
        if(manifest.Id==Guid.Empty||!manifest.RequiredCapabilities.Contains(VaultManifest.Capability))
            throw new VaultDamagedException([new("VAULT.MANIFEST",VaultIssueSeverity.Error,"The manifest has no identity or does not declare its capability.",ManifestFile)]);
        foreach(var folder in new[]{JournalFolder,ContentFolder,StagingFolder})
            if(!Directory.Exists(At(folder))||(File.GetAttributes(At(folder))&FileAttributes.ReparsePoint)!=0)
                throw new VaultDamagedException([new("VAULT.FOLDER",VaultIssueSeverity.Error,$"The folder {folder} is missing or is a link.",folder)]);
        return (manifest,hash);
    }
    private VaultHead ReadHead()
    {
        var head=VaultRecords.Decode<VaultHead>(ReadBounded(At(HeadFile),4096)).Value;
        return head.Count>=0&&head.Count<=limits.MaxRecords&&VaultText.IsHash(head.Hash)?head:throw new CadMessage("IO.InvalidHead","Invalid head.").Corrupt();
    }
    private void WriteHead(VaultSnapshot vault)=>Publish(VaultRecords.Encode(new VaultHead(vault.Manifest.Id,vault.RecordCount,vault.HeadHash)).Bytes,At(HeadFile),true);

    private void Publish(byte[] bytes,string path,bool replace)
    {
        var temp=Staged();
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes);stream.Flush(true);}
            // A reader may have the old head open for a moment.
            for(int attempt=0;;attempt++)
                try{File.Move(temp,path,replace);return;}
                catch(Exception e) when(replace&&attempt<40&&e is IOException or UnauthorizedAccessException&&File.Exists(temp)){Thread.Sleep(25);}
        }
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private static byte[] ReadBounded(string path,int limit)
    {
        for(int attempt=0;;attempt++)
            try
            {
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(stream.Length>limit)throw new CadMessage("IO.RecordExceedsSizeLimit","The record exceeds its size limit.").Corrupt();
                var bytes=new byte[stream.Length];stream.ReadExactly(bytes);return bytes;
            }
            catch(EndOfStreamException e){throw new CadMessage("IO.TruncatedRecord","Truncated record.").Corrupt(e);}
            catch(IOException e) when(attempt<40&&IsSharing(e)){Thread.Sleep(25);}
            catch(UnauthorizedAccessException) when(attempt<40&&!Directory.Exists(path)){Thread.Sleep(25);}
    }

    private sealed class PreparedCopy(VaultFileReceipt receipt,string? temp,bool replace):IDisposable
    {
        public VaultFileReceipt Publish(){if(temp is not null)File.Move(temp,receipt.Path,replace);return receipt;}
        public void Dispose(){if(temp is not null&&File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private PreparedCopy Prepare(VaultItem item,int number,string path,bool overwrite,CancellationToken token)
    {
        path=Outside(path);var version=item.Version(number);
        if(Directory.Exists(path))throw CadMessage.Failure("IO.OutputPathFolder","The output path is a folder.");
        bool exists=File.Exists(path);
        if(exists)
        {
            if(new FileInfo(path).Length==version.Length&&HashOf(path,token)==version.Sha256)
                return new(new(path,item.Id,number,version.Sha256,version.Length,true),null,false);
            if(!overwrite)throw new CadMessage("IO.DifferentFileExistsOutputPath","A different file exists at the output path; replacement was not requested.").As(t=>new IOException(t));
        }
        var directory=Path.GetDirectoryName(path)!;Directory.CreateDirectory(directory);
        var temp=Path.Combine(directory,".cadoryx-vault-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            var content=ContentPath(version.Sha256);
            if(!File.Exists(content))throw new VaultDamagedException([ContentIssue(version.Sha256,version.Length,token)!]);
            string hash;long length=0;
            using(var source=new FileStream(content,FileMode.Open,FileAccess.Read,FileShare.Read,1<<16,FileOptions.SequentialScan))
            using(var target=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer=new byte[1<<16];int count;
                while((count=source.Read(buffer))>0&&length<=version.Length){token.ThrowIfCancellationRequested();length+=count;sha.AppendData(buffer,0,count);target.Write(buffer,0,count);}
                target.Flush(true);hash=Convert.ToHexStringLower(sha.GetHashAndReset());
            }
            if(length!=version.Length||hash!=version.Sha256)
                throw new VaultDamagedException([new("VAULT.CONTENT_DAMAGED",VaultIssueSeverity.Error,$"The stored content of {item.Name} version {number} does not match its hash.",ContentName(version.Sha256))]);
            return new(new(path,item.Id,number,hash,length,false),temp,overwrite||exists);
        }
        catch{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}throw;}
    }
    private VaultIssue? ContentIssue(string hash,long length,CancellationToken token)
    {
        var info=new FileInfo(ContentPath(hash));
        if(!info.Exists)return new("VAULT.CONTENT_MISSING",VaultIssueSeverity.Error,"Stored content is missing.",ContentName(hash));
        if(info.Length!=length||HashOf(info.FullName,token)!=hash)return new("VAULT.CONTENT_DAMAGED",VaultIssueSeverity.Error,"Stored content does not match its hash.",ContentName(hash));
        return null;
    }
    private static string HashOf(string path,CancellationToken token)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1<<16,FileOptions.SequentialScan);using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=new byte[1<<16];int count;
        while((count=stream.Read(buffer))>0){token.ThrowIfCancellationRequested();sha.AppendData(buffer,0,count);}
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }
    /// <summary>Working files live outside the vault folder.</summary>
    private string Outside(string? path)
    {
        if(string.IsNullOrWhiteSpace(path)||path.Length>4096||!Path.IsPathFullyQualified(path))throw CadMessage.Failure("IO.AbsoluteFilePathRequired","An absolute file path is required.");
        path=Path.GetFullPath(path);
        if((path+Path.DirectorySeparatorChar).StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw CadMessage.Failure("IO.WorkingFilesCannotInsideVault","Working files cannot be inside the vault folder.");
        return path;
    }
    private string At(string name)=>Path.Combine(Root,name);
    private string Staged()=>Path.Combine(Root,StagingFolder,Guid.NewGuid().ToString("N")+".tmp");
    private static string RecordName(long sequence)=>JournalFolder+"/"+sequence.ToString("D9",System.Globalization.CultureInfo.InvariantCulture)+".json";
    private static string ContentName(string hash)=>ContentFolder+"/"+hash[..2]+"/"+hash;
    private string RecordPath(long sequence)=>At(RecordName(sequence).Replace('/',Path.DirectorySeparatorChar));
    private string ContentPath(string hash)=>At(ContentName(hash).Replace('/',Path.DirectorySeparatorChar));
}
