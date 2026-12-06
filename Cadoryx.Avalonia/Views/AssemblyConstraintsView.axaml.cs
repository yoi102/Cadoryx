using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.History;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The assembly's relations (Cadoryx.wpf/Views/AssemblyConstraintsView). The two lists of labelled choices (the kind of datum to pick and the
/// relation between two datums) are of a generic record, LabeledChoice&lt;T&gt;: their label and value are bound here, with typed bindings.
/// </summary>
public partial class AssemblyConstraintsView : UserControl
{
    public AssemblyConstraintsView()
    {
        InitializeComponent();
        Labelled<TopologyKind>(DatumKindInput);
        Labelled<AssemblyConstraintKind>(DatumRelationInput);
    }

    private static void Labelled<T>(ComboBox box)
    {
        box.ItemTemplate=new FuncDataTemplate<LabeledChoice<T>>((choice,_)=>new TextBlock{Text=choice?.Label});
        box.SelectedValueBinding=CompiledBinding.Create((LabeledChoice<T> choice)=>choice.Value);
    }
}
