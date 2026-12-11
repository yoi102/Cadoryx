using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// "Sketch on face", as in other CAD applications: pick a planar model face, and a datum plane on that exact face is
/// created (so the sketch follows the face when the model changes) and the sketch opens on it.
/// </summary>
public partial class CadDocumentViewModel
{
    private TaskCompletionSource<Guid?>? sketchFacePick;
    /// <summary>Raised with Face to start the viewport's exact face pick, and with null to end it.</summary>
    public event EventHandler<TopologyKind?>? SketchFacePickRequested;
    public bool IsSketchFacePickPending=>sketchFacePick is not null;

    /// <summary>Waits for a face pick and returns the new face datum plane, or null when cancelled.</summary>
    public Task<Guid?> PickSketchFaceAsync()
    {
        CancelSketchFacePick();CancelModelPick();
        sketchFacePick=new(TaskCreationOptions.RunContinuationsAsynchronously);
        OnPropertyChanged(nameof(CanChangeSelectionLevel));
        ToolStatus=Strings.ResourceManager.GetString("SketchOnFaceHint",Strings.Culture)??"Click a planar face to sketch on; Esc cancels.";
        SketchFacePickRequested?.Invoke(this,TopologyKind.Face);
        return sketchFacePick.Task;
    }
    public void CancelSketchFacePick()
    {
        if(sketchFacePick is not {} pending)return;
        sketchFacePick=null;pending.TrySetResult(null);
        OnPropertyChanged(nameof(CanChangeSelectionLevel));
        SketchFacePickRequested?.Invoke(this,null);
    }

    /// <summary>The viewport's exact pick of a face: makes the face datum plane and completes <see cref="PickSketchFaceAsync"/>.</summary>
    public async Task ReceiveSketchFacePickAsync(OccurrencePath path,BodyId body,int index,string fingerprint)
    {
        if(sketchFacePick is not {} pending)return;
        sketchFacePick=null;
        OnPropertyChanged(nameof(CanChangeSelectionLevel));
        if(IsDetached){pending.TrySetResult(null);return;}
        SketchFacePickRequested?.Invoke(this,null);
        try{pending.TrySetResult(await CreateFaceDatumAsync(path,body,index,fingerprint));}
        catch(Exception ex){Report(ex);pending.TrySetResult(null);}
    }
    public void RejectSketchFacePick(string message){CancelSketchFacePick();ToolStatus=message;}
    /// <summary>The one face selected in the main view, where "New sketch" and "Sketch on face" put the sketch without asking for a face (P2, 2026-12-09).</summary>
    public ModelSubshape? PreselectedSketchFace=>PreselectedSubshapes is [{Kind:TopologyKind.Face} face]?face:null;

    /// <summary>Creates a datum plane on the exact planar face <paramref name="index"/> of <paramref name="body"/>.</summary>
    public async Task<Guid> CreateFaceDatumAsync(OccurrencePath path,BodyId body,int index,string fingerprint,CancellationToken token=default)
    {
        if(kernel is not IAssemblyDatumResolver faces||kernel is not IDatumGeometryResolver datums)
            throw CadMessage.Failure("Ui.KernelCannotResolveModelFaces","This kernel cannot resolve exact model faces.");
        using var capture=Session.Capture();var current=capture.Snapshot;
        var reference=await faces.ResolveAssemblyDatumAsync(current,path,body,index,fingerprint,Session.Assets,token);
        if(reference.Geometry!=AssemblyDatumGeometry.PlaneFace)throw new CadValidationException(
            Strings.ResourceManager.GetString("SketchOnFacePlanarOnly",Strings.Culture)??"Pick a planar face to sketch on.");
        if(reference.FeatureId is not {} feature)throw CadMessage.Failure("Ui.SketchFaceNeedsFeature","Only a face of a modelled feature can carry a sketch.");
        var page=await datums.InspectDatumSourcesAsync(current,feature,reference.Revision,Session.Assets,index,1,token);
        var slot=page.Items.SingleOrDefault(s=>s.Index==index);
        if(slot is not {Selection:{} selection,Geometry:{Kind:ExactDatumKind.Plane} geometry}||selection.Fingerprint!=fingerprint)
            throw slot?.Diagnostic is {} diagnostic?new CadValidationException(diagnostic):CadMessage.Failure("Ui.PickedFaceChanged","The picked face changed; pick it again.");
        if(Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
        // A face that has a plane at no offset already gives that plane (P2, 2026-12-09): each sketch on the same face made one more.
        if(current.Datums.Planes.Values.FirstOrDefault(p=>!p.IsStale&&p.Kind==DatumPlaneKind.Offset&&p.Value==0&&p.Secondary is null&&
            p.Primary.Kind==DatumSourceKind.ExactFace&&p.Primary.Exact?.Selection==geometry.Selection) is {} existing)return existing.Id;
        var normal=geometry.Direction.Normalized();
        var u=Math.Abs(normal.Dot(new Vector3d(1,0,0)))<0.9?new Vector3d(1,0,0):new Vector3d(0,1,0);
        var part=current.Features[feature].PartId;
        var plane=new CadDatumPlane(Guid.NewGuid(),part,
            string.Format(Strings.ResourceManager.GetString("FaceDatumNameFormat",Strings.Culture)??"Face plane {0}",current.Datums.Planes.Count+1),
            DatumPlaneKind.Offset,DatumPlaneSource.Face(geometry,DatumConstructions.Frame(geometry.Point,normal,u)));
        await Session.ExecuteAsync(new SetDatumsCommand(current.Datums with{Planes=current.Datums.Planes.Add(plane.Id,plane)}),token);
        return plane.Id;
    }
}
