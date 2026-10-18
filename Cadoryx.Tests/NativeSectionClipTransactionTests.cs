using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using OcctSharp;
using Xunit;

namespace Cadoryx.Tests;

// Application transaction tests only. Native setters/pixels/ownership still require the new SDK gates.
public sealed class NativeSectionClipTransactionTests
{
    [Theory]
    [InlineData(SectionHatch.Diagonal45, 5)]
    [InlineData(SectionHatch.Diagonal135, 6)]
    [InlineData(SectionHatch.CrossDiagonal, 1)]
    [InlineData(SectionHatch.Grid, 3)]
    [InlineData(SectionHatch.Horizontal, 7)]
    [InlineData(SectionHatch.Vertical, 8)]
    public void UiHatchUsesOriginalNativeValues(SectionHatch hatch, int expected) =>
        Assert.Equal(expected, (int)OcctViewport.NativeSectionHatch(hatch));

    [Fact]
    public void InvalidUiHatchDoesNotBecomeTheNativeSentinel() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => OcctViewport.NativeSectionHatch((SectionHatch)999));

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void FailureAfterPartialMutationRestoresAllTouchedPlanesAndTheirIndependentAspect(int failing)
    {
        var targets = Enumerable.Range(0, 3).Select(index => new Target(index)).ToArray();
        var equations = targets.Select(target => target.Equation).ToArray();
        var aspects = targets.Select(target => target.Aspect).ToArray();
        targets[failing].FailAfterMutation = true;
        var error = Assert.Throws<IOException>(() => SectionClipTransaction.Apply(targets.Select(Change).ToArray()));
        Assert.Equal("apply", error.Message);
        for (int i = 0; i < targets.Length; i++)
        {
            Assert.Equal(equations[i], targets[i].Equation);
            // Interior and diffuse deliberately differ; replaying just a color would fail.
            Assert.Equal(aspects[i], targets[i].Aspect);
            Assert.Equal(0, targets[i].OutstandingSnapshots);
            Assert.Equal(1, targets[i].Captured);
        }
    }

    [Fact]
    public void EverySnapshotIsReadyBeforeTheFirstMutationAndCaptureFailureDisposesEarlierOwners()
    {
        var targets = new[] { new Target(0), new Target(1), new Target(2) { FailCapture = true } };
        Assert.Throws<IOException>(() => SectionClipTransaction.Apply(targets.Select(Change).ToArray()));
        Assert.All(targets, target => Assert.Equal(0, target.Mutations));
        Assert.All(targets, target => Assert.Equal(0, target.OutstandingSnapshots));
    }

    [Fact]
    public void EquationOnlyDraggingDoesNotCloneOrReapplyTheAspect()
    {
        var target = new Target(1); var before = target.Aspect;
        SectionClipTransaction.Apply([new(target, new(1, 0, 0, -20), Old, Old)]);
        Assert.Equal(new ViewerPlaneEquation(1, 0, 0, -20), target.Equation);
        Assert.Equal(before, target.Aspect); Assert.Equal(0, target.Captured); Assert.Equal(0, target.AppearanceWrites);
    }

    [Fact]
    public void UnchangedSettingsHaveNoNativeMutations()
    {
        var target = new Target(1);
        SectionClipTransaction.Apply([new(target, target.Equation, Old, Old)]);
        Assert.Equal(0, target.Mutations); Assert.Equal(0, target.Captured);
    }

    [Fact]
    public void InvalidLaterPlaneIsRejectedBeforeAnyCaptureOrMutation()
    {
        var first = new Target(0); var second = new Target(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => SectionClipTransaction.Apply(
            [Change(first), new(second, new(0, 0, 0, 1), Old, Next)]));
        Assert.Equal(0, first.Mutations); Assert.Equal(0, first.Captured);
        Assert.Equal(0, second.Mutations); Assert.Equal(0, second.Captured);
    }

    [Fact]
    public void RecoveryFailureRetainsBothErrorsAndNeverClaimsAnUnchangedNativeState()
    {
        var target = new Target(1) { FailAfterMutation = true, FailRestore = true };
        var error = Assert.Throws<AggregateException>(() => SectionClipTransaction.Apply([Change(target)]));
        Assert.Equal(new[] { "apply", "restore" }, error.InnerExceptions.Select(inner => inner.Message));
        Assert.Equal(true, error.Data["Cadoryx.SectionClipStateRequiresRecovery"]);
        Assert.Equal(false, error.Data["Cadoryx.SectionClipApplyCompleted"]);
        Assert.Equal(0, target.OutstandingSnapshots);
    }

    [Fact]
    public void ReleaseFailureAfterSuccessfulApplyIsReportedAsCommittedButUncertain()
    {
        var target = new Target(1) { FailDispose = true };
        var error = Assert.Throws<AggregateException>(() => SectionClipTransaction.Apply([Change(target)]));
        Assert.Equal(true, error.Data["Cadoryx.SectionClipApplyCompleted"]);
        Assert.Equal(true, error.Data["Cadoryx.SectionClipStateRequiresRecovery"]);
        Assert.Equal(0, target.OutstandingSnapshots);
    }

    [Fact]
    public void UnknownApplicationClipStateRequestsRecoveryWithoutInventingNativeContextLoss()
    {
        var observed = new CadViewportGraphicsFault(ViewerRenderingHealth.Healthy, false, false, ApplicationStateUncertain: true);
        Assert.True(observed.RequiresNewViewer); Assert.Equal(ViewerRenderingHealth.Healthy, observed.NativeHealth);
        Assert.False(observed.OwnerDisposed);
    }

    [Fact]
    public void EquationFailureAfterMutationRestoresEquationWithoutCapturingAnUnchangedAspect()
    {
        var target = new Target(1) { FailEquationAfterMutation = true };
        var beforeEquation = target.Equation; var beforeAspect = target.Aspect;
        var error = Assert.Throws<IOException>(() => SectionClipTransaction.Apply(
            [new(target, new(1, 0, 0, -20), Old, Old)]));
        Assert.Equal("equation", error.Message);
        Assert.Equal(beforeEquation, target.Equation); Assert.Equal(beforeAspect, target.Aspect);
        Assert.Equal(0, target.Captured); Assert.Equal(0, target.AppearanceWrites);
    }

    [Fact]
    public void EquationRecoveryFailureStillRestoresAspectAndReleasesItsSnapshot()
    {
        var target = new Target(1) { FailAfterMutation = true, FailEquationRestore = true };
        var before = target.Aspect;
        var error = Assert.Throws<AggregateException>(() => SectionClipTransaction.Apply([Change(target)]));
        Assert.Equal(new[] { "apply", "equation-restore" }, error.InnerExceptions.Select(inner => inner.Message));
        Assert.Equal(before, target.Aspect); Assert.Equal(0, target.OutstandingSnapshots);
        Assert.Equal(true, error.Data["Cadoryx.SectionClipStateRequiresRecovery"]);
        Assert.Equal(false, error.Data["Cadoryx.SectionClipApplyCompleted"]);
    }

    [Theory, InlineData(0), InlineData(1)]
    public void OneAspectRecoveryFailureDoesNotPreventOtherPlanesOrOwnersFromBeingRecovered(int failRestore)
    {
        var targets = Enumerable.Range(0, 3).Select(index => new Target(index)).ToArray();
        var equations = targets.Select(target => target.Equation).ToArray();
        var aspects = targets.Select(target => target.Aspect).ToArray();
        targets[2].FailAfterMutation = true; targets[failRestore].FailRestore = true;
        var error = Assert.Throws<AggregateException>(() => SectionClipTransaction.Apply(targets.Select(Change).ToArray()));
        Assert.Equal(new[] { "apply", "restore" }, error.InnerExceptions.Select(inner => inner.Message));
        for (int i = 0; i < targets.Length; i++)
        {
            Assert.Equal(equations[i], targets[i].Equation);
            if (i != failRestore) Assert.Equal(aspects[i], targets[i].Aspect);
            Assert.Equal(0, targets[i].OutstandingSnapshots);
        }
        Assert.Equal(true, error.Data["Cadoryx.SectionClipStateRequiresRecovery"]);
    }

    [Fact]
    public void CaptureFailureRequiringRecoveryKeepsPrimaryAndReleasesEarlierSnapshots()
    {
        var capture = new IOException("capture-with-release-failure");
        var release = new IOException("capture-owner-release");
        capture.Data["Cadoryx.Rendering.CleanupFailures"] = new List<Exception> { release };
        capture.Data["Cadoryx.SectionClipStateRequiresRecovery"] = true;
        var targets = new[] { new Target(0), new Target(1) { CaptureFailure = capture } };
        var actual = Assert.Throws<IOException>(() => SectionClipTransaction.Apply(targets.Select(Change).ToArray()));
        Assert.Same(capture, actual);
        Assert.Same(release, Assert.Single(Assert.IsType<List<Exception>>(actual.Data["Cadoryx.Rendering.CleanupFailures"])));
        Assert.Equal(true, actual.Data["Cadoryx.SectionClipStateRequiresRecovery"]);
        Assert.All(targets, target => Assert.Equal(0, target.Mutations));
        Assert.All(targets, target => Assert.Equal(0, target.OutstandingSnapshots));
    }

    private static readonly SectionCapAppearance Old = new(SectionFill.Solid, 0xFF123456);
    private static readonly SectionCapAppearance Next = new(SectionFill.Hatch, 0xFFABCDEF, SectionHatch.Grid);
    private static SectionClipChange Change(Target target) => new(target, new(1, 0, 0, -50), Old, Next);
    private sealed record FullAspect(uint Interior, uint Diffuse, string Unrelated, bool Capping);
    private sealed class Target(int index) : ISectionClipTarget
    {
        public ViewerPlaneEquation Equation { get; private set; } = new(1, 0, 0, -index);
        public FullAspect Aspect { get; set; } = new(0xFF998877, 0xFF112233, "unrelated-" + index, true);
        public bool FailAfterMutation, FailCapture, FailRestore, FailDispose;
        public bool FailEquationAfterMutation, FailEquationRestore;
        public Exception? CaptureFailure;
        private int equationWrites;
        public int Mutations, Captured, OutstandingSnapshots, AppearanceWrites;
        public ISectionClipSnapshot CaptureCapping()
        {
            if (CaptureFailure is { } failure) throw failure;
            if (FailCapture) throw new IOException("capture");
            Captured++; OutstandingSnapshots++; return new Snapshot(this, Aspect);
        }
        public void UpdateEquation(ViewerPlaneEquation equation)
        {
            Mutations++; equationWrites++;
            if (FailEquationRestore && equationWrites > 1) throw new IOException("equation-restore");
            Equation = equation;
            if (FailEquationAfterMutation && equationWrites == 1) throw new IOException("equation");
        }
        public void ApplyAppearance(SectionCapAppearance appearance)
        {
            Mutations++; AppearanceWrites++;
            Aspect = Aspect with { Interior = appearance.Argb, Diffuse = appearance.Argb, Capping = appearance.Fill != SectionFill.None };
            if (FailAfterMutation) throw new IOException("apply");
        }
        private sealed class Snapshot(Target target, FullAspect before) : ISectionClipSnapshot
        {
            public void Restore()
            {
                if (target.FailRestore) throw new IOException("restore");
                target.Aspect = before;
            }
            public void Dispose()
            {
                target.OutstandingSnapshots--;
                if (target.FailDispose) throw new IOException("dispose");
            }
        }
    }
}
