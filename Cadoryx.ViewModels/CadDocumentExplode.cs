using System.Collections.Immutable;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>
    /// Exploded view, 0 (assembled) to 1: uses the document's active saved multi-step exploded view when defined, otherwise pushes
    /// each top-level component radially away from the assembly centre. Display only: the model, history and saved placements do not change.
    /// </summary>
    [ObservableProperty] private double explodeFactor;
    partial void OnExplodeFactorChanging(double value)
    {if(!double.IsFinite(value)||value is <0 or >1)throw new ArgumentOutOfRangeException(nameof(value));}
    partial void OnExplodeFactorChanged(double value)=>SceneChanged?.Invoke(this,EventArgs.Empty);

    /// <summary>Active saved multi-step exploded view of the document, or null when using automatic radial explosion.</summary>
    public ExplodedViewDefinition? ActiveExplodedView=>Session.DisplaySnapshot.ExplodedViews.ActiveView;

    /// <summary>The exploded scene drawn again after the saved exploded views changed (the exploded view editor).</summary>
    public void RefreshExplodedView(){OnPropertyChanged(nameof(ActiveExplodedView));SceneChanged?.Invoke(this,EventArgs.Empty);}

    /// <summary>Appends a step to the active saved exploded view (creating one if none exists yet).</summary>
    public async Task AddExplodeStepAsync(ComponentSlotId slot,Vector3d direction,double distanceMm,string? viewName=null)
    {
        viewName??=string.Format(System.Globalization.CultureInfo.CurrentCulture,
            Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ExplodedViewDefaultName",Cadoryx.Lang.Strings.Strings.Culture)??"Exploded view {0}",1);
        var book=Session.Snapshot.ExplodedViews;
        var active=book.ActiveView;
        var step=new ExplodedViewStep(slot,direction,distanceMm);
        step.Validate();
        ExplodedViewBook updated;
        if(active is null)
        {
            var view=new ExplodedViewDefinition(Guid.NewGuid(),viewName,[step]);
            updated=new([view],view.Id);
        }
        else
        {
            var nextView=active with{Steps=active.Steps.Add(step)};
            updated=book with{Views=[..book.Views.Select(v=>v.Id==active.Id?nextView:v)],Active=active.Id};
        }
        await Session.ExecuteAsync(new SetExplodedViewsCommand(updated));
        OnPropertyChanged(nameof(ActiveExplodedView));
        SceneChanged?.Invoke(this,EventArgs.Empty);
    }

    /// <summary>Clears all saved exploded views, returning to default radial explosion.</summary>
    public async Task ClearExplodedViewsAsync()
    {
        if(Session.Snapshot.ExplodedViews.IsEmpty)return;
        await Session.ExecuteAsync(new SetExplodedViewsCommand(ExplodedViewBook.Empty));
        OnPropertyChanged(nameof(ActiveExplodedView));
        SceneChanged?.Invoke(this,EventArgs.Empty);
    }

    /// <summary>The scene with each top-level component pushed out by <paramref name="factor"/> (default radial explosion).</summary>
    public static CadScene Explode(CadScene scene,double factor)=>Explode(scene,factor,null);

    /// <summary>
    /// The scene exploded by <paramref name="factor"/> (0..1). When <paramref name="view"/> has saved steps, each step animates sequentially
    /// across its slice of 0..1 and accumulates per top-level component slot; otherwise falls back to radial auto-explosion.
    /// </summary>
    public static CadScene Explode(CadScene scene,double factor,ExplodedViewDefinition? view)
    {
        if(factor<=0||scene.Items.IsEmpty)return scene;
        if(view is {Steps.IsDefaultOrEmpty:false})
        {
            var offsets=new Dictionary<Guid,Vector3d>();
            int count=view.Steps.Length;
            double scaled=factor*count;
            for(int i=0;i<count;i++)
            {
                double t=Math.Clamp(scaled-i,0,1);
                if(t<=0)break;
                var step=view.Steps[i];
                var delta=step.Displacement*t;
                offsets[step.Slot.Value]=offsets.GetValueOrDefault(step.Slot.Value)+delta;
            }
            return scene with{Items=scene.Items.Select(item=>
            {
                var key=item.Path.Slots.IsEmpty?Guid.Empty:item.Path.Slots[0].Value;
                var offset=offsets.GetValueOrDefault(key);
                return offset==Vector3d.Zero?item:item with{WorldTransform=new RigidTransform3d(item.WorldTransform.Translation+offset,item.WorldTransform.Rotation)};
            }).ToImmutableArray()};
        }
        // Items without finite bounds (a degenerate or empty body) neither move the centres nor get a NaN offset.
        static bool Finite(Vector3d v)=>double.IsFinite(v.X)&&double.IsFinite(v.Y)&&double.IsFinite(v.Z);
        static Vector3d? Center(SceneItem item)
        {
            var b=item.Geometry.Bounds;if(!Finite(b.Min)||!Finite(b.Max))return null;
            var c=item.WorldTransform.Apply((b.Min+b.Max)*0.5);return Finite(c)?c:null;
        }
        var groups=scene.Items.GroupBy(i=>i.Path.Slots.IsEmpty?Guid.Empty:i.Path.Slots[0].Value).ToArray();
        if(groups.Length<2)return scene;
        var centers=groups.Select(g=>(g.Key,Points:g.Select(Center).OfType<Vector3d>().ToArray())).Where(g=>g.Points.Length>0)
            .ToDictionary(g=>g.Key,g=>g.Points.Aggregate(Vector3d.Zero,(a,c)=>a+c)*(1.0/g.Points.Length));
        if(centers.Count<2)return scene;
        var middle=centers.Values.Aggregate(Vector3d.Zero,(a,c)=>a+c)*(1.0/centers.Count);
        // Components centred on the assembly centre move along X in turn, so none stays hidden inside another.
        double size=scene.Items.Select(i=>(i.Geometry.Bounds.Max-i.Geometry.Bounds.Min).Length).Where(double.IsFinite).DefaultIfEmpty(1).Max();
        int index=0;var autoOffsets=new Dictionary<Guid,Vector3d>();
        foreach(var group in groups)
        {
            if(!centers.TryGetValue(group.Key,out var center)){autoOffsets[group.Key]=Vector3d.Zero;continue;}
            var away=center-middle;
            autoOffsets[group.Key]=(away.Length>1e-9?away:new Vector3d(size*(++index),0,0))*factor;
        }
        return scene with{Items=scene.Items.Select(item=>
        {
            var offset=autoOffsets[item.Path.Slots.IsEmpty?Guid.Empty:item.Path.Slots[0].Value];
            return item with{WorldTransform=new RigidTransform3d(item.WorldTransform.Translation+offset,item.WorldTransform.Rotation)};
        }).ToImmutableArray()};
    }

    /// <summary>Explode trail line segments for the current exploded view, filtered to match the visible scene; empty while not exploded or previewing.</summary>
    public ImmutableArray<(Vector3d From,Vector3d To)> CurrentExplodeTrails(Func<CadScene,CadScene>? filter=null)
    {
        if(ExplodeFactor<=0||PreviewScene is not null)return [];
        var assembled=AssembledScene;
        var exploded=Explode(assembled,ExplodeFactor,Session.DisplaySnapshot.ExplodedViews.ActiveView);
        if(filter is not null){assembled=filter(assembled);exploded=filter(exploded);}
        return ExplodeTrails(assembled,exploded);
    }

    /// <summary>Explode trail line segments from each moved component's assembled centre to its exploded centre.</summary>
    public static ImmutableArray<(Vector3d From,Vector3d To)> ExplodeTrails(CadScene assembled,CadScene exploded)
    {
        if(assembled.Items.Length!=exploded.Items.Length||assembled.Items.IsEmpty)return [];
        static Vector3d? Center(SceneItem item)
        {
            var b=item.Geometry.Bounds;
            var mid=(b.Min+b.Max)*0.5;
            if(!double.IsFinite(mid.X)||!double.IsFinite(mid.Y)||!double.IsFinite(mid.Z))return null;
            return item.WorldTransform.Apply(mid);
        }
        var seen=new HashSet<Guid>();
        var trails=ImmutableArray.CreateBuilder<(Vector3d,Vector3d)>();
        for(int i=0;i<assembled.Items.Length;i++)
        {
            var key=assembled.Items[i].Path.Slots.IsEmpty?Guid.Empty:assembled.Items[i].Path.Slots[0].Value;
            if(!seen.Add(key))continue;
            if(Center(assembled.Items[i]) is {} from&&Center(exploded.Items[i]) is {} to&&(to-from).Length>1e-6)
                trails.Add((from,to));
        }
        return trails.ToImmutable();
    }
}
