using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>
    /// Exploded view, 0 (assembled) to 1: each top-level component moves away from the assembly centre by its own
    /// distance from it. Display only: the model, its history and its saved placements do not change.
    /// </summary>
    [ObservableProperty] private double explodeFactor;
    partial void OnExplodeFactorChanging(double value)
    {if(!double.IsFinite(value)||value is <0 or >1)throw new ArgumentOutOfRangeException(nameof(value));}
    partial void OnExplodeFactorChanged(double value)=>SceneChanged?.Invoke(this,EventArgs.Empty);

    /// <summary>The scene with each top-level component pushed out by <paramref name="factor"/>.</summary>
    public static CadScene Explode(CadScene scene,double factor)
    {
        if(factor<=0||scene.Items.IsEmpty)return scene;
        static Vector3d Center(SceneItem item)
        {
            var b=item.Geometry.Bounds;return item.WorldTransform.Apply((b.Min+b.Max)*0.5);
        }
        var groups=scene.Items.GroupBy(i=>i.Path.Slots.IsEmpty?Guid.Empty:i.Path.Slots[0].Value).ToArray();
        if(groups.Length<2)return scene;
        var centers=groups.ToDictionary(g=>g.Key,g=>g.Select(Center).Aggregate(Vector3d.Zero,(a,c)=>a+c)*(1.0/g.Count()));
        var middle=centers.Values.Aggregate(Vector3d.Zero,(a,c)=>a+c)*(1.0/centers.Count);
        // Components centred on the assembly centre move along X in turn, so none stays hidden inside another.
        double size=scene.Items.Select(i=>(i.Geometry.Bounds.Max-i.Geometry.Bounds.Min).Length).DefaultIfEmpty(1).Max();
        int index=0;var offsets=new Dictionary<Guid,Vector3d>();
        foreach(var group in groups)
        {
            var away=centers[group.Key]-middle;
            offsets[group.Key]=(away.Length>1e-9?away:new Vector3d(size*(++index),0,0))*factor;
        }
        return scene with{Items=scene.Items.Select(item=>
        {
            var offset=offsets[item.Path.Slots.IsEmpty?Guid.Empty:item.Path.Slots[0].Value];
            return item with{WorldTransform=new RigidTransform3d(item.WorldTransform.Translation+offset,item.WorldTransform.Rotation)};
        }).ToImmutableArray()};
    }
}
