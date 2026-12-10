using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>A type a custom property can have, as the properties window names it.</summary>
public sealed record CustomPropertyTypeChoice(CustomPropertyType Value,string Name){public override string ToString()=>Name;}
/// <summary>What a custom property's value can follow instead of being typed, as the properties window names it.</summary>
public sealed record CustomPropertyLinkChoice(CustomPropertyLink Value,string Name){public override string ToString()=>Name;}
/// <summary>A row of the properties grid: the property, its type and its typed value or link as written, and the value it has now.</summary>
public sealed record CustomPropertyRow(int Index,CustomProperty Property,string TypeName,string ValueOrLink,string Evaluated)
{
    public string Name=>Property.Name;
}

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; SOLIDWORKS' Custom tab of File, Properties): the custom properties of
/// the document (<see cref="Owner"/> null) or of one part or assembly in a grid of name, type, value or link and evaluated value, with
/// the chosen row's fields beside it. Every change is one undoable command at once: a name or a typed value when Enter is pressed or
/// its box is left (Esc puts the text back), a type or a link when it is chosen, and adding, deleting and moving a row. The grid
/// follows the document, so a linked value shows the model as it is after every change and undo.
/// </summary>
public sealed partial class CustomPropertiesViewModel:ObservableObject,IDisposable
{
    private readonly CadDocumentViewModel document;
    private DocumentStateId? shown;
    private int filling;
    private int? select;
    private bool disposed;
    public DefinitionId? Owner {get;}
    public CadDocumentViewModel Document=>document;
    public ImmutableArray<CustomPropertyTypeChoice> Types {get;}=
    [
        new(CustomPropertyType.Text,Strings.CustomPropertyTypeText),new(CustomPropertyType.Number,Strings.CustomPropertyTypeNumber),
        new(CustomPropertyType.Date,Strings.CustomPropertyTypeDate),new(CustomPropertyType.YesNo,Strings.CustomPropertyTypeYesNo),
    ];
    public ImmutableArray<CustomPropertyLinkChoice> Links {get;}=
    [
        new(CustomPropertyLink.None,Strings.CustomPropertyLinkNone),new(CustomPropertyLink.Material,Strings.CustomPropertyLinkMaterial),
        new(CustomPropertyLink.Mass,Strings.CustomPropertyLinkMass),new(CustomPropertyLink.Volume,Strings.CustomPropertyLinkVolume),
        new(CustomPropertyLink.SurfaceArea,Strings.CustomPropertyLinkSurfaceArea),new(CustomPropertyLink.PartName,Strings.CustomPropertyLinkPartName),
        new(CustomPropertyLink.FileName,Strings.CustomPropertyLinkFileName),
    ];
    /// <summary>The usual names offered for a property's name; any other may be typed.</summary>
    public ImmutableArray<string> SuggestedNames {get;}=CustomProperty.SuggestedNames;
    public ImmutableArray<CustomPropertyRow> Rows {get;private set;}=[];
    public string Title {get;private set;}="";
    public bool IsEmpty=>Rows.IsEmpty;
    public bool HasSelection=>SelectedRow is not null;
    /// <summary>A row whose value is typed: its type and value can be changed; a linked one shows what it follows.</summary>
    public bool IsTyped=>SelectedRow is {Property.IsLinked:false};
    /// <summary>The part or assembly is gone (deleted, or undone before it was made): nothing more can be changed here.</summary>
    public bool IsOwnerMissing {get;private set;}
    public bool CanEdit=>!document.IsReadOnly&&!IsOwnerMissing;
    [ObservableProperty] private CustomPropertyRow? selectedRow;
    [ObservableProperty] private string name="";
    [ObservableProperty] private string value="";
    [ObservableProperty] private CustomPropertyTypeChoice? selectedType;
    [ObservableProperty] private CustomPropertyLinkChoice? selectedLink;
    [ObservableProperty] private string status="";

