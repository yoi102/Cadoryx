using System.Windows.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// Ribbon commands that start a modeling tool or editor; Space or Enter in the viewport runs the last one again.
/// File, history, view and display commands are not repeated. Uses explicit delegates for NativeAOT compatibility.
/// </summary>
public static class RepeatableCommands
{
    public static readonly IReadOnlyDictionary<string, Func<MainWindowViewModel, ICommand>> All =
        new Dictionary<string, Func<MainWindowViewModel, ICommand>>(StringComparer.Ordinal)
        {
            ["StartToolCommand"] = m => m.StartToolCommand,
            ["StartSketchFeatureCommand"] = m => m.StartSketchFeatureCommand,
            ["NewSketchCommand"] = m => m.NewSketchCommand,
            ["SurfaceEditCommand"] = m => m.SurfaceEditCommand,
            ["WeldmentCommand"] = m => m.WeldmentCommand,
            ["SweepCommand"] = m => m.SweepCommand,
            ["LoftCommand"] = m => m.LoftCommand,
            ["SketchOnFaceCommand"] = m => m.SketchOnFaceCommand,
            ["ShellCommand"] = m => m.ShellCommand,
            ["DraftCommand"] = m => m.DraftCommand,
            ["SolidOffsetCommand"] = m => m.SolidOffsetCommand,
            ["PlanarPushPullCommand"] = m => m.PlanarPushPullCommand,
            ["OffsetFacesCommand"] = m => m.OffsetFacesCommand,
            ["DefeatureCommand"] = m => m.DefeatureCommand,
            ["ContourFilletCommand"] = m => m.ContourFilletCommand,
            ["ContourChamferCommand"] = m => m.ContourChamferCommand,
            ["LocalFeatureCommand"] = m => m.LocalFeatureCommand,
            ["SheetMetalCommand"] = m => m.SheetMetalCommand,
            ["StandardPartsCommand"] = m => m.StandardPartsCommand,
            ["MechanismCommand"] = m => m.MechanismCommand,
            ["StaticStudyCommand"] = m => m.StaticStudyCommand,
            ["CamCommand"] = m => m.CamCommand,
            ["EditHolesCommand"] = m => m.EditHolesCommand,
            ["EditExtrusionsCommand"] = m => m.EditExtrusionsCommand,
            ["EditRepetitionsCommand"] = m => m.EditRepetitionsCommand,
            ["EditDatumsCommand"] = m => m.EditDatumsCommand,
            ["EditAssemblyRepetitionsCommand"] = m => m.EditAssemblyRepetitionsCommand,
            ["EditParametersCommand"] = m => m.EditParametersCommand,
            ["BodyEditCommand"] = m => m.BodyEditCommand,
            ["ThreadFeatureCommand"] = m => m.ThreadFeatureCommand,
        };

    /// <summary>The name of <paramref name="command"/> when it is one of the repeatable commands of <paramref name="main"/>; null otherwise.</summary>
    public static string? NameOf(MainWindowViewModel main, ICommand command)
    {
        foreach (var entry in All)
        {
            if (ReferenceEquals(entry.Value(main), command))
                return entry.Key;
        }
        return null;
    }
}
