using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

// The production viewport uses these same ownership boundaries. These fault
// injections prove managed lifetime/error handling, not native pixels or HWNDs.
public sealed class ViewportPreviewResourceTests
{
    [Theory, InlineData("create"), InlineData("display"), InlineData("configure")]
    public void FailedPreparationKeepsCurrentPreviewAndReleasesEveryReturnedOwner(string stage)
    {
        var calls = new List<string>();
        Resource? shape = new("old shape", calls), presentation = new("old presentation", calls);
        var oldShape = shape; var oldPresentation = presentation;
        var nextShape = new Resource("new shape", calls);
        var nextPresentation = new Resource("new presentation", calls);
        var primary = new IOException(stage);
        var error = Assert.Throws<IOException>(() =>
        {
            var next = OcctViewport.PreparePreviewResources(
                () => stage == "create" ? throw primary : nextShape,
                _ => stage == "display" ? throw primary : nextPresentation,
                _ => { if (stage == "configure") throw primary; });
            OcctViewport.CommitPreviewResources(ref shape, ref presentation, next.Shape, next.Presentation,
                () => calls.Add("redraw"));
        });
        Assert.Same(primary, error); Assert.Same(oldShape, shape); Assert.Same(oldPresentation, presentation);
        Assert.Equal(0, oldShape.Disposed); Assert.Equal(0, oldPresentation.Disposed);
        Assert.Equal(stage == "create" ? 0 : 1, nextShape.Disposed);
        Assert.Equal(stage == "configure" ? 1 : 0, nextPresentation.Disposed);
        Assert.DoesNotContain("redraw", calls);
        if (stage == "configure") Assert.Equal(new[] { "new presentation", "new shape" }, calls);
    }

    [Fact]
    public void FailedConfigurationPreservesPrimaryAndBothReleaseFailures()
    {
        var calls = new List<string>();
        var shape = new Resource("shape", calls) { FailDispose = true };
        var presentation = new Resource("presentation", calls) { FailDispose = true };
        var primary = new IOException("configure");
        var error = Assert.Throws<IOException>(() => OcctViewport.PreparePreviewResources(
            () => shape, _ => presentation, _ => throw primary));
        Assert.Same(primary, error);
        var failures = Assert.IsType<List<Exception>>(error.Data["Cadoryx.Rendering.CleanupFailures"]);
        Assert.Equal(new[] { "presentation", "shape" }, failures.Select(f => f.Message));
        Assert.Equal(1, shape.Disposed); Assert.Equal(1, presentation.Disposed);
    }

    [Fact]
    public void FailureObservationRunsBeforeCleanupAndCannotPreventEitherRelease()
    {
        var calls = new List<string>();
        var shape = new Resource("shape", calls) { FailDispose = true };
        var presentation = new Resource("presentation", calls) { FailDispose = true };
        var primary = new IOException("configure");
        var error = Assert.Throws<IOException>(() => OcctViewport.PreparePreviewResources(
            () => shape, _ => presentation, _ => throw primary,
            failure => { Assert.Same(primary, failure); calls.Add("observe"); throw new IOException("observe"); }));
        Assert.Same(primary, error);
        Assert.Equal(new[] { "observe", "presentation", "shape" }, calls);
        var failures = Assert.IsType<List<Exception>>(error.Data["Cadoryx.Rendering.CleanupFailures"]);
        Assert.Equal(new[] { "observe", "presentation", "shape" }, failures.Select(f => f.Message));
    }

