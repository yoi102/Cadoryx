using Cadoryx.Db.Drawings;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>2026-12-09: one choice of what the drawing window's model items command brings into views.</summary>
public sealed record DrawingModelItemSourceOption(DrawingModelItemSources Sources,string Name);

/// <summary>2026-12-09: the model items choices of both drawing windows: sketch dimensions, feature dimensions, or both (the default).</summary>
public static class DrawingModelItemSourceOptions
{
    public static IReadOnlyList<DrawingModelItemSourceOption> All=>
    [
        new(DrawingModelItemSources.Both,Strings.DrawingModelItemSourceBoth),
        new(DrawingModelItemSources.Sketch,Strings.DrawingModelItemSourceSketch),
        new(DrawingModelItemSources.Features,Strings.DrawingModelItemSourceFeatures)
    ];
}
