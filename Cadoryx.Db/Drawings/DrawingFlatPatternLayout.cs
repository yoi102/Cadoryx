using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// 2026-12-10: what flat-pattern views add to the page: the note at each bend line (its tag when the view has a bend table), the bend
/// tables, and the sizes measured on the developed blank, in the sheet's caption language and unit.
/// </summary>
internal static class DrawingFlatPatternLayout
{
    internal static void Add(TechnicalDrawingSheet sheet,IReadOnlyDictionary<Guid,DrawingViewMap> maps,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels)
    {
        var language=sheet.Template?.Language??DrawingCaptionLanguage.English;double unit=SheetMetalFlatViews.UnitScale(sheet.Unit);string stale=DrawingCaptions.StaleTag(language);
        void Line(Point2d a,Point2d b,double width=.18,Guid? size=null)=>lines.Add(new(a,b,false,width){Dimension=size});
        foreach(var view in sheet.Views.Where(v=>v.Kind==DrawingViewKind.FlatPattern))
        {
            if(!maps.TryGetValue(view.Id,out var map)||SheetMetalFlatViews.Shown(view) is not {} shown)continue;
            bool tagged=sheet.BendTables.Any(t=>t.ViewId==view.Id);
            for(int i=0;i<shown.Bends.Length;i++)
            {
                var bend=shown.Bends[i];var a=map.ToPage(bend.Start);var b=map.ToPage(bend.End);
                double dx=b.X-a.X,dy=b.Y-a.Y,length=Math.Max(1e-9,double.Hypot(dx,dy));
                // Beside the middle of the line, on its upper side on paper.
                var side=new Point2d(dy/length,-dx/length);if(side.Y>0)side=new(-side.X,-side.Y);
                var middle=new Point2d((a.X+b.X)/2+side.X*1.2,(a.Y+b.Y)/2+side.Y*1.2);
                labels.Add(new(middle,tagged?SheetMetalFlatViews.Tag(i):SheetMetalFlatViews.Note(bend,language,unit),tagged?2.6:2.2));
            }
        }
        foreach(var table in sheet.BendTables)
        {
            var view=sheet.Views.FirstOrDefault(v=>v.Id==table.ViewId);var shown=view is null?null:SheetMetalFlatViews.Shown(view);
            var rows=shown is null?ImmutableArray<string[]>.Empty:SheetMetalFlatViews.Rows(shown,language,unit);
            double x=table.PositionMm.X,y=table.PositionMm.Y,width=DrawingBendTable.WidthMm,row=DrawingBendTable.RowMm;
            string units=sheet.Unit switch{LengthUnit.Centimeter=>"cm",LengthUnit.Meter=>"m",LengthUnit.Inch=>"in",_=>"mm"};
            labels.Add(new(new(x,y+4.5),table.Name+" · "+units+(view?.StaleReason is not null?"  "+stale:""),2.6,MaxWidthMm:width));y+=row;
            double height=row*(rows.Length+1);
            Line(new(x,y),new(x+width,y));Line(new(x,y+height),new(x+width,y+height));Line(new(x,y),new(x,y+height));
            var headings=SheetMetalFlatViews.Headings(language);double cell=x;
            for(int i=0;i<headings.Length;i++)
            {
                labels.Add(new(new(cell+1,y+5),headings[i],2.1,MaxWidthMm:SheetMetalFlatViews.ColumnsMm[i]-2));
                cell+=SheetMetalFlatViews.ColumnsMm[i];Line(new(cell,y),new(cell,y+height));
            }
            for(int r=0;r<rows.Length;r++)
            {
                double top=y+row*(r+1);Line(new(x,top),new(x+width,top));cell=x;
                for(int i=0;i<rows[r].Length;i++)
                {labels.Add(new(new(cell+1,top+5),rows[r][i],2.3,MaxWidthMm:SheetMetalFlatViews.ColumnsMm[i]-2));cell+=SheetMetalFlatViews.ColumnsMm[i];}
            }
        }
        foreach(var size in sheet.FlatSizes)
        {
            var view=sheet.Views.FirstOrDefault(v=>v.Id==size.ViewId);
            if(view is null||!maps.TryGetValue(view.Id,out var map)||SheetMetalFlatViews.Shown(view) is not {} shown)continue;
            string text=(size.Kind switch{DrawingFlatSizeKind.Radius=>"R",DrawingFlatSizeKind.Diameter=>"Ø",_=>""})+
                (Math.Abs(size.Value*unit)<5e-7?0:size.Value*unit).ToString("0.###",CultureInfo.InvariantCulture)+
                (size.StaleReason is not null||view.StaleReason is not null?"  "+stale:"");
            var at=size.TextPositionMm;labels.Add(new(at,text,3){Dimension=size.Id});
            void Tick(Point2d p){Line(new(p.X-.9,p.Y+.9),new(p.X+.9,p.Y-.9),.25,size.Id);}
            // Ends of the size on paper, from the blank as drawn.
            Point2d? Near(DrawingFlatPick? pick)
            {
                if(pick is not {} p)return null;
                try{var page=map.ToView(at);return map.ToPage(SheetMetalFlatViews.Entity(shown,p) is {IsRound:true} round&&size.Kind is not (DrawingFlatSizeKind.Radius or DrawingFlatSizeKind.Diameter)?
                    round.Center:SheetMetalFlatViews.Entity(shown,p).Nearest(page));}
                catch(CadValidationException){return null;}
            }
            if(size.Kind is DrawingFlatSizeKind.OverallWidth or DrawingFlatSizeKind.OverallHeight or DrawingFlatSizeKind.Horizontal or DrawingFlatSizeKind.Vertical)
            {
                bool horizontal=size.Kind is DrawingFlatSizeKind.OverallWidth or DrawingFlatSizeKind.Horizontal;
                Point2d first,second;
                if(size.Kind is DrawingFlatSizeKind.OverallWidth or DrawingFlatSizeKind.OverallHeight)
                {
                    var (min,max)=shown.Extent();first=map.ToPage(min);second=map.ToPage(horizontal?new(max.X,min.Y):new(min.X,max.Y));
                }
                else if(Near(size.First) is {} p&&Near(size.Second) is {} q){first=p;second=q;}
                else continue;
                // The size line runs beside the text; extension lines come from the measured ends.
                if(horizontal)
                {
                    double y=at.Y+1;var a=new Point2d(first.X,y);var b=new Point2d(second.X,y);
                    Line(first,a,.13,size.Id);Line(second,b,.13,size.Id);Line(a,b,.18,size.Id);Tick(a);Tick(b);
                }
                else
                {
                    double x=at.X-1.5;var a=new Point2d(x,first.Y);var b=new Point2d(x,second.Y);
                    Line(first,a,.13,size.Id);Line(second,b,.13,size.Id);Line(a,b,.18,size.Id);Tick(a);Tick(b);
                }
                continue;
            }
            // A length, distance, radius or diameter: leaders from the text to what it measures.
            foreach(var end in new[]{Near(size.First),size.Second==size.First?null:Near(size.Second)}.OfType<Point2d>())
                Line(new(at.X,at.Y-1),end,.13,size.Id);
        }
    }
}
