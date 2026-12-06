using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Views;

/// <summary>
/// Which view shows which view model, in place of the WPF interface's implicit DataTemplates (DataType=...): an explicit table, so nothing
/// is found by reflection (NativeAOT). Each group of views registers its own from a module initializer
/// (<c>[ModuleInitializer] internal static void Register(){ViewRegistry.Add&lt;FooViewModel,FooView&gt;();}</c>), so the groups never edit
/// one shared file. A view model's base types are looked up too.
/// </summary>
public static class ViewRegistry
{
    private static readonly Dictionary<Type,Func<Control>> Views=[];
    public static void Add<TViewModel,TView>() where TView:Control,new()=>Views[typeof(TViewModel)]=static ()=>new TView();
    public static void Add<TViewModel>(Func<Control> create)=>Views[typeof(TViewModel)]=create;
    public static bool Has(object? model)=>Find(model?.GetType()) is not null;
    public static Control? Create(object? model)=>Find(model?.GetType()) is {} create?create():null;
    private static Func<Control>? Find(Type? type)
    {
        for(;type is not null;type=type.BaseType)if(Views.TryGetValue(type,out var create))return create;
        return null;
    }
    /// <summary>The view models that have a view (the tests check each).</summary>
    public static IReadOnlyCollection<Type> ViewModels=>Views.Keys;
}

/// <summary>The data template of every content control of the interface: the registered view of the view model it shows.</summary>
public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param)=>ViewRegistry.Create(param)??new TextBlock{Text=param?.GetType().Name??""};
    public bool Match(object? data)=>ViewRegistry.Has(data);
}

/// <summary>
/// Services a group of views adds (the editor hosts that open its windows), registered from module initializers as the views are. They are
/// applied after the application's own services, so a group's host replaces the default one.
/// </summary>
public static class ServiceRegistry
{
    private static readonly List<Action<IServiceCollection>> Registrations=[];
    public static void Add(Action<IServiceCollection> registration)=>Registrations.Add(registration);
    internal static void Apply(IServiceCollection services){foreach(var registration in Registrations)registration(services);}
}