    [Fact]
    public void SuccessfulPreparationKeepsBothOwnersUntilTheConfiguredCandidateIsCommitted()
    {
        var calls = new List<string>();
        var shape = new Resource("shape", calls); var presentation = new Resource("presentation", calls);
        var next = OcctViewport.PreparePreviewResources(() => shape, received =>
        { Assert.Same(shape, received); calls.Add("display"); return presentation; },
            received => { Assert.Same(presentation, received); calls.Add("configure"); });
        Assert.Same(shape, next.Shape); Assert.Same(presentation, next.Presentation);
        Assert.Equal(new[] { "display", "configure" }, calls);
        Assert.Equal(0, shape.Disposed); Assert.Equal(0, presentation.Disposed);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void ReplacementTransfersBeforeReleaseAndCancellationDetachesBothOwners(bool clear)
    {
        var calls = new List<string>();
        Resource? shape = new("old shape", calls), presentation = new("old presentation", calls);
        var oldShape = shape; var oldPresentation = presentation;
        var nextShape = clear ? null : new Resource("next shape", calls);
        var nextPresentation = clear ? null : new Resource("next presentation", calls);
        oldPresentation.OnDispose = () => { Assert.Same(nextShape, shape); Assert.Same(nextPresentation, presentation); };
        OcctViewport.CommitPreviewResources(ref shape, ref presentation, nextShape, nextPresentation,
            () => calls.Add("redraw"));
        Assert.Same(nextShape, shape); Assert.Same(nextPresentation, presentation);
        Assert.Equal(new[] { "old presentation", "old shape", "redraw" }, calls);
        Assert.Equal(1, oldShape.Disposed); Assert.Equal(1, oldPresentation.Disposed);
        Assert.Equal(0, nextShape?.Disposed ?? 0); Assert.Equal(0, nextPresentation?.Disposed ?? 0);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void ReleaseAndRedrawFailuresNeverLeaveDisposedOldOwnersInTheViewport(bool clear)
    {
        var calls = new List<string>();
        Resource? shape = new("old shape", calls) { FailDispose = true };
        Resource? presentation = new("old presentation", calls) { FailDispose = true };
        var nextShape = clear ? null : new Resource("next shape", calls);
        var nextPresentation = clear ? null : new Resource("next presentation", calls);
        var error = Assert.Throws<IOException>(() => OcctViewport.CommitPreviewResources(
            ref shape, ref presentation, nextShape, nextPresentation,
            () => { calls.Add("redraw"); throw new IOException("redraw"); }));
        Assert.Equal("old presentation", error.Message);
        Assert.Equal(new[] { "old presentation", "old shape", "redraw" }, calls);
        Assert.Same(nextShape, shape); Assert.Same(nextPresentation, presentation);
        Assert.Equal(true, error.Data["Cadoryx.Rendering.PreviewReplacementCommitted"]);
        var failures = Assert.IsType<List<Exception>>(error.Data["Cadoryx.Rendering.CleanupFailures"]);
        Assert.Equal(new[] { "old shape", "redraw" }, failures.Select(f => f.Message));
    }

    [Fact]
    public void ARedrawFailureAfterCommitRetainsTheNewOwnersForLaterCleanup()
    {
        var calls = new List<string>(); Resource? shape = null, presentation = null;
        var nextShape = new Resource("next shape", calls); var nextPresentation = new Resource("next presentation", calls);
        var error = Assert.Throws<IOException>(() => OcctViewport.CommitPreviewResources(
            ref shape, ref presentation, nextShape, nextPresentation, () => throw new IOException("redraw")));
        Assert.Equal(true, error.Data["Cadoryx.Rendering.PreviewReplacementCommitted"]);
        Assert.Same(nextShape, shape); Assert.Same(nextPresentation, presentation);
        OcctViewport.CommitPreviewResources(ref shape, ref presentation, null, null, () => { });
        Assert.Equal(1, nextShape.Disposed); Assert.Equal(1, nextPresentation.Disposed);
        Assert.Null(shape); Assert.Null(presentation);
    }

    private sealed class Resource(string name, List<string> calls) : IDisposable
    {
        public int Disposed { get; private set; }
        public bool FailDispose { get; init; }
        public Action? OnDispose { get; set; }
        public void Dispose()
        {
            Disposed++; calls.Add(name); OnDispose?.Invoke();
            if (FailDispose) throw new IOException(name);
        }
    }
}
