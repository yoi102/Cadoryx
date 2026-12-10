using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the custom properties window (Cadoryx.wpf/Views/CustomPropertiesWindow;
/// WPF test: EditorWindowTests.ThePropertiesWindowKeepsAValueWithEnterPutsItBackWithEscAndFollowsALink), opened from the File menu for
/// the document and from the main view model for a part, as the model tree's menu opens it (ModelTreePanelTests).
/// </summary>
[Collection(DialogsCollection.Name)]
public sealed class PartPropertyWindowTests
{
    [AvaloniaFact]
    public async Task FilePropertiesAndAPartOpenTheWindowWhichKeepsAValueWithEnterPutsItBackWithEscAndFollowsALink()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                // File, Properties: the document's, one window however often it is asked for; Esc closes it.
                var menuItem=Ui.ById<MenuItem>(window,"FileProperties");Assert.Same(main.OpenDocumentPropertiesCommand,menuItem.Command);
                Assert.False(main.OpenDocumentPropertiesCommand.CanExecute(null));
                main.NewCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                var document=main.ActiveDocument!;
                await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
                var part=document.Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
                Assert.True(main.OpenDocumentPropertiesCommand.CanExecute(null));
                main.OpenDocumentPropertiesCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                main.OpenDocumentPropertiesCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                var documentWindow=Assert.Single(window.OwnedWindows.OfType<CustomPropertiesWindow>());Ui.Settle(documentWindow);
                Assert.Null(documentWindow.Model.Owner);Assert.Equal(string.Format(Strings.CustomPropertiesTitleFormat,document.DisplayName),documentWindow.Title);
                Assert.True(documentWindow.Model.IsEmpty);
                Ui.Key(documentWindow.PropertyGrid,Key.Escape);
                Assert.False(documentWindow.IsVisible);Assert.Empty(window.OwnedWindows.OfType<CustomPropertiesWindow>());

                // A part's: a row added with its button, its value kept with Enter; Esc puts back what was typed since and the window stays.
                main.OpenCustomProperties(part);Dispatcher.UIThread.RunJobs();
                var properties=Assert.Single(window.OwnedWindows.OfType<CustomPropertiesWindow>());Ui.Settle(properties);
                ImmutableArray<CustomProperty> Stored()=>document.Session.Snapshot.CustomProperties.Of(part);
                Assert.Equal(part,properties.Model.Owner);Assert.False(properties.DeletePropertyButton.IsEffectivelyEnabled);
                Ui.Press(properties.AddPropertyButton);
                await Ui.Until(()=>Stored().Length==1&&properties.PropertyGrid.SelectedItem is not null);Ui.Settle(properties);
                Assert.Equal("Part number",properties.PropertyName.Text);Assert.True(properties.PropertyValue.IsEffectivelyEnabled);
                properties.PropertyValue.Focus();Dispatcher.UIThread.RunJobs();
                properties.PropertyValue.Text="BR-100";Ui.Key(properties.PropertyValue,Key.Enter);
                await Ui.Until(()=>Stored()[0].Value=="BR-100");
                properties.PropertyValue.Text="typed";Ui.Key(properties.PropertyValue,Key.Escape);
                Assert.Equal("BR-100",properties.PropertyValue.Text);Assert.True(properties.IsVisible);Assert.Equal("BR-100",Stored()[0].Value);
                // The name typed, kept with Enter.
                properties.PropertyName.Focus();Dispatcher.UIThread.RunJobs();
                properties.PropertyName.Text="Drawing number";Ui.Key(properties.PropertyName,Key.Enter);
                await Ui.Until(()=>Stored()[0].Name=="Drawing number");
                // A link takes effect when chosen: the value shows the part's name and is not typed.
                properties.PropertyLink.SelectedItem=properties.Model.Links.Single(l=>l.Value==CustomPropertyLink.PartName);
                await Ui.Until(()=>Stored()[0].Link==CustomPropertyLink.PartName&&!properties.PropertyValue.IsEffectivelyEnabled);
                string partName=document.Session.Snapshot.Definitions[part].Name;
                Assert.Equal(partName,properties.PropertyValue.Text);Assert.False(properties.PropertyType.IsEffectivelyEnabled);
                Assert.Equal(partName,((CustomPropertyRow)properties.PropertyGrid.SelectedItem!).Evaluated);
                // Undo follows; Esc elsewhere closes the window.
                await document.Session.UndoAsync();
                await Ui.Until(()=>properties.PropertyValue.IsEffectivelyEnabled&&properties.PropertyValue.Text=="BR-100");
                Ui.Key(properties.PropertyGrid,Key.Escape);
                Assert.False(properties.IsVisible);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
