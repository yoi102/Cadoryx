using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

internal static class DrawingAnnotationLayout
{
    internal static void Add(TechnicalDrawingSheet sheet,IReadOnlyDictionary<Guid,DrawingViewMap> maps,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels,
        Func<DefinitionId,string,string?>? property=null)
    {
        string stale=DrawingCaptions.StaleTag(sheet);
        void Line(double x1,double y1,double x2,double y2,double width=.18)=>lines.Add(new(new(x1,y1),new(x2,y2),false,width));
        void Rect(double x,double y,double w,double h){Line(x,y,x+w,y);Line(x+w,y,x+w,y+h);Line(x+w,y+h,x,y+h);Line(x,y+h,x,y);}
        void Circle(double x,double y,double r,double begin=0,double end=Math.Tau)
        {
            for(int i=0;i<48;i++){double a=begin+(end-begin)*i/48,b=begin+(end-begin)*(i+1)/48;Line(x+r*Math.Cos(a),y+r*Math.Sin(a),x+r*Math.Cos(b),y+r*Math.Sin(b));}
        }
        Point2d? Anchor(Guid viewId,DrawingTopologyReference reference,Vector3d? localPoint=null)
        {
            var view=sheet.Views.Single(v=>v.Id==viewId);
            if(!maps.TryGetValue(viewId,out var map))return null;
            var source=view.Sources.FirstOrDefault(s=>s.Path.Equals(reference.Path)&&s.Body==reference.BodyId);
            if(source is null)return null;
            var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.Single(v=>v.Id==view.ParentView):view;
            var point=DrawingPageLayout.ProjectDatum(projection,source.WorldTransform.Apply(localPoint??reference.LocalPoint));
            return map.ToPage(point);
        }
        void Leader(Guid view,DrawingTopologyReference reference,Point2d end,bool datum=false,Vector3d? localPoint=null)
        {
            if(Anchor(view,reference,localPoint) is not {} anchor)return;
            double dx=end.X-anchor.X,dy=end.Y-anchor.Y,length=Math.Sqrt(dx*dx+dy*dy);
            if(length<1e-6)return;dx/=length;dy/=length;
            double baseX=anchor.X+dx*2,baseY=anchor.Y+dy*2;
            Line(anchor.X,anchor.Y,end.X,end.Y);
            Line(anchor.X,anchor.Y,baseX-dy,baseY+dx);Line(anchor.X,anchor.Y,baseX+dy,baseY-dx);
            if(datum)Line(baseX-dy,baseY+dx,baseX+dy,baseY-dx);
        }
        Point2d BoxConnection(Guid view,DrawingTopologyReference reference,Point2d topLeft,double width,Vector3d? localPoint=null)
        {
            var center=new Point2d(topLeft.X+width/2,topLeft.Y+3.5);
            if(Anchor(view,reference,localPoint) is not {} anchor)return center;
            double dx=anchor.X-center.X,dy=anchor.Y-center.Y;
            double ratio=Math.Min(Math.Abs(dx)<1e-9?double.PositiveInfinity:width/2/Math.Abs(dx),
                Math.Abs(dy)<1e-9?double.PositiveInfinity:3.5/Math.Abs(dy));
            return !double.IsFinite(ratio)?center:new(center.X+dx*ratio,center.Y+dy*ratio);
        }
        foreach(var datum in sheet.DatumSymbols)
        {
            var p=datum.PositionMm;double width=Math.Max(8,datum.Name.Length*3+3);
            Vector3d? center=datum.PlanarSizeEvidence is {} planar?planar.Origin:
                datum.SizeEvidence is {} size?size.Origin+size.Direction*(size.LengthMm/2):null;
            Rect(p.X,p.Y,width,7);Leader(datum.ViewId,datum.Source,BoxConnection(datum.ViewId,datum.Source,p,width,center),true,center);
            labels.Add(new(new(p.X+2,p.Y+5),datum.Name,3));
            if(datum.StaleReason is not null)labels.Add(new(new(p.X,p.Y-1),stale,2));
        }
        void Arrow(double x,double y)
        {Line(x-2,y+2,x+2,y-2);Line(x+2,y-2,x-.2,y-2);Line(x+2,y-2,x+2,y+.2);}
        void Symbol(DrawingGeometricCharacteristic kind,double x,double y)
        {
            switch(kind)
            {
                case DrawingGeometricCharacteristic.Straightness:Line(x-2.4,y,x+2.4,y);break;
                case DrawingGeometricCharacteristic.Flatness:
                    Line(x-2.4,y+1.3,x+1.2,y+1.3);Line(x+1.2,y+1.3,x+2.4,y-1.3);Line(x+2.4,y-1.3,x-1.2,y-1.3);Line(x-1.2,y-1.3,x-2.4,y+1.3);break;
                case DrawingGeometricCharacteristic.Circularity:Circle(x,y,2);break;
                case DrawingGeometricCharacteristic.Cylindricity:
                    Circle(x,y,1.6);Line(x-3,y+2,x-1.8,y-2);Line(x+1.8,y+2,x+3,y-2);break;
                case DrawingGeometricCharacteristic.ProfileLine:Circle(x,y+1.5,2.4,Math.PI,Math.Tau);break;
                case DrawingGeometricCharacteristic.ProfileSurface:Circle(x,y+1.5,2.4,Math.PI,Math.Tau);Line(x-2.4,y+1.5,x+2.4,y+1.5);break;
                case DrawingGeometricCharacteristic.Parallelism:Line(x-2,y+2,x,y-2);Line(x,y+2,x+2,y-2);break;
                case DrawingGeometricCharacteristic.Perpendicularity:Line(x-2.4,y+1.6,x+2.4,y+1.6);Line(x,y+1.6,x,y-2);break;
                case DrawingGeometricCharacteristic.Angularity:Line(x-2,y+1.8,x+2.4,y+1.8);Line(x-2,y+1.8,x+.6,y-2);break;
                case DrawingGeometricCharacteristic.Position:Circle(x,y,1.8);Line(x-2.5,y,x+2.5,y);Line(x,y-2.5,x,y+2.5);break;
                case DrawingGeometricCharacteristic.CircularRunout:Arrow(x,y);break;
                case DrawingGeometricCharacteristic.TotalRunout:Arrow(x-1,y-1);Arrow(x+1,y+1);Line(x-3,y+1,x-1,y+3);break;
            }
        }
        foreach(var frame in sheet.ControlFrames)
        {
            var p=frame.PositionMm;double x=p.X;
            Rect(x,p.Y,8,7);Symbol(frame.Characteristic,x+4,p.Y+3.5);x+=8;
            double conversion=sheet.Unit switch{LengthUnit.Centimeter=>.1,LengthUnit.Meter=>.001,LengthUnit.Inch=>1/25.4,_=>1};
            string tolerance=(frame.ToleranceMm*conversion).ToString("0.#########",CultureInfo.InvariantCulture);
            double width=Math.Max(12,tolerance.Length*2.5+4)+(frame.DiameterZone?5:0)+(frame.MaterialCondition!=DrawingMaterialCondition.None?6:0);
            Rect(x,p.Y,width,7);double textX=x+2;
            if(frame.DiameterZone){Circle(textX+1.5,p.Y+3.5,1.5);Line(textX,p.Y+5.5,textX+3,p.Y+1.5);textX+=5;}
            labels.Add(new(new(textX,p.Y+5),tolerance,2.8));
            if(frame.MaterialCondition!=DrawingMaterialCondition.None)
            {Circle(x+width-3,p.Y+3.5,2.1);labels.Add(new(new(x+width-4.2,p.Y+4.5),frame.MaterialCondition==DrawingMaterialCondition.Maximum?"M":"L",2.3));}
            x+=width;
            foreach(var group in frame.OrderedDatumGroups)
            {
                var cells=group.References.Select(r=>(Reference:r,Name:sheet.DatumSymbols.Single(d=>d.Id==r.Id).Name)).ToArray();
                width=cells.Sum(c=>Math.Max(8,c.Name.Length*3+3)+(c.Reference.BoundaryCondition!=DrawingMaterialCondition.None?6:0))+(cells.Length-1)*3;
                Rect(x,p.Y,width,7);double cursor=x;
                for(int i=0;i<cells.Length;i++)
                {
                    var cell=cells[i];double cellWidth=Math.Max(8,cell.Name.Length*3+3)+(cell.Reference.BoundaryCondition!=DrawingMaterialCondition.None?6:0);
                    labels.Add(new(new(cursor+2,p.Y+5),cell.Name,3));
                    if(cell.Reference.BoundaryCondition!=DrawingMaterialCondition.None)
                    {Circle(cursor+cellWidth-3,p.Y+3.5,2.1);labels.Add(new(new(cursor+cellWidth-4.2,p.Y+4.5),cell.Reference.BoundaryCondition==DrawingMaterialCondition.Maximum?"M":"L",2.3));}
                    cursor+=cellWidth;
                    if(i<cells.Length-1){labels.Add(new(new(cursor,p.Y+5),"-",3));cursor+=3;}
                }
                x+=width;
            }
            Vector3d? axis=frame.PlanarSizeEvidence is {} planar?planar.Origin:
                frame.SizeEvidence is {} proof?proof.Origin+proof.Direction*(proof.LengthMm/2):null;
            Leader(frame.ViewId,frame.Source,BoxConnection(frame.ViewId,frame.Source,p,x-p.X,axis),localPoint:axis);
            if(frame.StaleReason is not null)labels.Add(new(new(p.X,p.Y-1),stale,2));
        }
        foreach(var balloon in sheet.Balloons)
        {
            var p=balloon.PositionMm;Circle(p.X,p.Y,4);
            var anchor=Anchor(balloon.ViewId,balloon.Source)??new Point2d(p.X-4,p.Y);
            double dx=anchor.X-p.X,dy=anchor.Y-p.Y,length=Math.Sqrt(dx*dx+dy*dy);
            if(length>4)Leader(balloon.ViewId,balloon.Source,new(p.X+4*dx/length,p.Y+4*dy/length));
            string number=balloon.ItemNumber.ToString(CultureInfo.InvariantCulture);
            labels.Add(new(new(p.X-number.Length*.85,p.Y+1),number,2.8));
            if(balloon.StaleReason is not null)labels.Add(new(new(p.X-4,p.Y-5),stale,2));
        }
        void WeldDetail(DrawingWeldSymbol weld,DrawingWeldDetail detail,Point2d knee,double mid,double end)
        {
            // ISO 2553 system A: the other side stands on a dashed line; a weld on both sides needs none.
            double dashed=knee.Y+1.5;
            if(detail.Side!=DrawingWeldSide.Both)lines.Add(new(new(knee.X,dashed),new(end,dashed),true,.18));
            void One(double y,double up)
            {
                // Symbol coordinates: x from its middle, h upwards from the reference line.
                void L(double x1,double h1,double x2,double h2)=>Line(mid+x1,y-up*h1,mid+x2,y-up*h2);
                void Arc(double cx,double ch,double r,double begin,double end2)
                {for(int i=0;i<12;i++){double a=begin+(end2-begin)*i/12,b=begin+(end2-begin)*(i+1)/12;L(cx+r*Math.Cos(a),ch+r*Math.Sin(a),cx+r*Math.Cos(b),ch+r*Math.Sin(b));}}
                double top=3.5;
                switch(detail.Kind)
                {
                    case DrawingWeldKind.SquareButt:L(-.7,0,-.7,3.5);L(.7,0,.7,3.5);break;
                    case DrawingWeldKind.VButt:L(-2,3.5,0,0);L(0,0,2,3.5);break;
                    case DrawingWeldKind.BevelButt:L(-.5,0,-.5,3.5);L(-.5,0,2,3.5);break;
                    case DrawingWeldKind.UButt:L(0,0,0,1.5);Arc(0,3.5,2,Math.PI,2*Math.PI);break;
                    case DrawingWeldKind.JButt:L(-.5,0,-.5,3.5);Arc(-.5,3.5,2,1.5*Math.PI,2*Math.PI);break;
                    case DrawingWeldKind.Plug:L(-2,0,-2,2.5);L(-2,2.5,2,2.5);L(2,2.5,2,0);top=2.5;break;
                    case DrawingWeldKind.Spot:Arc(0,1.75,1.75,0,2*Math.PI);break;
                    case DrawingWeldKind.Seam:Arc(0,1.75,1.75,0,2*Math.PI);L(-2.6,1.25,2.6,1.25);L(-2.6,2.25,2.6,2.25);break;
                    default:L(0,0,0,3.5);L(0,3.5,3,0);break;
                }
                if(detail.Contour==DrawingWeldContour.Flat)L(-2,top+.9,2,top+.9);
                else if(detail.Contour!=DrawingWeldContour.None)
                {bool convex=detail.Contour==DrawingWeldContour.Convex;Arc(0,top+(convex?.2:2.2),1.4,convex?.2:Math.PI+.2,convex?Math.PI-.2:2*Math.PI-.2);}
                double text=up>0?y-1:y+3.2;string size=weld.IsFillet?weld.ThroatText+" "+weld.LegText:FormattableString.Invariant($"{(detail.Kind is DrawingWeldKind.Plug or DrawingWeldKind.Spot or DrawingWeldKind.Seam?"":"s")}{weld.LegMm:0.##}");
                labels.Add(new(new(mid-3.5-size.Length*1.5,text),size,2.6));
                if(detail.LengthText.Length>0)labels.Add(new(new(mid+4,text),detail.LengthText,2.6));
            }
            if(detail.Side!=DrawingWeldSide.Other)One(knee.Y,1);
            if(detail.Side==DrawingWeldSide.Other)One(dashed,-1);
            if(detail.Side==DrawingWeldSide.Both)One(knee.Y,-1);
            if(detail.FieldWeld){Line(knee.X,knee.Y,knee.X,knee.Y-8);Line(knee.X,knee.Y-8,knee.X+3,knee.Y-6.5);Line(knee.X+3,knee.Y-6.5,knee.X,knee.Y-5);}
            if(detail.Tail.Length>0)
            {Line(end,knee.Y,end+3,knee.Y-3);Line(end,knee.Y,end+3,knee.Y+3);labels.Add(new(new(end+4,knee.Y+1),detail.Tail,2.4));}
        }
        foreach(var mark in sheet.CentreMarks)
        {
            if(mark.Size is not {} size||!maps.TryGetValue(mark.ViewId,out var map))continue;
            var view=sheet.Views.Single(v=>v.Id==mark.ViewId);
            if(view.Sources.FirstOrDefault(s=>s.Path.Equals(mark.Source.Path)&&s.Body==mark.Source.BodyId) is not {} source)continue;
            var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.Single(v=>v.Id==view.ParentView):view;
            Point2d OnPage(Vector3d local)=>map.ToPage(DrawingPageLayout.ProjectDatum(projection,source.WorldTransform.Apply(local)));
            void Centre(Point2d a,Point2d b)
            {if(view.Kind!=DrawingViewKind.Detail||Math.Max(double.Hypot(a.X-view.CenterMm.X,a.Y-view.CenterMm.Y),double.Hypot(b.X-view.CenterMm.X,b.Y-view.CenterMm.Y))<=view.DetailRadius*view.Scale)lines.Add(new(a,b,false,.13,true));}
            var from=DrawingPageLayout.ProjectDatum(projection,source.WorldTransform.Apply(size.Origin));
            var to=DrawingPageLayout.ProjectDatum(projection,source.WorldTransform.Apply(size.Origin+size.Direction*size.LengthMm));
            var p=OnPage(size.Origin);var q=OnPage(size.Origin+size.Direction*size.LengthMm);
            if(double.Hypot(to.X-from.X,to.Y-from.Y)<1e-6*Math.Max(1,size.LengthMm))
            {
                double reach=size.DiameterMm/2*view.Scale+mark.ExtensionMm;
                Centre(new(p.X-reach,p.Y),new(p.X+reach,p.Y));Centre(new(p.X,p.Y-reach),new(p.X,p.Y+reach));
            }
            else
            {
                double dx=q.X-p.X,dy=q.Y-p.Y,length=double.Hypot(dx,dy);if(length<1e-9)continue;dx*=mark.ExtensionMm/length;dy*=mark.ExtensionMm/length;
                Centre(new(p.X-dx,p.Y-dy),new(q.X+dx,q.Y+dy));
            }
            if(mark.StaleReason is not null)labels.Add(new(new(p.X+1,p.Y-1),stale,2));
        }
        if(!sheet.Revisions.IsEmpty&&sheet.RevisionTablePositionMm is {} revisions)
        {
            string Caption(string en,string zh,string ja)=>sheet.Template?.Language switch
                {DrawingCaptionLanguage.Chinese=>zh,DrawingCaptionLanguage.Japanese=>ja,_=>en};
            double[] columns=[0,12,72,92,TechnicalDrawingSheet.RevisionTableWidthMm];double height=sheet.RevisionTableHeightMm;
            Rect(revisions.X,revisions.Y,TechnicalDrawingSheet.RevisionTableWidthMm,height);
            foreach(double x in columns[1..4])Line(revisions.X+x,revisions.Y,revisions.X+x,revisions.Y+height);
            void Row(int row,string[] cells)
            {
                double y=revisions.Y+6*row;if(row>0)Line(revisions.X,y,revisions.X+TechnicalDrawingSheet.RevisionTableWidthMm,y);
                for(int i=0;i<4;i++)labels.Add(new(new(revisions.X+columns[i]+1,y+4.3),cells[i],2.4,MaxWidthMm:columns[i+1]-columns[i]-2));
            }
            Row(0,[Caption("Rev","版次","改訂"),Caption("Description","更改内容","変更内容"),Caption("Date","日期","日付"),Caption("By","签名","担当")]);
            for(int i=0;i<sheet.Revisions.Length;i++){var r=sheet.Revisions[i];Row(i+1,[r.Mark,r.Description,r.Date,r.By]);}
        }
        foreach(var weld in sheet.WeldSymbols)
        {
            // Arrow line from the bead to the knee, then a 24 mm reference line with the fillet triangle standing on it (ISO 2553).
            var knee=weld.PositionMm;double end=knee.X+24,mid=knee.X+12;
            Leader(weld.ViewId,weld.Source,knee);Line(knee.X,knee.Y,end,knee.Y,.25);
            if(weld.Detail is {} detail)WeldDetail(weld,detail,knee,mid,end);
            else
            {
            Line(mid-2.5,knee.Y,mid,knee.Y-3.5);Line(mid,knee.Y-3.5,mid,knee.Y);
            labels.Add(new(new(mid-3-weld.ThroatText.Length*1.6,knee.Y-1),weld.ThroatText,2.6));
            labels.Add(new(new(mid+1.5,knee.Y-1),weld.LegText,2.6));
            }
            if(weld.AllAround)Circle(knee.X,knee.Y,1.5);
            if(weld.StaleReason is not null)labels.Add(new(new(knee.X,knee.Y+4),stale,2));
        }
        foreach(var finish in sheet.SurfaceFinishSymbols)
        {
            // ISO 1302: a leader to the face, a short leg down to the point and a long leg up at 60 degrees; a bar closes the
            // triangle when material must be removed. Ra is written above the long leg.
            var tip=finish.PositionMm;double h=3.5;
            Leader(finish.ViewId,finish.Source,tip);
            Line(tip.X-h*.58,tip.Y-h,tip.X,tip.Y);Line(tip.X,tip.Y,tip.X+h*1.15,tip.Y-2*h);
            if(finish.MaterialRemoval)Line(tip.X-h*.58,tip.Y-h,tip.X+h*.58,tip.Y-h);
            Line(tip.X+h*1.15,tip.Y-2*h,tip.X+h*1.15+8,tip.Y-2*h);
            labels.Add(new(new(tip.X+h*1.15+.5,tip.Y-2*h-.8),finish.RaText,2.5));
            if(finish.StaleReason is not null)labels.Add(new(new(tip.X,tip.Y+4),stale,2));
        }
        // 2026-12-10: a sheet with its own parts list columns draws them; the older three columns stay as they were.
        if(sheet.PartsTablePositionMm is {} own&&!sheet.PartsListColumns.IsDefaultOrEmpty)DrawingPartsListColumns.Add(sheet,own,property,lines,labels);
        else if(sheet.PartsTablePositionMm is {} table)
        {
            string Caption(string en,string zh,string ja)=>sheet.Template?.Language switch
                {DrawingCaptionLanguage.Chinese=>zh,DrawingCaptionLanguage.Japanese=>ja,_=>en};
            // The parts list from the bill of materials when the sheet has one (2026-12-09), else one row per balloon number.
            var rows=!sheet.PartsList.IsDefaultOrEmpty?sheet.PartsList.Select(r=>(ItemNumber:r.ItemNumber,PartName:r.Name,Quantity:r.Quantity)).ToArray():
                sheet.Balloons.GroupBy(b=>b.ItemNumber).OrderBy(g=>g.Key).Select(g=>g.First()).Select(b=>(b.ItemNumber,b.PartName,b.Quantity)).ToArray();
            Rect(table.X,table.Y,70,7*(rows.Length+1));Line(table.X+10,table.Y,table.X+10,table.Y+7*(rows.Length+1));Line(table.X+58,table.Y,table.X+58,table.Y+7*(rows.Length+1));
            labels.Add(new(new(table.X+1,table.Y+5),Caption("Item","序号","番号"),2.4,MaxWidthMm:8));
            labels.Add(new(new(table.X+12,table.Y+5),Caption("Part","零件","部品"),2.4,MaxWidthMm:44));
            labels.Add(new(new(table.X+60,table.Y+5),Caption("Qty","数量","数量"),2.4,MaxWidthMm:8));
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];double y=table.Y+(i+1)*7;Line(table.X,y,table.X+70,y);
                labels.Add(new(new(table.X+1,y+5),row.ItemNumber.ToString(CultureInfo.InvariantCulture),2.6,MaxWidthMm:8));
                labels.Add(new(new(table.X+12,y+5),row.PartName,2.6,MaxWidthMm:44));
                labels.Add(new(new(table.X+60,y+5),row.Quantity.ToString(CultureInfo.InvariantCulture),2.6,MaxWidthMm:8));
            }
        }
    }
}
