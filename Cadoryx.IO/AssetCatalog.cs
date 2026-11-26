using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.IO;

internal static class AssetCatalog
{
    internal static IReadOnlyList<AssetEntry> Build(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var metadata=new Dictionary<AssetId,AssetFormat>();
        var geometryIds=new HashSet<AssetId>();
        foreach(var geometry in snapshot.ReferencedGeometry())
        {
            token.ThrowIfCancellationRequested();
            Add(geometry.AssetId,geometry.Format,false);
            if(geometry.Source is {} source)Add(source.ContextAssetId,source.Format,true);
            if(geometry.SerializedReferences is {} references)
            {
                geometryIds.Add(references.TableAssetId);
                using var lease=assets.Acquire(references.TableAssetId);var format=references.Format??AssetFormatPolicy.Inspect(lease.Content.Span);
                AssetFormatPolicy.RequireReferenceTable(format);
                if(metadata.TryGetValue(references.TableAssetId,out var old)&&old!=format)throw new CadMessage("IO.ConflictingReferenceTableRole","Conflicting reference-table role.").Corrupt();
                metadata[references.TableAssetId]=format;
                SerializedReferenceAssetPolicy.VerifyGeometry(geometry,assets);
            }
            if(geometry.SerializedOccurrences is {} occurrences)
            {
                geometryIds.Add(occurrences.TableAssetId);
                using var lease=assets.Acquire(occurrences.TableAssetId);var format=occurrences.Format??AssetFormatPolicy.Inspect(lease.Content.Span);
                AssetFormatPolicy.RequireOccurrenceTable(format);
                if(metadata.TryGetValue(occurrences.TableAssetId,out var old)&&old!=format)throw new CadMessage("IO.ConflictingOccurrenceTableRole","Conflicting occurrence-table role.").Corrupt();
                metadata[occurrences.TableAssetId]=format;SerializedOccurrenceAssetPolicy.VerifyGeometry(geometry,assets);
            }
        }
        foreach(var texture in snapshot.MaterialTextures())
        {
            token.ThrowIfCancellationRequested();texture.Validate();
            using var lease=assets.Acquire(texture.AssetId);CadTexturePayload.Verify(texture,lease.Content.Span);
            if(metadata.TryGetValue(texture.AssetId,out var old)&&old!=texture.Format)throw new CadMessage("IO.ConflictingTextureFormatAssetRole","Conflicting texture format or asset role.").Corrupt();
            metadata[texture.AssetId]=texture.Format;geometryIds.Add(texture.AssetId);
        }
        foreach(var id in snapshot.DrawingHistoryAssets())if(!metadata.ContainsKey(id))Add(id,null,false);
        void Add(AssetId id,AssetFormat? supplied,bool xde)
        {
            geometryIds.Add(id);
            if(supplied is null){using var lease=assets.Acquire(id);supplied=AssetFormatPolicy.Inspect(lease.Content.Span);}
            if(xde)AssetFormatPolicy.RequireXde(supplied);else AssetFormatPolicy.RequireBRep(supplied);
            if(metadata.TryGetValue(id,out var old)&&old!=supplied)throw new CadMessage("IO.ConflictingFormatProvenanceSameAsset","Conflicting format/provenance for the same asset.").Corrupt();
            metadata[id]=supplied;
        }
        var extensions=snapshot.Extensions.IsDefault?[]:snapshot.Extensions.Select(e=>e.PayloadAssetId).ToHashSet();
        var result=new List<AssetEntry>();
        foreach(var id in snapshot.ReferencedAssets().OrderBy(a=>a.Sha256,StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            if(extensions.Contains(id)&&!geometryIds.Contains(id)&&(snapshot.RetainedAssets.IsDefault||!snapshot.RetainedAssets.Contains(id)))continue;
            if(extensions.Count==0&&!geometryIds.Contains(id))throw new CadMessage("IO.RetainedAssetsRequireExtensionSection","Retained assets require an extension section.").Corrupt();
            using var lease=assets.Acquire(id);
            var format=metadata.GetValueOrDefault(id)??snapshot.RetainedAssetFormats?.GetValueOrDefault(id)??AssetFormat.Opaque;
            if(snapshot.RetainedAssetFormats?.TryGetValue(id,out var retained)==true&&retained!=format)
                throw new CadMessage("IO.RetainedFormatConflictsGeometryProvenance","Retained format conflicts with geometry provenance.").Corrupt();
            // Unknown extension payloads are copied, not decoded, even when they declare a future OCCT format.
            if(geometryIds.Contains(id))AssetFormatPolicy.VerifyPayload(format,lease.Content.Span);
            else format.Validate();
            result.Add(new(id,"assets/"+id.Sha256+".bin",lease.Content.Length,id.Sha256,format));
        }
        return result;
    }
}
