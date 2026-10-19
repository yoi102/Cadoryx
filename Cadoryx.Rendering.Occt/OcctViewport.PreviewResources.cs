namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    // Keep the current preview alive until all new resources and style calls succeed.
    // This proves managed ownership only; native display/redraw can still fail.
    internal static (TShape Shape, TPresentation Presentation) PreparePreviewResources<TShape, TPresentation>(
        Func<TShape> createShape, Func<TShape, TPresentation> display, Action<TPresentation> configure,
        Action<Exception>? observeFailure = null)
        where TShape : class, IDisposable where TPresentation : class, IDisposable
    {
        TShape? shape = null;
        TPresentation? presentation = null;
        try
        {
            shape = createShape();
            presentation = display(shape);
            configure(presentation);
            return (shape, presentation);
        }
        catch (Exception error)
        {
            Exception? failure = error;
            // Capture context loss before teardown can consume its native flag.
            if (observeFailure is not null) RunCleanup(() => observeFailure(error), ref failure);
            DisposeOwnedResource(presentation, ref failure);
            DisposeOwnedResource(shape, ref failure);
            throw;
        }
    }

    internal static void CommitPreviewResources<TShape, TPresentation>(
        ref TShape? shape, ref TPresentation? presentation,
        TShape? nextShape, TPresentation? nextPresentation, Action redraw)
        where TShape : class, IDisposable where TPresentation : class, IDisposable
    {
        var oldPresentation = presentation;
        var oldShape = shape;
        // Transfer both owners before releasing anything: disposal/redraw errors
        // must not leave the viewport referencing an already disposed old owner.
        shape = nextShape;
        presentation = nextPresentation;
        Exception? failure = null;
        DisposeOwnedResource(oldPresentation, ref failure);
        DisposeOwnedResource(oldShape, ref failure);
        RunCleanup(redraw, ref failure);
        if (failure is not null)
            failure.Data["Cadoryx.Rendering.PreviewReplacementCommitted"] = true;
        ThrowCleanupFailure(failure);
    }
}
