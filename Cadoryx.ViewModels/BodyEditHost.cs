using Cadoryx.Db;

namespace Cadoryx.ViewModels;

/// <summary>
/// Asks for the numbers of a body edit of one body (move or copy, scale, split, thicken, curve pattern, rib) and makes it.
/// The ribbon's Body group and the 3D view's menu "Edit body" both come here (2026-12-08; before, only the menu had them).
/// </summary>
public interface IBodyEditHost {Task EditAsync(CadDocumentViewModel document,BodyId body,string kind);}

public partial class MainWindowViewModel
{
    /// <summary>The body edits, in the order the ribbon and the menu show them.</summary>
    public static readonly IReadOnlyList<string> BodyEditKinds=["Move","Scale","Split","Thicken","CurvePattern","Rib"];

    /// <summary>
    /// A body edit of the one selected body. With none or several selected the status bar says to select one; the edit is not
    /// started while an editor holds the document.
    /// </summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute=nameof(CanEditDocument))]
    private async Task BodyEditAsync(string kind)
    {
        if(!BodyEditKinds.Contains(kind)||RefuseWhileEditing()||ActiveDocument is not {} doc||doc.RefuseEdit()||bodyEdit is null)return;
        var bodies=doc.Selection.Items.Select(i=>i.BodyId).Distinct().ToArray();
        if(bodies.Length!=1){StatusText=Cadoryx.Lang.Strings.Strings.BodyEditNeedsOneBody;return;}
        await bodyEdit.EditAsync(doc,bodies[0],kind);
    }
}
