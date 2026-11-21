using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>Whether Delete in the viewport has selected bodies to remove right now.</summary>
    public bool CanDeleteSelection=>!IsReadOnly&&!IsClosingRequested&&!IsWorking&&EditingFeature is null&&
        !IsViewportConstructing&&!Selection.Items.IsEmpty;

    /// <summary>Deletes the selected bodies as one undoable step; a refusal is reported and changes nothing.</summary>
    public async Task<bool> DeleteSelectionAsync()
    {
        if(!CanDeleteSelection)return false;
        try{await Session.ExecuteAsync(new DeleteBodiesCommand(Selection.Items.Select(item=>item.BodyId)));return true;}
        catch(Exception ex){Report(ex);return false;}
    }
}
