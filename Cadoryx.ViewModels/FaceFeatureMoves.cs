using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>Moving, turning and resizing picked faces, beside offsetting them.</summary>
public partial class FaceFeatureEditorViewModel
{
    private static string MoveText(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public IReadOnlyList<GuidedChoice<FaceMoveKind?>> MoveKinds {get;}=[new(null,MoveText("FaceMoveOffset","Along the normals")),new(FaceMoveKind.Translate,MoveText("FaceMoveTranslate","Move")),
        new(FaceMoveKind.Rotate,MoveText("FaceMoveRotate","Turn")),new(FaceMoveKind.Radius,MoveText("FaceMoveRadius","New radius")),new(FaceMoveKind.ControlPoint,MoveText("FaceMoveControlPoint","Control point"))];
    [ObservableProperty] private FaceMoveKind? moveKind;
    /// <summary>
    /// The row of <see cref="MoveKinds"/>, for a picker: "along the normals" is a row whose value is null, while a null from a picker is one
    /// that lost its list, which is no choice and is ignored (2026-12-16).
    /// </summary>
    public GuidedChoice<FaceMoveKind?>? MoveKindChoice {get=>MoveKinds.FirstOrDefault(k=>k.Value==MoveKind);set{if(value is not null)MoveKind=value.Value;}}
    [ObservableProperty] private double moveX,moveY,moveZ,turnX,turnY,turnZ,axisX,axisY,axisZ=1,turnDegrees=10,newRadius=5;
    /// <summary>Index of the control point, row by row; the kernel names the size of the grid when it is out of range.</summary>
    [ObservableProperty] private int controlPoint;
    public bool IsMoveControlPoint=>IsOffsetFaces&&MoveKind==FaceMoveKind.ControlPoint;
    public bool IsMoveOffset=>IsOffsetFaces&&MoveKind is null;
    public bool IsMoveTranslate=>IsOffsetFaces&&MoveKind is FaceMoveKind.Translate or FaceMoveKind.ControlPoint;
    public bool IsMoveRotate=>IsOffsetFaces&&MoveKind==FaceMoveKind.Rotate;
    public bool IsMoveRadius=>IsOffsetFaces&&MoveKind==FaceMoveKind.Radius;
    partial void OnMoveKindChanged(FaceMoveKind? value)
    {foreach(var name in new[]{nameof(MoveKindChoice),nameof(IsMoveOffset),nameof(IsMoveTranslate),nameof(IsMoveRotate),nameof(IsMoveRadius),nameof(IsMoveControlPoint)})OnPropertyChanged(name);LoadControlPoints();}
    private void LoadMove(FaceMove? move)
    {
        if(move is null)return;
        MoveKind=move.Kind;MoveX=move.Vector.X;MoveY=move.Vector.Y;MoveZ=move.Vector.Z;
        if(move.Kind==FaceMoveKind.Rotate){TurnX=move.Origin.X;TurnY=move.Origin.Y;TurnZ=move.Origin.Z;AxisX=move.Direction.X;AxisY=move.Direction.Y;AxisZ=move.Direction.Z;TurnDegrees=move.Angle*180/Math.PI;}
        if(move.Kind==FaceMoveKind.Radius)NewRadius=move.Radius;
        if(move.Kind==FaceMoveKind.ControlPoint)ControlPoint=move.Pole;
    }
    private FaceMove? BuildMove()
    {
        var axis=new Vector3d(AxisX,AxisY,AxisZ);
        if(MoveKind==FaceMoveKind.Rotate&&axis.Length<1e-9)throw new CadValidationException(Strings.ResourceManager.GetString("MechanismAxisZero",Strings.Culture)??"An axis cannot be zero.");
        return MoveKind switch{FaceMoveKind.Translate=>FaceMove.Translate(new(MoveX,MoveY,MoveZ)),FaceMoveKind.Rotate=>FaceMove.Rotate(new(TurnX,TurnY,TurnZ),axis.Normalized(),TurnDegrees*Math.PI/180),
            FaceMoveKind.Radius=>FaceMove.NewRadius(NewRadius),FaceMoveKind.ControlPoint=>FaceMove.ControlPoint(ControlPoint,new(MoveX,MoveY,MoveZ)),_=>null};
    }
}
