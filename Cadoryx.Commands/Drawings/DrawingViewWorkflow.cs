using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// 2026-12-09: views made as other CAD drawings make them (comparison D1, D5): the three standard views in one step, a projected
/// view by clicking beside its parent, and a section or auxiliary view from a line drawn on its parent, each one undo step.
/// </summary>
public static class DrawingViewWorkflow
{
    /// <summary>The preferred scales of ISO 5455, largest first.</summary>
    public static readonly ImmutableArray<double> StandardScales=[50,20,10,5,2,1,1/2d,1/5d,1/10d,1/20d,1/50d,1/100d,1/200d,1/500d,1/1000d,1/2000d,1/5000d,1/10000d];
    /// <summary>The paper between the standard views, which leaves room for their names below them.</summary>
    public const double StandardGapMm=15;

    /// <summary>
    /// The front view with the top and side views lined up with it, in the sheet's projection method (first angle: the left view
    /// to the right of the front and the top view below it; third angle: the right view to the right and the top view above), at
    /// the largest preferred scale with which the three fit the sheet above its title block.
    /// </summary>
    public static ICadDocumentCommand AddStandardViews(Guid sheetId,OccurrencePath? sourcePath)=>new StandardViewsCommand(sheetId,sourcePath);

    /// <summary>
    /// The view seen from beside <paramref name="parentId"/> on the side of <paramref name="pagePoint"/>, placed there, lined up with
    /// its parent and drawn at its scale.
    /// </summary>
    public static ICadDocumentCommand AddProjectedView(Guid sheetId,Guid parentId,Point2d pagePoint)=>new ProjectedViewCommand(sheetId,parentId,pagePoint);

    /// <summary>
    /// A section (cut along the line from <paramref name="startPage"/> to <paramref name="endPage"/> on the parent view) or an
    /// auxiliary view (looking square to that line), placed at <paramref name="placePage"/> and seen from that side of the line.
    /// </summary>
    public static ICadDocumentCommand AddCutView(Guid sheetId,Guid parentId,DrawingViewKind kind,Point2d startPage,Point2d endPage,Point2d placePage)=>
        new CutViewCommand(sheetId,parentId,kind,startPage,endPage,placePage);

    /// <summary>A new view's name: its kind and its number on the sheet ("Front 1"), as the drawing window names them.</summary>
    public static string ViewName(DrawingViewKind kind,int number)=>
        $"{Strings.ResourceManager.GetString("DrawingView"+kind,Strings.Culture)??kind.ToString()} {number.ToString(CultureInfo.CurrentCulture)}";

    /// <summary>The paper the views may take: inside the frame and above the title block, with room for the views' names.</summary>
    public static (double Left,double Top,double Right,double Bottom) ViewArea(TechnicalDrawingSheet sheet)
    {
        const double inset=5,label=6;
        return sheet.Template is {} template?
            (template.Margins.Left+inset,template.Margins.Top+inset,sheet.WidthMm-template.Margins.Right-inset,sheet.HeightMm-template.Margins.Bottom-60-inset-label):
            (8+inset,8+inset,sheet.WidthMm-8-inset,sheet.HeightMm-29-inset-label);
    }

    private static TechnicalDrawingSheet Sheet(DocumentSnapshot document,Guid sheetId)=>document.DrawingSheets.GetValueOrDefault(sheetId)??
        throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");

