using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.ViewModels.Drawings;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>Datum symbols, feature control frames, balloons, weld and surface finish symbols, centre lines and the parts table
/// (Cadoryx.wpf/Views/TechnicalDrawingAnnotations.cs).</summary>
public partial class TechnicalDrawingWindow
{
    private DrawingTopologyReference? annotationSource;
    private DrawingTopologyReference? annotationOpposite;
    private bool pickingOppositeAnnotation;
    private bool annotationPreparing;
    private long annotationGeneration;
    private readonly CancellationTokenSource annotationLifetime=new();
    private void InitializeAnnotations()
    {
        AnnotationType.ItemsSource=new[]{new AnnotationChoice(0,Strings.DrawingDatumSymbol),new AnnotationChoice(1,Strings.DrawingControlFrame),new AnnotationChoice(2,Strings.DrawingBalloon),new AnnotationChoice(3,Strings.DrawingWeldSymbol),
            new AnnotationChoice(4,SurfaceFinishLabel),new AnnotationChoice(5,CentreLineLabel)};
        AnnotationType.SelectedIndex=0;
        AnnotationType.SelectionChanged+=(_,_)=>ManufacturingDatumPanel.IsVisible=AnnotationType.SelectedIndex==0;
        AnnotationType.SelectionChanged+=(_,_)=>SurfaceFinishPanel.IsVisible=AnnotationType.SelectedIndex==4;
        ManufacturingDatumType.ItemsSource=new[]{new ManufacturingDatumChoice(DrawingDatumFeatureType.Surface,Strings.DrawingManufacturingSurface),
            new ManufacturingDatumChoice(DrawingDatumFeatureType.CylinderSizeAxis,Strings.DrawingManufacturingSizeAxis),
            new ManufacturingDatumChoice(DrawingDatumFeatureType.PlanarSizeMedianPlane,Strings.DrawingManufacturingMedianPlane)};ManufacturingDatumType.SelectedIndex=0;
        AnnotationDatumKind.ItemsSource=new[]{new DatumChoice(TopologyKind.Face,Strings.DrawingDatumFace),new DatumChoice(TopologyKind.Edge,Strings.DrawingDatumEdge)};AnnotationDatumKind.SelectedIndex=0;
        Characteristic.ItemsSource=Enum.GetValues<DrawingGeometricCharacteristic>().Select(kind=>new CharacteristicChoice(kind,Strings.ResourceManager.GetString("DrawingChar"+kind,Strings.Culture)??kind.ToString())).ToArray();Characteristic.SelectedIndex=0;
        ToleranceTarget.ItemsSource=new[]{new TargetChoice(DrawingToleranceTarget.Surface,Strings.DrawingTargetSurface),new TargetChoice(DrawingToleranceTarget.Axis,Strings.DrawingTargetAxis),
            new TargetChoice(DrawingToleranceTarget.MedianPlane,Strings.DrawingTargetMedianPlane)};ToleranceTarget.SelectedIndex=0;
        PlanarSizeKind.ItemsSource=new[]{new AnnotationChoice(0,Strings.DrawingExternalThickness),new AnnotationChoice(1,Strings.DrawingInternalWidth)};PlanarSizeKind.SelectedIndex=0;
        ManufacturingDatumType.SelectionChanged+=(_,_)=>UpdatePlanarSizePanel();
        ToleranceTarget.SelectionChanged+=(_,_)=>UpdatePlanarSizePanel();
        AnnotationType.SelectionChanged+=(_,_)=>UpdatePlanarSizePanel();
        PlanarSizeKind.SelectionChanged+=(_,_)=>annotationGeneration++;
        UpdatePlanarSizePanel();
        MaterialCondition.ItemsSource=new[]{new ConditionChoice(DrawingMaterialCondition.None,Strings.DrawingConditionNone),new ConditionChoice(DrawingMaterialCondition.Maximum,Strings.DrawingConditionMaximum),new ConditionChoice(DrawingMaterialCondition.Least,Strings.DrawingConditionLeast)};MaterialCondition.SelectedIndex=0;
        document.DrawingTopologyPicked+=OnAnnotationPicked;
        Closed+=(_,_)=>{annotationGeneration++;annotationLifetime.Cancel();document.DrawingTopologyPicked-=OnAnnotationPicked;};
    }
    private static string SurfaceFinishLabel=>Strings.ResourceManager.GetString("DrawingSurfaceFinishSymbol",Strings.Culture)??"Surface finish symbol";
    private void UpdatePlanarSizePanel()
    {
        if(PlanarSizePanel is null)return;
        bool planar=AnnotationType.SelectedIndex==0?(ManufacturingDatumType.SelectedItem as ManufacturingDatumChoice)?.Kind==DrawingDatumFeatureType.PlanarSizeMedianPlane:
            AnnotationType.SelectedIndex==1&&(ToleranceTarget.SelectedItem as TargetChoice)?.Kind==DrawingToleranceTarget.MedianPlane;
        PlanarSizePanel.IsVisible=planar;annotationGeneration++;
    }
    private void RenderAnnotations()
    {
        var selected=(AnnotationList.SelectedItem as AnnotationRow)?.Id;var sheet=Sheet;
        AnnotationList.ItemsSource=sheet is null?Array.Empty<AnnotationRow>():
            sheet.DatumSymbols.Select(d=>new AnnotationRow(d.Id,0,d,$"{Strings.DrawingDatumSymbol} {d.Name}"))
            .Concat(sheet.ControlFrames.Select(f=>new AnnotationRow(f.Id,1,f,$"{Strings.ResourceManager.GetString("DrawingChar"+f.Characteristic,Strings.Culture)} {f.ToleranceMm:G6} mm")))
            .Concat(sheet.Balloons.Select(b=>new AnnotationRow(b.Id,2,b,$"{Strings.DrawingBalloon} {b.ItemNumber} · {b.PartName} × {b.Quantity}")))
            .Concat(sheet.WeldSymbols.Select(w=>new AnnotationRow(w.Id,3,w,$"{Strings.DrawingWeldSymbol} {w.ThroatText} {w.LegText}{(w.AllAround?" ○":"")}")))
            .Concat(sheet.SurfaceFinishSymbols.Select(s=>new AnnotationRow(s.Id,4,s,$"{SurfaceFinishLabel} {s.RaText}")))
            .Concat(sheet.CentreMarks.Select(c=>new AnnotationRow(c.Id,5,c,$"{CentreLineLabel} ⌀{c.Size?.DiameterMm:0.###}"))).ToArray();
        AnnotationList.SelectedItem=AnnotationList.Items.OfType<AnnotationRow>().FirstOrDefault(r=>r.Id==selected);
        ManufacturingStandardRule.Text=sheet?.Standard==DrawingStandard.ASME?Strings.DrawingAsmeSizeRule:Strings.DrawingIsoSizeRule;
    }
    private void AnnotationChanged(object? sender,SelectionChangedEventArgs e)
    {
        filling++;
        try{ShowAnnotationFields();}
        finally{filling--;}
        if(document is not null)UpdateActions();
    }
    private void ShowAnnotationFields()
    {
        if(AnnotationList.SelectedItem is not AnnotationRow row)return;AnnotationType.SelectedIndex=row.Kind;
        var (view,source,position)=row.Value switch
        {
            DrawingDatumSymbol d=>(d.ViewId,d.Source,d.PositionMm),DrawingFeatureControlFrame f=>(f.ViewId,f.Source,f.PositionMm),
            DrawingAssemblyBalloon b=>(b.ViewId,b.Source,b.PositionMm),DrawingWeldSymbol w=>(w.ViewId,w.Source,w.PositionMm),
            DrawingSurfaceFinishSymbol s=>(s.ViewId,s.Source,s.PositionMm),DrawingCentreMark c=>(c.ViewId,c.Source,new Point2d(0,0)),_=>throw new InvalidOperationException()
        };
        ViewList.SelectedItem=Sheet?.Views.FirstOrDefault(v=>v.Id==view);annotationSource=source;
        annotationGeneration++;pickingOppositeAnnotation=false;
        var planar=row.Value switch{DrawingDatumSymbol d=>d.PlanarSizeEvidence,DrawingFeatureControlFrame f=>f.PlanarSizeEvidence,_=>null};
        annotationOpposite=planar?.OppositeSource;OppositeAnnotationEvidence.Text=annotationOpposite is {} opposite?Evidence(opposite):"—";
        PlanarSizeKind.SelectedIndex=planar?.Internal==true?1:0;PlanarSizeEvidence.Text=planar is not null?$"{planar.WidthMm:G6} mm · {Strings.DrawingTargetMedianPlane}":"—";
        AnnotationEvidence.Text=source.HistoryOrigin is not null?Strings.DrawingAttachmentContinued:$"{source.Geometry} · {source.FullTopologyIndex} · {source.Fingerprint[..12]}";
        AnnotationX.Text=position.X.ToString(CultureInfo.CurrentCulture);AnnotationY.Text=position.Y.ToString(CultureInfo.CurrentCulture);
        if(row.Value is DrawingDatumSymbol datum)
        {AnnotationName.Text=datum.Name;ManufacturingDatumType.SelectedItem=ManufacturingDatumType.Items.OfType<ManufacturingDatumChoice>().Single(x=>x.Kind==datum.FeatureType);}
        if(row.Value is DrawingAssemblyBalloon balloon)AnnotationName.Text=balloon.ItemNumber.ToString(CultureInfo.CurrentCulture);
        if(row.Value is DrawingWeldSymbol weldSymbol){WeldAllAround.IsChecked=weldSymbol.AllAround;ShowWeld(weldSymbol);}
        if(row.Value is DrawingSurfaceFinishSymbol finish){SurfaceRa.Text=finish.RaUm.ToString(CultureInfo.CurrentCulture);SurfaceMaterialRemoval.IsChecked=finish.MaterialRemoval;}
        if(row.Value is DrawingFeatureControlFrame frame)
        {
            Characteristic.SelectedItem=Characteristic.Items.OfType<CharacteristicChoice>().Single(x=>x.Kind==frame.Characteristic);
            AnnotationTolerance.Text=frame.ToleranceMm.ToString("G",CultureInfo.CurrentCulture);
            ToleranceTarget.SelectedItem=ToleranceTarget.Items.OfType<TargetChoice>().Single(x=>x.Kind==frame.Target);
            MaterialCondition.SelectedItem=MaterialCondition.Items.OfType<ConditionChoice>().Single(x=>x.Kind==frame.MaterialCondition);
            DiameterZone.IsChecked=frame.DiameterZone;OrderedDatums.Text=DrawingDatumSystemText.Format(frame,Sheet!.DatumSymbols);
        }
    }
    private void PickAnnotation(object? sender,RoutedEventArgs e)
    {
        if(View is null)return;holePicking=false;annotationGeneration++;pickingOppositeAnnotation=false;
        annotationSource=null;annotationOpposite=null;AnnotationEvidence.Text="—";OppositeAnnotationEvidence.Text="—";PlanarSizeEvidence.Text="—";
        // Direct 2D picking on the drawing sheet (no forced jump to 3D); 3D pick remains armed as fallback.
        sheetTool.StartTopologyPick((viewId,reference,at)=>AcceptSheetAnnotationPickAsync(viewId,reference,at));
        document.RequestDrawingTopologyPick(((DatumChoice)AnnotationDatumKind.SelectedItem!).Kind);
        Status.Text=sheetTool.Hint??"";ShowCurrentPage();
    }
    private void PickOppositeAnnotation(object? sender,RoutedEventArgs e)
    {
        if(View is null||annotationSource is null){Status.Text=Strings.DrawingPlanarSizeRequirements;return;}
        annotationGeneration++;holePicking=false;pickingOppositeAnnotation=true;annotationOpposite=null;OppositeAnnotationEvidence.Text="—";PlanarSizeEvidence.Text="—";
        sheetTool.StartTopologyPick((viewId,reference,at)=>AcceptSheetAnnotationPickAsync(viewId,reference,at));
        document.RequestDrawingTopologyPick(TopologyKind.Face);
        Status.Text=sheetTool.Hint??"";ShowCurrentPage();
    }
    private Task AcceptSheetAnnotationPickAsync(Guid viewId,DrawingTopologyReference reference,Point2d at)
    {
        document.CancelDrawingDatumPick();
        if(Sheet is {} sheet)
        {
            if(sheet.Views.FirstOrDefault(v=>v.Id==viewId) is {} pickedView)ViewList.SelectedItem=pickedView;
            if(!pickingOppositeAnnotation)
            {
                double x=Math.Clamp(at.X+12,5,Math.Max(5,sheet.WidthMm-12));
                double y=Math.Clamp(at.Y-8,8,Math.Max(8,sheet.HeightMm-8));
                filling++;try{AnnotationX.Text=x.ToString("0.#",CultureInfo.CurrentCulture);AnnotationY.Text=y.ToString("0.#",CultureInfo.CurrentCulture);}finally{filling--;}
            }
        }
        OnAnnotationPicked(this,reference);
        return Task.CompletedTask;
    }
    private void CancelAnnotationPick(object? sender,RoutedEventArgs e)
    {annotationGeneration++;pickingOppositeAnnotation=false;document.CancelDrawingDatumPick();if(sheetTool.Tool==DrawingSheetTool.PickTopology){sheetTool.Cancel();ShowCurrentPage();}}
    private static string Evidence(DrawingTopologyReference reference)=>reference.HistoryOrigin is not null?Strings.DrawingAttachmentContinued:
        $"{reference.Geometry} · {reference.FullTopologyIndex} · {reference.Fingerprint[..12]}";
    /// <summary>
    /// A picked attachment is the next annotation's; 2026-12-09: with an annotation of the chosen type selected, it moves that
    /// annotation there at once (Add first to attach a copy elsewhere).
    /// </summary>
    private async void OnAnnotationPicked(object? sender,DrawingTopologyReference reference)
    {
        if(holePicking)return;annotationGeneration++;
        if(sheetTool.Tool==DrawingSheetTool.PickTopology)sheetTool.Cancel();
        if(pickingOppositeAnnotation){annotationOpposite=reference;OppositeAnnotationEvidence.Text=Evidence(reference);pickingOppositeAnnotation=false;}
        else{annotationSource=reference;AnnotationEvidence.Text=Evidence(reference);}
        Status.Text=string.Empty;Activate();
        // A size's middle plane waits for its opposite face.
        if(NeedsOppositeFace()&&annotationOpposite is null)return;
        try{await CommitAnnotationFields();}
        catch(Exception error){if(!closed)Status.Text=CadMessageText.Of(error);}
    }
    private bool NeedsOppositeFace()=>AnnotationType.SelectedIndex==0?(ManufacturingDatumType.SelectedItem as ManufacturingDatumChoice)?.Kind==DrawingDatumFeatureType.PlanarSizeMedianPlane:
        AnnotationType.SelectedIndex==1&&(ToleranceTarget.SelectedItem as TargetChoice)?.Kind==DrawingToleranceTarget.MedianPlane;
    /// <summary>2026-12-09: the selected annotation takes the fields of its type as they are changed.</summary>
    private async Task CommitAnnotationFields()
    {
        if(AnnotationList.SelectedItem is AnnotationRow row&&row.Kind==AnnotationType.SelectedIndex)await StoreAnnotation(true);
    }
    private async Task CommitAnnotationPosition()
    {
        if(Sheet is not {} sheet||AnnotationList.SelectedItem is not AnnotationRow {Kind:not 5} row)return;
        await ExecuteAsync(DrawingAnnotationCommands.Move(sheet.Id,row.Id,new(Number(AnnotationX),Number(AnnotationY))));
    }
    /// <summary>A datum's letter is renamed in every frame that names it; a balloon's number is typed only without a parts list.</summary>
    private async Task CommitAnnotationName()
    {
        if(Sheet is not {} sheet||AnnotationList.SelectedItem is not AnnotationRow row)return;
        if(row.Kind==0&&row.Value is DrawingDatumSymbol datum&&datum.Name!=AnnotationName.Text)await ExecuteAsync(DrawingAnnotationCommands.RenameDatum(sheet.Id,row.Id,AnnotationName.Text??""));
        else if(row.Kind==2&&sheet.PartsList.IsEmpty)await StoreAnnotation(true);
    }
    private async Task StoreAnnotation(bool replace)
    {
        if(annotationPreparing)return;
        annotationPreparing=true;AddAnnotationButton.IsEnabled=false;
        try
        {
            await ExecutePreparedAsync(async token=>
            {
                if(Sheet is not {} sheet||View is not {} view||annotationSource is null)throw CadMessage.Failure("Ui.SelectViewAndAttachment","Select a view and exact attachment.");
                var row=AnnotationList.SelectedItem as AnnotationRow;int kind=((AnnotationChoice)AnnotationType.SelectedItem!).Kind;
                if(replace&&(row is null||row.Kind!=kind))throw CadMessage.Failure("Ui.SelectSameTypeAnnotation","Select an annotation of the same type to edit.");
                Guid id=replace?row!.Id:Guid.NewGuid();var position=new Point2d(Number(AnnotationX),Number(AnnotationY));ICadDocumentCommand command;
                long generation=annotationGeneration;var firstFace=annotationSource;var opposite=annotationOpposite;
                bool planar=kind==0?((ManufacturingDatumChoice)ManufacturingDatumType.SelectedItem!).Kind==DrawingDatumFeatureType.PlanarSizeMedianPlane:
                    kind==1&&((TargetChoice)ToleranceTarget.SelectedItem!).Kind==DrawingToleranceTarget.MedianPlane;
                DrawingPlanarSizeEvidence? proof=null;
                if(planar)
                {
                    if(opposite is null)throw new CadValidationException(Strings.DrawingPlanarSizeRequirements);
                    proof=await document.InspectDrawingPlanarSizeAsync(firstFace,opposite,PlanarSizeKind.SelectedIndex==1,token);
                    if(annotationLifetime.IsCancellationRequested||generation!=annotationGeneration||firstFace!=annotationSource||opposite!=annotationOpposite||
                        Sheet?.Id!=sheet.Id||View?.Id!=view.Id)throw new OperationCanceledException();
                }
                if(kind==0)command=DrawingAnnotationCommands.PutDatum(sheet.Id,new DrawingDatumSymbol(id,view.Id,AnnotationName.Text??"",annotationSource,position)
                    {FeatureType=((ManufacturingDatumChoice)ManufacturingDatumType.SelectedItem!).Kind,PlanarSizeEvidence=proof},replace);
                else if(kind==2)command=DrawingAnnotationCommands.PutBalloon(sheet.Id,new(id,view.Id,annotationSource,position,
                    sheet.PartsList.IsEmpty?int.Parse(AnnotationName.Text??"",CultureInfo.CurrentCulture):1),replace);
                else if(kind==3)command=DrawingAnnotationCommands.PutWeldSymbol(sheet.Id,new DrawingWeldSymbol(id,view.Id,annotationSource,position,ReadWeld() is {Kind:not DrawingWeldKind.Fillet}?Number(WeldSize):1,WeldAllAround.IsChecked==true){Detail=ReadWeld()},replace);
                else if(kind==5)command=DrawingAnnotationCommands.PutCentreMark(sheet.Id,new DrawingCentreMark(id,view.Id,annotationSource,null){StaleReason="Not measured yet."},replace);
                else if(kind==4)command=DrawingAnnotationCommands.PutSurfaceFinish(sheet.Id,new DrawingSurfaceFinishSymbol(id,view.Id,annotationSource,position,
                    Number(SurfaceRa),SurfaceMaterialRemoval.IsChecked==true),replace);
                else
                {
                    var datums=DrawingDatumSystemText.Parse(OrderedDatums.Text??"",sheet.DatumSymbols);
                    command=DrawingAnnotationCommands.PutControlFrame(sheet.Id,new DrawingFeatureControlFrame(id,view.Id,annotationSource,position,
                        ((CharacteristicChoice)Characteristic.SelectedItem!).Kind,Number(AnnotationTolerance),((TargetChoice)ToleranceTarget.SelectedItem!).Kind,
                        DiameterZone.IsChecked==true,((ConditionChoice)MaterialCondition.SelectedItem!).Kind){DatumSystem=datums,PlanarSizeEvidence=proof},replace);
                }
                added=replace?null:id;
                return command;
            });
        }
        finally{annotationPreparing=false;if(!closed)AddAnnotationButton.IsEnabled=true;}
        // The added annotation is the one its fields now change.
        if(added is {} made&&!closed&&AnnotationList.Items.OfType<AnnotationRow>().FirstOrDefault(r=>r.Id==made) is {} madeRow)AnnotationList.SelectedItem=madeRow;
    }
    private Guid? added;
    private async void AddAnnotation(object? sender,RoutedEventArgs e)
    {try{added=null;await StoreAnnotation(false);}catch(Exception error){if(!closed)Status.Text=CadMessageText.Of(error);}}
    private async void DeleteAnnotation(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&AnnotationList.SelectedItem is AnnotationRow row)await ExecuteAsync(DrawingAnnotationCommands.Delete(sheet.Id,row.Id));}
    private async void RemovePartsTable(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet)await ExecuteAsync(DrawingAnnotationCommands.SetPartsTable(sheet.Id,null));}
}