    public CustomPropertiesViewModel(CadDocumentViewModel document,DefinitionId? owner)
    {
        this.document=document??throw new ArgumentNullException(nameof(document));Owner=owner;
        document.SceneChanged+=OnScene;
        Refresh();
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        document.SceneChanged-=OnScene;
    }
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    private static string TypeName(CustomPropertyType type)=>type switch
    {
        CustomPropertyType.Number=>Strings.CustomPropertyTypeNumber,CustomPropertyType.Date=>Strings.CustomPropertyTypeDate,
        CustomPropertyType.YesNo=>Strings.CustomPropertyTypeYesNo,_=>Strings.CustomPropertyTypeText,
    };
    private string LinkName(CustomPropertyLink link)=>Links.FirstOrDefault(l=>l.Value==link)?.Name??link.ToString();

    /// <summary>The grid made again when the document is in another state; the chosen row stays chosen (or the one just added or moved).</summary>
    public void Refresh()
    {
        if(disposed)return;
        var snapshot=document.Session.Snapshot;
        if(snapshot.StateId==shown&&select is null)return;
        shown=snapshot.StateId;
        IsOwnerMissing=Owner is {} id&&!snapshot.Definitions.ContainsKey(id);
        string owner=Owner is {} part?snapshot.Definitions.GetValueOrDefault(part)?.Name??"—":document.DisplayName;
        Title=string.Format(Strings.CustomPropertiesTitleFormat,owner);
        string? file=document.FileStem;
        ImmutableArray<CustomProperty> list=IsOwnerMissing?[]:snapshot.CustomProperties.Of(Owner);
        Rows=[..list.Select((p,i)=>new CustomPropertyRow(i,p,TypeName(p.Type),p.IsLinked?LinkName(p.Link):p.Value,
            CustomPropertyValues.Evaluate(snapshot,Owner,p,file)))];
        var before=SelectedRow;int? keep=select??before?.Index;select=null;
        filling++;
        try
        {
            OnPropertyChanged(nameof(Rows));OnPropertyChanged(nameof(Title));OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsOwnerMissing));OnPropertyChanged(nameof(CanEdit));
            SelectedRow=Rows.IsEmpty?null:keep is {} index?Rows[Math.Clamp(index,0,Rows.Length-1)]:null;
            // The same property still chosen (another change of the model): a name or value being typed is kept; a linked value follows.
            if(before is not null&&SelectedRow is {} now&&now.Index==before.Index&&now.Property==before.Property)
            {if(now.Property.IsLinked)Value=now.Evaluated;}
            else Fill();
        }
        finally{filling--;}
        RefreshCommands();
    }
    /// <summary>The fields beside the grid show the chosen row as it is in the document (also Esc in a box: its text is put back).</summary>
    public void Fill()
    {
        filling++;
        try
        {
            var row=SelectedRow;
            Name=row?.Name??"";Value=row is {Property.IsLinked:false}?row.Property.Value:row?.Evaluated??"";
            SelectedType=row is null?null:Types.First(t=>t.Value==row.Property.Type);
            SelectedLink=row is null?null:Links.First(l=>l.Value==row.Property.Link);
            OnPropertyChanged(nameof(HasSelection));OnPropertyChanged(nameof(IsTyped));
        }
        finally{filling--;}
    }
    partial void OnSelectedRowChanged(CustomPropertyRow? value)
    {
        if(filling==0)Fill();
        RefreshCommands();
    }
    partial void OnSelectedTypeChanged(CustomPropertyTypeChoice? value)
    {
        if(filling>0||SelectedRow is not {Property.IsLinked:false} row||value is null||value.Value==row.Property.Type)return;
        // A value that does not suit the new type is cleared rather than refused.
        string kept=CustomProperty.IsValidValue(value.Value,row.Property.Value)?row.Property.Value:"";
        _=RunAsync(CustomPropertyCommands.Replace(Owner,row.Index,row.Property with{Type=value.Value,Value=kept}));
    }
    partial void OnSelectedLinkChanged(CustomPropertyLinkChoice? value)
    {
        if(filling>0||SelectedRow is not {} row||value is null||value.Value==row.Property.Link)return;
        var next=value.Value==CustomPropertyLink.None?new CustomProperty(row.Name,row.Property.Type,""):CustomProperty.Linked(row.Name,value.Value);
        _=RunAsync(CustomPropertyCommands.Replace(Owner,row.Index,next));
    }
    /// <summary>The name typed for the chosen row, kept (Enter, or its box left).</summary>
    public Task CommitNameAsync()
    {
        if(filling>0||SelectedRow is not {} row)return Task.CompletedTask;
        string typed=(Name??"").Trim();
        if(typed==row.Name){if(Name!=typed)Fill();return Task.CompletedTask;}
        return RunAsync(CustomPropertyCommands.Replace(Owner,row.Index,row.Property with{Name=typed}));
    }
    /// <summary>The value typed for the chosen row, kept (Enter, or its box left); a linked row has none to type.</summary>
    public Task CommitValueAsync()
    {
        if(filling>0||SelectedRow is not {Property.IsLinked:false} row)return Task.CompletedTask;
        string typed=(Value??"").Trim();
        if(typed==row.Property.Value){if(Value!=typed)Fill();return Task.CompletedTask;}
        return RunAsync(CustomPropertyCommands.Replace(Owner,row.Index,row.Property with{Value=typed}));
    }
    /// <summary>A new text property at the end, named with the first usual name the list does not have yet, chosen to be filled in.</summary>
    [RelayCommand(CanExecute=nameof(CanEdit))]
    private Task Add()
    {
        var used=Rows.Select(r=>r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name=SuggestedNames.FirstOrDefault(n=>!used.Contains(n))??
            Enumerable.Range(1,CustomPropertyBook.MaximumProperties+1).Select(i=>Strings.CustomPropertyAdd+" "+i).First(n=>!used.Contains(n));
        return RunAsync(CustomPropertyCommands.Add(Owner,new(name,CustomPropertyType.Text,"")),Rows.Length);
    }
    private bool CanChange()=>CanEdit&&SelectedRow is not null;
    [RelayCommand(CanExecute=nameof(CanChange))]
    private Task Delete()=>SelectedRow is {} row?RunAsync(CustomPropertyCommands.Remove(Owner,row.Index),row.Index):Task.CompletedTask;
    private bool CanMoveUp()=>CanChange()&&SelectedRow!.Index>0;
    [RelayCommand(CanExecute=nameof(CanMoveUp))]
    private Task MoveUp()=>SelectedRow is {} row?RunAsync(CustomPropertyCommands.Move(Owner,row.Index,-1),row.Index-1):Task.CompletedTask;
    private bool CanMoveDown()=>CanChange()&&SelectedRow!.Index<Rows.Length-1;
    [RelayCommand(CanExecute=nameof(CanMoveDown))]
    private Task MoveDown()=>SelectedRow is {} row?RunAsync(CustomPropertyCommands.Move(Owner,row.Index,1),row.Index+1):Task.CompletedTask;
    private void RefreshCommands()
    {
        AddCommand.NotifyCanExecuteChanged();DeleteCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();MoveDownCommand.NotifyCanExecuteChanged();
    }
    /// <summary>
    /// Runs one change, then chooses the row at <paramref name="chosen"/> (a row added or moved; null: the row chosen then); a refused one
    /// says why and puts the fields back as the document has them.
    /// </summary>
    private async Task RunAsync(ICadDocumentCommand command,int? chosen=null)
    {
        if(!CanEdit){Fill();return;}
        try
        {
            select=chosen;
            await document.Session.ExecuteAsync(command);
            Status="";Refresh();
        }
        catch(Exception error)
        {
            select=null;Status=CadMessageText.Of(error);Fill();
        }
    }
}