    private sealed class StandardViewsCommand(Guid sheetId,OccurrencePath? sourcePath):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingStandardViewsStep","Add standard drawing views");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=Sheet(document,sheetId);
            var inputs=DrawingInputs.Capture(document,sourcePath);
            ImmutableArray<DrawingSource> sources=[..inputs.Select(i=>DrawingInputs.Source(document,i))];
            bool third=DrawingViewAlignment.Method(sheet)==DrawingProjectionMethod.ThirdAngle;
            var kinds=new[]{DrawingViewKind.Front,DrawingViewKind.Top,third?DrawingViewKind.Right:DrawingViewKind.Left};
            var views=new TechnicalDrawingView[3];var sizes=new (double Width,double Height)[3];
            for(int i=0;i<3;i++)
            {
                var view=new TechnicalDrawingView(Guid.NewGuid(),ViewName(kinds[i],sheet.Views.Length+i+1),kinds[i],i==0?null:views[0].Id,
                    new(sheet.WidthMm/2,sheet.HeightMm/2),1,sources,[],null){AlignedToParent=i>0};
                var projection=await DrawingInputs.ProjectAsync(context,document,inputs,view,1,token).ConfigureAwait(false);
                view=view with{Strokes=projection.Strokes};
                if(DrawingViewMap.Create(view) is not {} map)throw CadMessage.Failure("Commands.StandardViewsNothingDrawn","The model draws nothing in these views.");
                views[i]=view;sizes[i]=(map.Maximum.X-map.Minimum.X,map.Maximum.Y-map.Minimum.Y);
            }
            var (left,top,right,bottom)=ViewArea(sheet);
            double widthAcross=sizes[0].Width+sizes[2].Width,heightDown=sizes[0].Height+sizes[1].Height;
            double scale=StandardScales.FirstOrDefault(s=>s*widthAcross+StandardGapMm<=right-left&&s*heightDown+StandardGapMm<=bottom-top);
            if(scale==0)throw CadMessage.Failure("Commands.StandardViewsDoNotFit","The three views do not fit the sheet at any preferred scale; choose larger paper.");
            double blockLeft=(left+right-scale*widthAcross-StandardGapMm)/2,blockTop=(top+bottom-scale*heightDown-StandardGapMm)/2;
            double frontX=blockLeft+scale*sizes[0].Width/2,sideX=blockLeft+scale*sizes[0].Width+StandardGapMm+scale*sizes[2].Width/2;
            // Third angle puts the top view above the front; first angle below it.
            double frontY=third?blockTop+scale*sizes[1].Height+StandardGapMm+scale*sizes[0].Height/2:blockTop+scale*sizes[0].Height/2;
            double topY=third?blockTop+scale*sizes[1].Height/2:blockTop+scale*sizes[0].Height+StandardGapMm+scale*sizes[1].Height/2;
            views[0]=views[0] with{CenterMm=new(frontX,frontY),Scale=scale};
            views[1]=views[1] with{CenterMm=new(frontX,topY),Scale=scale};
            views[2]=views[2] with{CenterMm=new(sideX,frontY),Scale=scale};
            var updated=DrawingViewAlignment.Align(sheet with{Views=sheet.Views.AddRange(views)});updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }

    private sealed class ProjectedViewCommand(Guid sheetId,Guid parentId,Point2d pagePoint):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingProjectedViewStep","Add projected drawing view");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=Sheet(document,sheetId);
            var parent=sheet.Views.FirstOrDefault(v=>v.Id==parentId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            if(!DrawingProjectionAxes.IsOrthographic(parent.Kind))
                throw CadMessage.Failure("Commands.ProjectedViewNeedsBoxView","Project from a front, top, side, bottom or back view.");
            if(parent.StaleReason is not null)throw CadMessage.Failure("Commands.ProjectedViewNeedsCurrentParent","Refresh the parent view before projecting from it.");
            if(!double.IsFinite(pagePoint.X)||!double.IsFinite(pagePoint.Y))throw CadMessage.Failure("Commands.InvalidDrawingViewPlacement","Invalid drawing view placement.");
            var kind=DrawingViewAlignment.ProjectedKind(parent,DrawingViewAlignment.Side(parent,pagePoint),DrawingViewAlignment.Method(sheet))??
                throw CadMessage.Failure("Commands.ProjectedViewNoKind","No view of the model lines up with this view on that side; place it above, below or beside a front view.");
            var inputs=DrawingInputs.Current(document,parent);
            var view=new TechnicalDrawingView(Guid.NewGuid(),ViewName(kind,sheet.Views.Length+1),kind,parent.Id,pagePoint,parent.Scale,
                [..inputs.Select(i=>DrawingInputs.Source(document,i))],[],null){AlignedToParent=true};
            var projection=await DrawingInputs.ProjectAsync(context,document,inputs,view,view.Scale,token).ConfigureAwait(false);
            view=view with{Strokes=projection.Strokes};
            var updated=DrawingViewAlignment.Align(sheet with{Views=sheet.Views.Add(view)});updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }

    private sealed class CutViewCommand(Guid sheetId,Guid parentId,DrawingViewKind kind,Point2d startPage,Point2d endPage,Point2d placePage):ICadDocumentCommand
    {
        public string Name=>kind==DrawingViewKind.Section?CommandText.Of("DrawingSectionViewStep","Add section view"):CommandText.Of("DrawingAuxiliaryViewStep","Add auxiliary view");
        public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=Sheet(document,sheetId);
            if(kind is not (DrawingViewKind.Section or DrawingViewKind.Auxiliary))
                throw CadMessage.Failure("Commands.CutViewKind","Only a section or an auxiliary view is made from a line.");
            var parent=sheet.Views.FirstOrDefault(v=>v.Id==parentId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            if(parent.StaleReason is not null||DrawingViewMap.Create(parent) is not {} map)
                throw CadMessage.Failure("Commands.ProjectedViewNeedsCurrentParent","Refresh the parent view before projecting from it.");
            var a=map.ToView(startPage);var b=map.ToView(endPage);var at=map.ToView(placePage);
            var (normal,offset)=DrawingSectionLines.Plane(parent,a,b,new(at.X-a.X,at.Y-a.Y));
            // A placement on the line itself has no side to be seen from.
            double side=(b.X-a.X)*(at.Y-a.Y)-(b.Y-a.Y)*(at.X-a.X);
            if(Math.Abs(side)<1e-9*Math.Max(1,double.Hypot(b.X-a.X,b.Y-a.Y)*double.Hypot(at.X-a.X,at.Y-a.Y)))
                throw CadMessage.Failure("Commands.CutViewPlaceBeside","Place the view beside the line, on the side it is seen from.");
            string name=kind==DrawingViewKind.Section?DrawingSectionLines.NextName(sheet):ViewName(kind,sheet.Views.Length+1);
            return TechnicalDrawingCommands.AddView(sheetId,Guid.NewGuid(),name,kind,placePage,parent.Scale,null,parent.Id,normal,
                kind==DrawingViewKind.Section?offset:0,sourceFrom:parent).PrepareAsync(context,token);
        }
    }
}
