using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

// Application transaction tests only. Native setters/pixels/ownership still require the new SDK gates.
public sealed class NativeSectionClipTransactionTests
{
    /// <summary>2026-12-04: patterns are drawn from a tile that holds both the fill and the pattern color, so every style shows both.</summary>
    [Theory]
    [InlineData(SectionHatch.Diagonal45)][InlineData(SectionHatch.Diagonal135)][InlineData(SectionHatch.CrossDiagonal)]
    [InlineData(SectionHatch.Grid)][InlineData(SectionHatch.Horizontal)][InlineData(SectionHatch.Vertical)][InlineData(SectionHatch.Checkerboard)]
    public void EveryPatternTileHoldsThePatternAndTheTranslucentFill(SectionHatch hatch)
    {
        var appearance = new SectionCapAppearance(true, 0x80FF0000, true, hatch, 0xFF0000FF, 2);
        var pixels = SectionCapPattern.Pixels(appearance);
        Assert.Equal(SectionCapPattern.Size * SectionCapPattern.Size * 4, pixels.Length);
        int pattern = 0, fill = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] == 0 && pixels[i + 1] == 0 && pixels[i + 2] == 0xFF && pixels[i + 3] == 0xFF) pattern++;
            else if (pixels[i] == 0xFF && pixels[i + 1] == 0 && pixels[i + 2] == 0 && pixels[i + 3] == 0x80) fill++;
            else Assert.Fail($"Pixel {i / 4} is neither the pattern nor the fill.");
        }
        Assert.True(pattern > 0 && fill > 0, $"{hatch}: {pattern} pattern and {fill} fill pixels.");
        if (hatch == SectionHatch.Checkerboard) Assert.Equal(pattern, fill);
        // Without a fill the background is fully transparent and is cut away when drawn.
        var alone = SectionCapPattern.Pixels(appearance with { Fill = false });
        for (int i = 3; i < alone.Length; i += 4) Assert.True(alone[i] is 0 or 0xFF);
        Assert.Contains((byte)0, alone.Where((_, i) => i % 4 == 3));
    }

    [Fact]
    public void ACapAppearanceRejectsAnUnknownPatternOrATranslucentPatternColor()
    {
        Assert.Throws<Cadoryx.Db.CadValidationException>(() => new SectionCapAppearance(Hatch: (SectionHatch)999).Validate());
        Assert.Throws<Cadoryx.Db.CadValidationException>(() => new SectionCapAppearance(PatternArgb: 0x80000000).Validate());
        new SectionCapAppearance(FillArgb: 0x40FF0000).Validate(); // a translucent fill is allowed
    }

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

    private static readonly SectionCapAppearance Old = new(true, 0xFF123456);
    private static readonly SectionCapAppearance Next = new(false, Pattern: true, Hatch: SectionHatch.Grid, PatternArgb: 0xFFABCDEF, PatternPeriodMm: 2);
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
            uint shown = appearance.Fill ? appearance.FillArgb : appearance.PatternArgb;
            Aspect = Aspect with { Interior = shown, Diffuse = shown, Capping = appearance.Visible };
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
