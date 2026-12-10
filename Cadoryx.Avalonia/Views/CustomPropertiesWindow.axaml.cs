using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.Db;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The custom properties of the document or of a part or assembly (Cadoryx.wpf/Views/CustomPropertiesWindow.xaml.cs, 2026-12-10):
/// modeless beside the model. A name or value is kept with Enter or when its box is left and Esc puts it back; a link or type takes
/// effect when it is chosen; Esc elsewhere closes the window. Each change is one undo step of the document.
/// </summary>
public partial class CustomPropertiesWindow : Window
{
    private readonly CustomPropertiesViewModel model;
    public CustomPropertiesViewModel Model=>model;
    /// <summary>For the XAML previewer only.</summary>
    public CustomPropertiesWindow(){InitializeComponent();model=null!;}
    public CustomPropertiesWindow(CustomPropertiesViewModel model)
    {
        this.model=model;InitializeComponent();DataContext=model;
        Keeps(PropertyName,model.CommitNameAsync,()=>model.SelectedRow?.Name);
        Keeps(PropertyValue,model.CommitValueAsync,()=>model.SelectedRow is {Property.IsLinked:false} row?row.Property.Value:null);
        PropertyName.DropDownClosed+=async (_,_)=>await model.CommitNameAsync();
        AddHandler(KeyDownEvent,(object? _,KeyEventArgs e)=>{if(e.Key==Key.Escape&&!e.Handled){e.Handled=true;Close();}},RoutingStrategies.Bubble);
        Closed+=(_,_)=>model.Dispose();
    }
    private void Keeps(Control box,Func<Task> commit,Func<string?> kept)
    {
        box.AddHandler(KeyDownEvent,async (object? _,KeyEventArgs e)=>
        {
            if(e.Key==Key.Enter){e.Handled=true;await commit();}
            else if(e.Key==Key.Escape&&Typed(box)!=(kept()??"")){e.Handled=true;model.Fill();}
        },RoutingStrategies.Tunnel);
        box.LostFocus+=async (_,_)=>{if(!box.IsKeyboardFocusWithin)await commit();};
    }
    private static string Typed(Control box)=>box switch{TextBox text=>text.Text??"",ComboBox choice=>choice.Text??"",_=>""};
    /// <summary>Keeps the name and value as Enter would (for tests and the self-check).</summary>
    internal async Task CommitAsync(){await model.CommitNameAsync();await model.CommitValueAsync();}

    /// <summary>The open properties windows, one for each document and owner.</summary>
    private static readonly Dictionary<(Guid Session,DefinitionId? Owner),CustomPropertiesWindow> open=[];
    /// <summary>Shows the properties window <paramref name="request"/> asks for beside <paramref name="owner"/>, or brings it forward.</summary>
    public static CustomPropertiesWindow Show(Window owner,CustomPropertiesRequest request)
    {
        var key=(request.Document.Session.SessionId,request.Owner);
        if(open.TryGetValue(key,out var existing)){existing.Activate();return existing;}
        var window=new CustomPropertiesWindow(new CustomPropertiesViewModel(request.Document,request.Owner));
        open.Add(key,window);
        window.Closed+=(_,_)=>open.Remove(key);
        request.Document.Detaching+=Detached;
        void Detached(object? sender,EventArgs e){request.Document.Detaching-=Detached;window.Close();}
        window.Closed+=(_,_)=>request.Document.Detaching-=Detached;
        window.Show(owner);
        return window;
    }
}
