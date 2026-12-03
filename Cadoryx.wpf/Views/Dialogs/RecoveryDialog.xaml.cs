using Cadoryx.ViewModels;
using MaterialDesignThemes.Wpf;
namespace Cadoryx.wpf.Views.Dialogs;
public partial class RecoveryDialog
{
    /// <summary>The identifier of the dialog host inside this window, where its questions are asked.</summary>
    public string QuestionIdentifier { get; } = "Recovery." + Guid.NewGuid().ToString("N");
    public RecoveryDialog()
    {
        InitializeComponent();
        QuestionHost.Identifier = QuestionIdentifier;
        Loaded += async (_, _) => { if (DataContext is RecoveryCenterViewModel vm) await vm.RefreshCommand.ExecuteAsync(null); };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is RecoveryCenterViewModel old) old.Emptied -= OnEmptied;
            if (e.NewValue is RecoveryCenterViewModel model) model.Emptied += OnEmptied;
        };
    }
    /// <summary>Nothing is left to restore or discard: the window closes, as "Later" closes it.</summary>
    private void OnEmptied(object? sender, EventArgs e) => DialogHost.CloseDialogCommand.Execute(bool.FalseString, this);
}
