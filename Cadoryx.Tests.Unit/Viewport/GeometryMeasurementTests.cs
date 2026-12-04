using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// 2026-12-04, third batch (as FreeCAD's measure reads what is picked): one click on an edge or a face gives its length or area and,
/// for a circle, an arc, a cylinder or a sphere, its radius and diameter. Here what the review panel shows of a measured edge or
/// face; the picking itself is in the window tests.
/// </summary>
public sealed class GeometryMeasurementTests
{
    private static string Shown(DocumentReviewViewModel review)=>string.Join(" | ",review.Rows.Select(row=>row.Name+" "+row.Value));

    [Fact]
    public async Task AMeasuredEdgeOrFaceShowsItsKindSizeAndRadii()
    {
        var culture=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
        var kernel=new NoGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Measure"),assets,kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var review=document.Review;
            // Outside the mode a measured shape is not taken.
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Line,true,40));Assert.Empty(review.Rows);Assert.Null(review.GeometryMeasurementResult);

            review.StartViewportMeasurementCommand.Execute("Geometry");
            Assert.True(review.IsViewportMeasurement);Assert.Equal(ViewportMeasurementMode.Geometry,review.ViewportMeasurementMode);
            Assert.Equal(Strings.MeasureGeometryHint,review.MeasurementStatus);Assert.Equal(Strings.MeasureGeometryHint,review.ViewportReviewHint);

            review.AcceptViewportGeometry(new(MeasuredShapeKind.Line,true,40));
            Assert.Equal("对象 直线边 | 长度 40.000 mm",Shown(review));Assert.Equal(Strings.MeasurementPickAgain,review.MeasurementStatus);
            // The next click replaces the last result: a whole circle, then an arc of a quarter of it.
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Circle,true,2*Math.PI*10,10,null,360));
            Assert.Equal("对象 整圆 | 长度 62.832 mm | 半径 10.000 mm | 直径 20.000 mm",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Circle,true,Math.PI*5,10,null,90));
            Assert.Equal("对象 圆弧 | 长度 15.708 mm | 半径 10.000 mm | 直径 20.000 mm | 圆弧角 90.000°",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Ellipse,true,48.442,10,5));
            Assert.Equal("对象 椭圆边 | 长度 48.442 mm | 长半径 10.000 mm | 短半径 5.000 mm",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Curve,true,12.5));Assert.Equal("对象 曲线边 | 长度 12.500 mm",Shown(review));

            review.AcceptViewportGeometry(new(MeasuredShapeKind.Plane,false,1200));Assert.Equal("对象 平面 | 面积 1200.000 mm²",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Cylinder,false,2*Math.PI*8*30,8));
            Assert.Equal("对象 圆柱面 | 面积 1507.964 mm² | 半径 8.000 mm | 直径 16.000 mm",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Sphere,false,4*Math.PI*25,5));
            Assert.Equal("对象 球面 | 面积 314.159 mm² | 半径 5.000 mm | 直径 10.000 mm",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Cone,false,500,null,null,30));Assert.Equal("对象 圆锥面 | 面积 500.000 mm² | 半锥角 30.000°",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Torus,false,3947.842,20,5));
            Assert.Equal("对象 圆环面 | 面积 3947.842 mm² | 长半径 20.000 mm | 短半径 5.000 mm",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Surface,false,77));Assert.Equal("对象 曲面 | 面积 77.000 mm²",Shown(review));

            // What cannot be a measurement is refused in words and keeps the last result.
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Plane,true,10));
            Assert.Equal(Strings.MeasurePickEdgeOrFace,review.MeasurementStatus);Assert.Equal("对象 曲面 | 面积 77.000 mm²",Shown(review));
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Line,true,double.NaN));Assert.Equal("对象 曲面 | 面积 77.000 mm²",Shown(review));
            review.RejectViewportMeasurementPick("MeasurePickEdgeOrFace");Assert.Equal(Strings.MeasurePickEdgeOrFace,review.MeasurementStatus);

            // The interface language changes the words, not the numbers; leaving the mode forgets the result.
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Cylinder,false,2*Math.PI*8*30,8));
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("en");review.RefreshLanguage();
            Assert.Equal("Picked Cylindrical face | Area 1507.964 mm² | Radius 8.000 mm | Diameter 16.000 mm",Shown(review));
            review.EndViewportReview();Assert.Null(review.GeometryMeasurementResult);Assert.False(review.IsViewportMeasurement);
            // Another measurement starts empty.
            review.StartViewportMeasurementCommand.Execute("Distance");Assert.Empty(review.Rows);Assert.Null(review.GeometryMeasurementResult);
            review.AcceptViewportGeometry(new(MeasuredShapeKind.Line,true,40));Assert.Empty(review.Rows);
            Assert.False(session.CanUndo);Assert.Equal(0,assets.Count);
        }
        finally{CultureInfo.CurrentUICulture=culture;document.Detach();}
    }

    [Fact]
    public void AMeasuredShapeIsAnEdgeOrAFaceWithFiniteDimensions()
    {
        new ViewportGeometryMeasurement(MeasuredShapeKind.Circle,true,31.4,5,null,360).Validate();
        Assert.False(new ViewportGeometryMeasurement(MeasuredShapeKind.Circle,true,31.4,5,null,360).IsArc);
        Assert.True(new ViewportGeometryMeasurement(MeasuredShapeKind.Circle,true,7.85,5,null,90).IsArc);
        Assert.False(new ViewportGeometryMeasurement(MeasuredShapeKind.Cone,false,10,null,null,30).IsArc);
        foreach(var wrong in new ViewportGeometryMeasurement[]
        {
            new(MeasuredShapeKind.Cylinder,true,10),new(MeasuredShapeKind.Line,false,10),new((MeasuredShapeKind)99,true,10),
            new(MeasuredShapeKind.Line,true,-1),new(MeasuredShapeKind.Circle,true,10,-2),new(MeasuredShapeKind.Circle,true,10,double.PositiveInfinity),
        })
            Assert.ThrowsAny<Exception>(wrong.Validate);
        Assert.Equal(1,ViewportMeasurement.RequiredPicks(ViewportMeasurementMode.Geometry));
    }

    private sealed class NoGeometryKernel : IGeometryKernel
    {
        public string Version=>"Geometry measurement tests must not evaluate geometry";
        public bool Supports(GeometryRecipe recipe)=>false;
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Unexpected geometry evaluation.");
        public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
}
