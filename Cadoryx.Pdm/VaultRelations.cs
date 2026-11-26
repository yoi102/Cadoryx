using Cadoryx.Db;

namespace Cadoryx.Pdm;

/// <summary>What a version contains and where it is used. A link stored in a .cadoryx file names the SHA-256 of the exact source
/// file, so it is matched only with a version holding those bytes; the other links are the ones people declared.</summary>
public static class VaultRelations
{
    public const int MaxDepth=64;
    /// <summary>The links of one version; with <paramref name="recursive"/> also the links of everything it uses.</summary>
    public static IReadOnlyList<VaultLink> Contains(VaultSnapshot vault,Guid itemId,int version,bool recursive=false)=>
        Walk(vault,new(itemId,version),recursive,at=>Direct(vault,at),l=>l.To);
    /// <summary>The versions that link to this one; with <paramref name="recursive"/> also whatever uses those.</summary>
    public static IReadOnlyList<VaultLink> WhereUsed(VaultSnapshot vault,Guid itemId,int version,bool recursive=false)
    {
        // One pass over the vault, then look-ups.
        var users=vault.Items.Values.SelectMany(i=>i.Versions.SelectMany(v=>Direct(vault,new(i.Id,v.Number)))).Where(l=>l.To is not null).ToLookup(l=>l.To!.Value);
        return Walk(vault,new(itemId,version),recursive,at=>users[at],l=>l.From);
    }
    private static List<VaultLink> Walk(VaultSnapshot vault,VaultVersionRef start,bool recursive,
        Func<VaultVersionRef,IEnumerable<VaultLink>> links,Func<VaultLink,VaultVersionRef?> next)
    {
        vault.Item(start.ItemId).Version(start.Version);
        var result=new List<VaultLink>();var seen=new HashSet<VaultVersionRef>{start};var level=new List<VaultVersionRef>{start};
        for(int depth=1;level.Count>0;depth++)
        {
            if(depth>MaxDepth)throw CadMessage.Failure("IO.RelationsNestedDeeper",$"The relations are nested deeper than {MaxDepth}.",MaxDepth);
            var following=new List<VaultVersionRef>();
            foreach(var at in level)
                foreach(var link in links(at))
                {
                    if(result.Count>=vault.Limits.MaxLinks)throw CadMessage.Failure("IO.RelationQueryExceedsLimit","The relation query exceeds its limit.");
                    result.Add(link with{Depth=depth});
                    if(recursive&&link.Kind==VaultRelationKind.Uses&&next(link) is {} to&&seen.Add(to))following.Add(to);
                }
            level=following;
        }
        return result;
    }
    private static IEnumerable<VaultLink> Direct(VaultSnapshot vault,VaultVersionRef from)
    {
        var version=vault.Item(from.ItemId).Version(from.Version);
        if(version.Document is {} document)
            foreach(var source in document.ExternalSources)
            {
                var matches=vault.Contents.GetValueOrDefault(source.Sha256,[]).Where(m=>vault.Item(m.ItemId).Version(m.Version).Document?.DocumentId==source.DocumentId).ToArray();
                if(matches.Length==0)yield return new(VaultRelationKind.Uses,VaultLinkOrigin.Document,from,null,VaultLinkStatus.NotInVault,1,source.FileName,source.Sha256);
                foreach(var match in matches)
                    yield return new(VaultRelationKind.Uses,VaultLinkOrigin.Document,from,match,matches.Length==1?VaultLinkStatus.Resolved:VaultLinkStatus.SeveralMatches,1,source.FileName,source.Sha256);
            }
        foreach(var relation in version.Relations)
            yield return new(relation.Kind,VaultLinkOrigin.Declared,from,relation.Target,VaultLinkStatus.Resolved,1);
    }
    internal static bool Reaches(VaultSnapshot vault,VaultVersionRef from,VaultVersionRef to,VaultRelationKind kind)
    {
        var seen=new HashSet<VaultVersionRef>();var open=new Stack<VaultVersionRef>([from]);
        while(open.TryPop(out var at))
        {
            if(at==to)return true;
            if(!seen.Add(at))continue;
            foreach(var link in Direct(vault,at))if(link.Kind==kind&&link.To is {} next)open.Push(next);
        }
        return false;
    }
}
