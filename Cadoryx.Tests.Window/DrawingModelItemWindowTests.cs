using System.Windows.Automation;
using System.Windows.Controls;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>
    /// 2026-12-09 (model items, as Cadoryx.Tests.Avalonia's DrawingWindowTests): the dimension tab's model items command brings the
    /// model's own dimensions into the chosen view or into every view, with the choice of sketch dimensions, feature dimensions or both;
    /// it asks for a view, gives the translated reason when there is nothing to show or nothing new, and takes them off again.
    /// </summary>
    [Fact]
    public Task TheModelItemsCommandBringsTheModelsOwnDimensionsIntoTheChosenViews()=>Show(async ()=>
    {
        var d=await Document((Block,"Block"));var body=d.Session.Snapshot.Bodies.Values.Single();
        await d.Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,20),new(10,10),4,false,6),"Hole"));
        return(new TechnicalDrawingWindow(d),d);
    },async (window,document)=>
    {
        var status=Find<TextBlock>(window,"Status");var views=Find<ListBox>(window,"ViewList");
        var sources=Find<ComboBox>(window,"ModelItemSourceChoice");var all=Find<CheckBox>(window,"ModelItemsAllViews");
        var insert=Find<Button>(window,"ModelItemsButton");var remove=Find<Button>(window,"RemoveModelItemsButton");
        Assert.Equal(("DrawingModelItemSources","DrawingModelItemsAllViews","DrawingInsertModelItems","DrawingRemoveModelItems"),
            (AutomationProperties.GetAutomationId(sources),AutomationProperties.GetAutomationId(all),AutomationProperties.GetAutomationId(insert),AutomationProperties.GetAutomationId(remove)));
        Assert.Equal(new[]{Strings.DrawingModelItemSourceBoth,Strings.DrawingModelItemSourceSketch,Strings.DrawingModelItemSourceFeatures},
            sources.Items.Cast<DrawingModelItemSourceOption>().Select(o=>o.Name));
        Assert.Equal(DrawingModelItemSources.Both,Assert.IsType<DrawingModelItemSourceOption>(sources.SelectedItem).Sources);
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
        // No view chosen: the command asks for one.
        await Press(insert);Assert.Equal(Strings.DrawingModelItemsSelectView,status.Text);
        await Press(Find<Button>(window,"StandardViewsButton"));await Until(()=>OnlySheet(document).Views.Length==3,()=>status.Text);await HiddenDesktop.Settle(100);
        var top=OnlySheet(document).Views[1];
        TechnicalDrawingView Listed(Guid id)=>views.Items.Cast<TechnicalDrawingView>().Single(v=>v.Id==id);

        // The block has no sketch: sketch dimensions are refused with the translated reason, and nothing is added.
        views.SelectedItem=Listed(top.Id);await HiddenDesktop.Settle();
        sources.SelectedIndex=1;await Press(insert);
        await Until(()=>status.Text==CadMessageText.Of(CadMessage.Failure("Commands.ModelItemsNone","")),()=>status.Text);
        Assert.Empty(OnlySheet(document).ModelItems);
        // Feature dimensions in the top view: the hole's diameter; asked again, there is nothing new.
        sources.SelectedIndex=2;await Press(insert);
        await Until(()=>OnlySheet(document).ModelItems.Length==1,()=>status.Text);
        var diameter=OnlySheet(document).ModelItems[0];
        Assert.Equal((top.Id,DrawingFeatureDimension.HoleDiameter,4.0),(diameter.ViewId,diameter.Property!.Value,diameter.Value));
        await Press(insert);await Until(()=>status.Text==CadMessageText.Of(CadMessage.Failure("Commands.ModelItemsAlreadyShown","")),()=>status.Text);
        // Both kinds in every view: the blind hole's depth in the front and side views as well.
        all.IsChecked=true;sources.SelectedIndex=0;await Press(insert);
        await Until(()=>OnlySheet(document).ModelItems.Length==3,()=>status.Text);
        Assert.All(OnlySheet(document).ModelItems.Where(i=>i.ViewId!=top.Id),i=>Assert.Equal((DrawingFeatureDimension.HoleDepth,6.0),(i.Property!.Value,i.Value)));
        // Taken off the chosen view, then off every view.
        all.IsChecked=false;views.SelectedItem=Listed(top.Id);await HiddenDesktop.Settle();await Press(remove);
        await Until(()=>OnlySheet(document).ModelItems.Length==2&&OnlySheet(document).ModelItems.All(i=>i.ViewId!=top.Id),()=>status.Text);
        all.IsChecked=true;await Press(remove);await Until(()=>OnlySheet(document).ModelItems.IsEmpty,()=>status.Text);
    });
}
