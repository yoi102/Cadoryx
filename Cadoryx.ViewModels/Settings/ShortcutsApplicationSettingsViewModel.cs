using System.Collections.ObjectModel;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels.Settings;

/// <summary>
/// One shortcut in the settings: the command's name, the keys it has now as text the user edits, and its default keys.
/// Empty text takes the keys away.
/// </summary>
public partial class ShortcutRowViewModel : ObservableObject
{
    private readonly Action changed;
    public ShortcutRowViewModel(WindowShortcut shortcut,string keys,Action changed)
    {Shortcut=shortcut;this.changed=changed;Keys=keys;}

    public WindowShortcut Shortcut {get;}
    /// <summary>The command's name in the interface language; a second shortcut of the same command says so.</summary>
    public string Name=>(Strings.ResourceManager.GetString(Shortcut.NameKey,Strings.Culture)??Shortcut.NameKey)+
        (Shortcut.Id.EndsWith('2')?" "+Strings.ShortcutSecond:"");
    public string DefaultKeys=>Shortcut.DefaultKeys;
    [ObservableProperty,NotifyPropertyChangedFor(nameof(IsChanged))] public partial string Keys {get;set;}
    /// <summary>What is wrong with the keys, in the interface language; null when nothing is.</summary>
    [ObservableProperty,NotifyPropertyChangedFor(nameof(HasError))] public partial string? Error {get;set;}
    public bool HasError=>Error is not null;
    public bool IsChanged=>!string.Equals(Normalized,Shortcut.DefaultKeys,StringComparison.Ordinal);
    /// <summary>The keys as they are saved: the combination in its usual spelling, or the text as typed when it is none.</summary>
    public string Normalized=>ShortcutText.TryParse(Keys,out var keys)?keys.ToString():Keys.Trim();
    partial void OnKeysChanged(string value)=>changed();
    [RelayCommand] private void Reset()=>Keys=Shortcut.DefaultKeys;
    [RelayCommand] private void Clear()=>Keys="";
}

/// <summary>
/// The shortcuts of the main window (2026-12-05, FreeCAD's Customize, Keyboard): each with the keys the user gives it.
/// Keys that are no combination, that the window may not use, or that two shortcuts share are marked and not applied.
/// </summary>
public partial class ShortcutsApplicationSettingsViewModel : ApplicationSettingsSectionViewModel
{
    public ShortcutsApplicationSettingsViewModel(IReadOnlyDictionary<string,string>? chosen) : base(Strings.Shortcuts)
    {
        Rows=new(WindowShortcuts.All.Select(shortcut=>new ShortcutRowViewModel(shortcut,
            chosen is not null&&chosen.TryGetValue(shortcut.Id,out var saved)?saved:shortcut.DefaultKeys,Validate)));
        Validate();
    }

    public ObservableCollection<ShortcutRowViewModel> Rows {get;}
    public string Hint=>Strings.ShortcutsHint;
    public bool HasErrors=>Rows.Any(row=>row.HasError);

    /// <summary>The user's choices as they are saved: only the shortcuts whose keys differ from the default.</summary>
    public Dictionary<string,string> Chosen()=>Rows.Where(row=>row.IsChanged).ToDictionary(row=>row.Shortcut.Id,row=>row.Normalized);

    private void Validate()
    {
        if(Rows is null)return; // A row being made tells of its first keys before the list exists.
        var problems=WindowShortcuts.Problems(Chosen()).ToLookup(problem=>problem.Id,problem=>problem.Reason);
        foreach(var row in Rows)
            row.Error=problems[row.Shortcut.Id].FirstOrDefault() switch
            {
                "Invalid"=>Strings.ShortcutInvalid,"NotAllowed"=>Strings.ShortcutNotAllowed,"Duplicate"=>Strings.ShortcutDuplicate,_=>null
            };
        OnPropertyChanged(nameof(HasErrors));
    }

    internal override bool TryApplyTo(CadoryxApplicationSettings settings)
    {
        Validate();
        if(HasErrors)return false;
        settings.Shortcuts=Chosen();
        return true;
    }

    internal override void ResetToDefaults(){foreach(var row in Rows)row.Keys=row.Shortcut.DefaultKeys;}
}
