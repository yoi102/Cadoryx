using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;

namespace Cadoryx.ViewModels;

/// <summary>
/// The face a freeform sweep support copies is picked in the editor's own 3D view of the chosen support body; the pick chooses the same entry
/// of the face list, which stays. The chosen face is highlighted.
/// </summary>
public partial class GuidedEditorViewModel
{
    private static readonly string[] PickNotifications=[nameof(PickedMembers),nameof(SupportPickHint)];
    private static bool IsPickNotification(string? name)=>PickNotifications.Contains(name);
    private readonly Dictionary<GuidedChoice<SweepSupportSurface>,int> supportFaceNumbers=new(ReferenceEqualityComparer.Instance);
    private PickNumbers? supportNumbers;
    private string supportProblem="";
    private CancellationTokenSource? supportLoad;
    public IAssetStore Assets=>document.Session.Assets;
    /// <summary>The chosen support body alone, or nothing.</summary>
    public CadScene Scene {get;private set;}=new(default,default,[]);
    public event EventHandler? SceneChanged,PicksChanged;
    public Task PicksLoaded {get;private set;}=Task.CompletedTask;
    private CadBody? SupportBody=>SelectedSupportBody is {} choice&&baseline.Snapshot.Bodies.TryGetValue(choice.Value,out var body)?body:null;
    public (DocumentId Document,FeatureId Feature)? PickSource=>SupportBody is {Producer:{} producer}?(baseline.Snapshot.Id,producer):null;
    public string SupportPickHint=>supportProblem.Length>0?string.Format(Strings.Culture,Strings.PickUnavailableFormat,supportProblem):SupportBody is null?"":Strings.GuidedSupportPickHint;
    /// <summary>The face of the support body the chosen entry copies.</summary>
    public IReadOnlyList<ExactTopologySelection> PickedMembers=>supportNumbers is {} n&&SupportBody is {Producer:{} producer} body&&SelectedSupportFace is {} face&&
        supportFaceNumbers.TryGetValue(face,out var index)?[new(baseline.Snapshot.Id,producer,body.Geometry.Revision,body.Geometry.AssetId,n.Fingerprint,index,HistoryShapeKind.Face,n.AdapterVersion)]:[];
    private void NotifyPicks()
    {
        foreach(var name in PickNotifications)OnPropertyChanged(name);
        PicksChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Shows the chosen support body alone and reads its exact map, so its faces can be picked.</summary>
    private void ShowSupportBody()
    {
        supportLoad?.Cancel();supportLoad=null;supportNumbers=null;supportProblem="";
        var doc=baseline.Snapshot;
        Scene=SupportBody is {} body?new(doc.Id,doc.StateId,[new(new OccurrencePath(doc.Id,[]),body.Id,body.Geometry,RigidTransform3d.Identity,0xFF94B8D8)]):new(doc.Id,doc.StateId,[]);
        SceneChanged?.Invoke(this,EventArgs.Empty);NotifyPicks();
        PicksLoaded=disposed?Task.CompletedTask:LoadSupportNumbersAsync();
    }
    private async Task LoadSupportNumbersAsync()
    {
        if(SupportBody is not {} body)return;
        if(kernel is not ITopologyPickReader reader){supportProblem=Strings.PickUnsupported;NotifyPicks();return;}
        var cancel=new CancellationTokenSource();supportLoad=cancel;
        try{supportNumbers=await reader.ReadNumbersAsync(body.Geometry,PickNumbering.AllFaces,Assets,cancel.Token);}
        catch(OperationCanceledException){return;}
        // Whatever stops the reading only stops picking; the numbers can still be typed.
        catch(Exception e)
        {if(!cancel.IsCancellationRequested)supportProblem=CadMessageText.Of(e);}
        finally{if(ReferenceEquals(supportLoad,cancel))supportLoad=null;cancel.Dispose();}
        if(!disposed&&!cancel.IsCancellationRequested)NotifyPicks();
    }
    public void RejectPick(string message)=>Status=message;
    /// <summary>A face of the support body picked in the view chooses the entry that copies it, reading the faces first when they are not read yet.</summary>
    public async Task PickAsync(ExactTopologySelection pick)
    {
        if(!CanEdit)return;
        await PicksLoaded;
        if(!CanEdit||supportNumbers is not {} n||SupportBody is not {} body)return;
        if(pick.DocumentId!=baseline.Snapshot.Id||pick.FeatureId!=body.Producer||pick.Asset!=body.Geometry.AssetId||pick.Revision!=body.Geometry.Revision||
           pick.Fingerprint!=n.Fingerprint||pick.Kind!=HistoryShapeKind.Face){Status=Strings.WrongReferenceContext;return;}
        if(SupportFaces.Count==0)await ReadSupportFacesCommand.ExecuteAsync(null);
        if(SupportBody!=body)return;
        var choice=SupportFaces.FirstOrDefault(f=>supportFaceNumbers.TryGetValue(f,out var index)&&index==pick.FullTopologyIndex);
        if(choice is null){Status=Strings.GuidedSupportPickNotCopyable;return;}
        SelectedSupportFace=choice;Status="";
    }
    private void StopPicks(){supportLoad?.Cancel();supportLoad=null;}
}
