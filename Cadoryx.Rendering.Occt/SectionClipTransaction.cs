using System.Runtime.ExceptionServices;
using Cadoryx.Rendering;
using OcctSharp;

namespace Cadoryx.Rendering.Occt;

// Application orchestration. The SDK exposes the individual native operations.
internal interface ISectionClipTarget
{
    ViewerPlaneEquation Equation { get; }
    ISectionClipSnapshot CaptureCapping();
    void UpdateEquation(ViewerPlaneEquation equation);
    void ApplyAppearance(SectionCapAppearance appearance);
}

internal interface ISectionClipSnapshot : IDisposable
{
    void Restore();
}

internal sealed record SectionClipChange(ISectionClipTarget Target, ViewerPlaneEquation Equation,
    SectionCapAppearance Before, SectionCapAppearance After);

internal static class SectionClipTransaction
{
    // The caller commits its UI/settings cache only after this method returns.
    // Failed recovery is observable, never represented as successful atomicity.
    public static void Apply(IReadOnlyList<SectionClipChange> changes)
    {
        foreach (var change in changes)
        {
            var equation = change.Equation;
            if (!double.IsFinite(equation.A) || !double.IsFinite(equation.B) ||
                !double.IsFinite(equation.C) || !double.IsFinite(equation.D) ||
                equation.A * equation.A + equation.B * equation.B + equation.C * equation.C <= 1e-24)
                throw new ArgumentOutOfRangeException(nameof(changes), "A finite nonzero section normal is required.");
            change.After.Validate();
        }
        var equations = changes.Select(change => change.Target.Equation).ToArray();
        var snapshots = new ISectionClipSnapshot?[changes.Count];
        var touched = new bool[changes.Count];
        Exception? primary = null;
        var secondary = new List<Exception>(changes.Count * 3 + 1);
        try
        {
            // Capture every changed aspect before the first equation or appearance mutation.
            for (int i = 0; i < changes.Count; i++)
                if (changes[i].Before != changes[i].After)
                    snapshots[i] = changes[i].Target.CaptureCapping();
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                bool equationChanged = equations[i] != change.Equation;
                bool cappingChanged = change.Before != change.After;
                if (!equationChanged && !cappingChanged) continue;
                // Set before invoking a native operation: it may mutate and then report failure.
                touched[i] = true;
                if (equationChanged) change.Target.UpdateEquation(change.Equation);
                if (cappingChanged) change.Target.ApplyAppearance(change.After);
            }
        }
        catch (Exception failure)
        {
            primary = failure;
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                if (!touched[i]) continue;
                if (equations[i] != changes[i].Equation)
                    Try(() => changes[i].Target.UpdateEquation(equations[i]), secondary);
                if (snapshots[i] is { } snapshot) Try(snapshot.Restore, secondary);
            }
        }
        finally
        {
            foreach (var snapshot in snapshots)
                if (snapshot is not null) Try(snapshot.Dispose, secondary);
        }
        if (secondary.Count != 0)
        {
            if (primary is not null) secondary.Insert(0, primary);
            var error = new AggregateException("Section clipping recovery or resource release failed.", secondary);
            error.Data["Cadoryx.SectionClipStateRequiresRecovery"] = true;
            // Disposal failures after a successful apply cannot be called rolled back.
            error.Data["Cadoryx.SectionClipApplyCompleted"] = primary is null;
            throw error;
        }
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
    }

    private static void Try(Action action, List<Exception> errors)
    {
        try { action(); } catch (Exception error) { errors.Add(error); }
    }
}
