using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Db;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Views;

/// <summary>
/// 2026-12-10: the custom properties of the document or of a part or assembly (SOLIDWORKS' Custom tab), beside the model and
/// modeless as the drawing window is. A name or value is kept with Enter or when its box is left and Esc puts it back; a link or type
/// takes effect when it is chosen; Esc elsewhere closes the window. Each change is one undo step of the document.
/// </summary>
public partial class CustomPropertiesWindow
{
    private readonly CustomPropertiesViewModel model;
    public CustomPropertiesViewModel Model=>model;
    public CustomPropertiesWindow(CustomPropertiesViewModel model)
    {
        InitializeComponent();this.model=model;DataContext=model;
        Keeps(PropertyName,model.CommitNameAsync,()=>model.SelectedRow?.Name);
        Keeps(PropertyValue,model.CommitValueAsync,()=>model.SelectedRow is {Property.IsLinked:false} row?row.Property.Value:null);
        PropertyName.DropDownClosed+=async (_,_)=>await model.CommitNameAsync();
        // After the boxes (their PreviewKeyDown): an Esc that put a box's text back does not close the window.
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&!e.Handled){e.Handled=true;Close();}};
        Closed+=(_,_)=>model.Dispose();
    }
    private void Keeps(Control box,Func<Task> commit,Func<string?> kept)
    {
        box.PreviewKeyDown+=async (_,e)=>
        {
            if(e.Key==Key.Enter){e.Handled=true;await commit();}
            else if(e.Key==Key.Escape&&Typed(box)!=(kept()??"")){e.Handled=true;model.Fill();}
        };
        box.LostKeyboardFocus+=async (_,_)=>{if(!box.IsKeyboardFocusWithin)await commit();};
    }
    private static string Typed(Control box)=>box switch{TextBox text=>text.Text,ComboBox choice=>choice.Text,_=>""};
    /// <summary>Keeps the name and value as Enter would (for tests and the smoke runners).</summary>
    internal async Task CommitAsync(){await model.CommitNameAsync();await model.CommitValueAsync();}

    /// <summary>The open properties windows, one for each document and owner.</summary>
    private static readonly Dictionary<(Guid Session,DefinitionId? Owner),CustomPropertiesWindow> open=[];
    /// <summary>Shows the properties window <paramref name="request"/> asks for beside <paramref name="owner"/>, or brings it forward.</summary>
    public static CustomPropertiesWindow Show(Window owner,CustomPropertiesRequest request)
    {
        var key=(request.Document.Session.SessionId,request.Owner);
        if(open.TryGetValue(key,out var existing)){existing.Activate();return existing;}
        var window=new CustomPropertiesWindow(new CustomPropertiesViewModel(request.Document,request.Owner)){Owner=owner};
        open.Add(key,window);
        window.Closed+=(_,_)=>open.Remove(key);
        request.Document.Detaching+=Detached;
        void Detached(object? sender,EventArgs e){request.Document.Detaching-=Detached;window.Close();}
        window.Closed+=(_,_)=>request.Document.Detaching-=Detached;
        window.Show();
        return window;
    }
}
