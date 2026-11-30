using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Commands.Features;
using Cadoryx.Editor;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel
{
    private IReadOnlyList<CopiedBody> copiedBodies=[];

    /// <summary>Ctrl+C: puts the selected bodies on the application clipboard.</summary>
    [RelayCommand(CanExecute=nameof(CanCopyBodies))]
    private void CopyBodies()
    {
        if(ActiveDocument is not {} doc)return;
        try
        {
            var snapshot=doc.Session.Snapshot;
            // With nothing selected the button used to do nothing at all; say what it needs.
            if(doc.Selection.Items.IsEmpty){StatusText=Strings.StaticStudyNoBody;return;}
            copiedBodies=doc.Selection.Items.Select(i=>i.BodyId).Distinct().Select(id=>CopiedBody.From(snapshot,id,doc.Session.Assets)).ToArray();
            StatusText=string.Format(Strings.ResourceManager.GetString("CopiedBodiesFormat",Strings.Culture)??"{0} bodies copied.",copiedBodies.Count);
            PasteBodiesCommand.NotifyCanExecuteChanged();
        }
        catch(Exception ex){doc.Report(ex);}
    }
    private bool CanCopyBodies()=>CanUseDocument();

    /// <summary>Ctrl+V: adds the copied bodies to the active document in place and selects them, ready to move.</summary>
    [RelayCommand(CanExecute=nameof(CanPasteBodies))]
    private async Task PasteBodiesAsync()
    {
        if(ActiveDocument is not {} doc||copiedBodies.Count==0||RefuseWhileEditing())return;
        var before=doc.Session.Snapshot.Bodies.Keys.ToHashSet();
        try
        {
            await doc.Session.ExecuteAsync(new Cadoryx.Commands.Features.PasteBodiesCommand(copiedBodies,doc.SelectedTargetPart));
            var snapshot=doc.Session.Snapshot;
            doc.Selection.Replace(snapshot.Bodies.Values.Where(b=>!before.Contains(b.Id)).Select(b=>
                snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.DefinitionId==b.PartId) is {} occurrence?
                    new SelectionTarget(occurrence.Path,b.Id,b.Geometry.Revision):null).OfType<SelectionTarget>());
        }
        catch(Exception ex){doc.Report(ex);}
    }
    private bool CanPasteBodies()=>CanUseDocument()&&copiedBodies.Count>0&&ActiveDocument is {IsReadOnly:false};
}
