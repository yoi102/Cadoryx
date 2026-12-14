using System.Runtime.CompilerServices;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The hosts of the feature editors of this group (sweep and loft, face features, contour fillets and chamfers, surfaces, sheet metal,
/// weldments, configurations, mechanism, machining, static studies, standard parts, local features, history queries), as the WPF
/// interface registers them in Cadoryx.wpf/App.xaml.cs.
/// </summary>
internal static class EditorsBRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        ServiceRegistry.Add(s=>s.AddSingleton<IGuidedEditorHost,GuidedEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IFaceFeatureEditorHost,FaceFeatureEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IContourLocalEditorHost,ContourLocalEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<ISurfaceEditorHost,SurfaceEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<ISheetMetalEditorHost,SheetMetalEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IWeldmentEditorHost,WeldmentEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IConfigurationEditorHost,ConfigurationEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IExplodedViewEditorHost,ExplodedViewEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IMechanismEditorHost,MechanismEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<ICamEditorHost,CamEditorHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IStaticStudyHost,StaticStudyHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IStandardPartHost,StandardPartHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<ILocalFeatureHost,LocalFeatureHost>());
        ServiceRegistry.Add(s=>s.AddSingleton<IHistoryQueryHost,HistoryQueryHost>());
    }
}
