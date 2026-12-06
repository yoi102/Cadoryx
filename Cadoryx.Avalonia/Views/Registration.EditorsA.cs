using System.Runtime.CompilerServices;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The hosts of the sketch editor and of the first part editors (parameters, datums, holes, extrusions, repetitions, assembly patterns):
/// they replace the placeholder of the sketch editor and give the main view model its optional hosts.
/// </summary>
internal static class EditorsARegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        ServiceRegistry.Add(s=>s.AddSingleton<ISketchEditorHost,SketchEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IParameterEditorHost,ParameterEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IDatumEditorHost,DatumEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IHoleEditorHost,HoleEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IExtrusionEditorHost,ExtrusionEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IRepetitionEditorHost,RepetitionEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IAssemblyRepetitionEditorHost,AssemblyRepetitionEditorHost>());
    }
}
