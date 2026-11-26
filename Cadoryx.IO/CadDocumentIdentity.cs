using System.Collections.Immutable;
using System.IO.Compression;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.IO;

public sealed partial class CadDocumentStorage:IDocumentIdentityReader
{
    /// <summary>The identity declared by the file, after the stored hash of every section and asset was checked. Sections are not
    /// decoded except the external part table, so this is not a proof that the document opens.</summary>
    public async Task<DocumentIdentity> ReadIdentityAsync(string path,CancellationToken cancellationToken=default)
    {
        using var stream=File.OpenRead(path);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        var entries=ValidateEntries(zip);var manifest=await ManifestAsync(entries,cancellationToken).ConfigureAwait(false);
        var external=ImmutableArray<DocumentExternalSource>.Empty;
        foreach(var section in manifest.Sections)
        {
            if(!KnownSections.Contains(section.Kind)&&section.Required)throw new CadMessage("IO.RequiredSectionUnsupported",$"Required section {section.Kind} is unsupported.",section.Kind).Unsupported();
            var bytes=await ReadVerified(entries,section.Path,section.Length,section.Sha256,limits.MaxJsonBytes,cancellationToken).ConfigureAwait(false);
            if(section.Kind=="document"&&Payload(section,bytes).Format==CadSectionMigrationRegistry.CurrentFormats["document"])
            {
                var document=Decode<DocumentSection>(Payload(section,bytes));
                if(document.Id!=manifest.DocumentId||document.StateId!=manifest.StateId)throw new CadMessage("IO.ManifestDocumentIdentityMismatch","Manifest/document identity mismatch.").Corrupt();
            }
            if(section.Kind=="external-parts")
            {
                if(Payload(section,bytes).Format!=CadSectionMigrationRegistry.CurrentFormats["external-parts"])
                    throw new CadMessage("IO.UnsupportedExternalPartTableVersion",$"Unsupported external part table version {section.SchemaVersion}.",section.SchemaVersion).Unsupported();
                external=Sources(Malformed(()=>MessagePackSections.DecodeExternalParts(bytes)).Values);
            }
        }
        foreach(var asset in manifest.Assets)
            await VerifyStream(entries,asset.Path,asset.Length,asset.Sha256,limits.MaxAssetBytes,cancellationToken).ConfigureAwait(false);
        return new(manifest.DocumentId,manifest.StateId,manifest.ApplicationVersion,
            [..manifest.RequiredCapabilities.Order(StringComparer.Ordinal)],external);
    }
    private static ImmutableArray<DocumentExternalSource> Sources(IEnumerable<ExternalPartLink> links)
    {
        var all=links.ToArray();foreach(var link in all)link.Validate();
        return [..all.GroupBy(l=>(l.SourceDocumentId,l.SourceStateId,Sha:l.SourceSha256.ToLowerInvariant()))
            .Select(g=>new DocumentExternalSource(g.Key.SourceDocumentId,g.Key.SourceStateId,g.Key.Sha,
                FileLabel(g.OrderBy(l=>l.TargetPartId.Value).First().SourcePath),g.Count()))
            .OrderBy(s=>s.Sha256,StringComparer.Ordinal).ThenBy(s=>s.DocumentId.Value)];
    }
    // The recorded folder belongs to another machine or user; only the file name is kept.
    private static string FileLabel(string path)
    {
        var name=path[(path.LastIndexOfAny(['/','\\',':'])+1)..];
        return new string(name.Where(c=>!char.IsControl(c)).Take(260).ToArray());
    }
}
