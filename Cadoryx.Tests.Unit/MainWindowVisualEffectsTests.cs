using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, fifth batch (after Blender's viewport shading and the lights of ODA Viewer): shadows, a ground under the model and
/// where the key light comes from are settings of the application, changed from the ribbon and saved at once.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task ShadowsTheGroundAndTheLightAreSettingsChangedFromTheRibbonAndSavedAtOnce()
    {
        await using var f=new Fixture();await New(f.Main);
        var settings=f.Main.ApplicationSettings.Viewport;
        Assert.False(f.Main.ShowShadows);Assert.False(f.Main.ShowGround);Assert.Equal(CadoryxLighting.Headlight,f.Main.Lighting);
        var changed=new List<string>();f.Main.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);

        // The ground: saved, the views are told to read the settings anew, and the status bar says so.
        f.Main.ToggleGroundCommand.Execute(null);
        Assert.True(f.Main.ShowGround);Assert.True(settings.ShowGround);Assert.Equal(1,f.SettingsSaves);
        Assert.Contains(nameof(f.Main.ApplicationSettings),changed);Assert.Contains(nameof(f.Main.ShowGround),changed);
        Assert.Equal(Strings.GroundOnStatus,f.Main.StatusText);

        // Shadows under the light that comes with the eye could not be seen: the light moves to the left front, and the status bar says so.
        f.Main.ToggleShadowsCommand.Execute(null);
        Assert.True(f.Main.ShowShadows);Assert.True(settings.ShowShadows);Assert.Equal(CadoryxLighting.SunLeft,f.Main.Lighting);
        Assert.Equal(Strings.ShadowsOnWithSunStatus,f.Main.StatusText);Assert.Equal(2,f.SettingsSaves);
        // Another fixed light keeps them.
        f.Main.SetLightingCommand.Execute("SunRight");
        Assert.Equal(CadoryxLighting.SunRight,settings.Lighting);Assert.True(f.Main.ShowShadows);
        Assert.Equal(string.Format(Strings.LightingStatusFormat,Strings.LightingSunRight),f.Main.StatusText);
        // The light with the eye takes them away, and says so.
        f.Main.SetLightingCommand.Execute("Headlight");
        Assert.Equal(CadoryxLighting.Headlight,f.Main.Lighting);Assert.False(f.Main.ShowShadows);Assert.False(settings.ShowShadows);
        Assert.Equal(string.Format(Strings.LightingNoShadowsStatusFormat,Strings.LightingHeadlight),f.Main.StatusText);
        // With a fixed light already chosen, turning the shadows on and off leaves the light alone.
        f.Main.SetLightingCommand.Execute("SunTop");f.Main.ToggleShadowsCommand.Execute(null);
        Assert.True(f.Main.ShowShadows);Assert.Equal(CadoryxLighting.SunTop,f.Main.Lighting);Assert.Equal(Strings.ShadowsOnStatus,f.Main.StatusText);
        f.Main.ToggleShadowsCommand.Execute(null);
        Assert.False(f.Main.ShowShadows);Assert.Equal(CadoryxLighting.SunTop,f.Main.Lighting);Assert.Equal(Strings.ShadowsOffStatus,f.Main.StatusText);
        f.Main.ToggleGroundCommand.Execute(null);Assert.False(f.Main.ShowGround);Assert.Equal(Strings.GroundOffStatus,f.Main.StatusText);

        // A name that is no lighting changes nothing and writes nothing.
        int saves=f.SettingsSaves;string status=f.Main.StatusText;
        f.Main.SetLightingCommand.Execute("Moon");f.Main.SetLightingCommand.Execute("7");
        Assert.Equal(CadoryxLighting.SunTop,f.Main.Lighting);Assert.Equal(saves,f.SettingsSaves);Assert.Equal(status,f.Main.StatusText);
        // The choice made again is reported again: its menu entry unchecked itself when it was clicked.
        changed.Clear();f.Main.SetLightingCommand.Execute("SunTop");Assert.Contains(nameof(f.Main.Lighting),changed);

        // The settings window is given them and gives them back unchanged.
        f.Main.ToggleShadowsCommand.Execute(null);f.Main.ToggleGroundCommand.Execute(null);
        f.Main.OpenApplicationSettingsCommand.Execute(null);var offered=f.SettingsOffered!;
        Assert.Equal(CadoryxLighting.SunTop,offered.Viewport.Lighting);Assert.True(offered.Viewport.ShowShadows);Assert.True(offered.Viewport.ShowGround);
        f.SettingsApply!(offered);
        Assert.Equal(CadoryxLighting.SunTop,f.Main.Lighting);Assert.True(f.Main.ShowShadows);Assert.True(f.Main.ShowGround);
        // A settings file with a lighting this program does not know reads as the light with the eye.
        var read=System.Text.Json.JsonSerializer.Deserialize<CadoryxApplicationSettings>("""{"Viewport":{"Lighting":9,"ShowShadows":true,"ShowGround":true}}""")!;
        var copy=new CadoryxApplicationSettings();copy.CopyFrom(read);
        Assert.Equal(CadoryxLighting.Headlight,copy.Viewport.Lighting);Assert.True(copy.Viewport.ShowShadows);Assert.True(copy.Viewport.ShowGround);
    }

    [Fact]
    public void TheGroundLiesUnderTheModelAndTheFixedLightsShineDownFromTheirSides()
    {
        // No effect is the default.
        Assert.Equal(new CadVisualEffects(CadLighting.Headlight,false,false),default(CadVisualEffects));
        // Only a fixed light casts shadows.
        Assert.False(new CadVisualEffects(CadLighting.Headlight,true,true).CastsShadows);
        Assert.False(new CadVisualEffects(CadLighting.SunLeft,false,true).CastsShadows);
        Assert.True(new CadVisualEffects(CadLighting.SunTop,true,false).CastsShadows);

        // The fixed lights shine down, from the front, towards the side opposite to the one they are named after.
        Assert.Null(CadVisualEffects.SunDirection(CadLighting.Headlight));
        var left=CadVisualEffects.SunDirection(CadLighting.SunLeft)!.Value;var right=CadVisualEffects.SunDirection(CadLighting.SunRight)!.Value;
        var top=CadVisualEffects.SunDirection(CadLighting.SunTop)!.Value;
        foreach(var direction in new[]{left,right,top}){Assert.Equal(1,direction.Length,12);Assert.True(direction.Z<-0.5&&direction.Y>0);}
        Assert.True(left.X>0.3);Assert.Equal(-left.X,right.X,12);Assert.Equal(left.Y,right.Y,12);Assert.True(top.Z<-0.9);
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadVisualEffects.SunDirection((CadLighting)9));

        // The ground: centred under the model, a hair below its lowest point, and wider than the model by its height or by
        // three quarters of its larger side, whichever is more (the shadows of these lights are no longer than the model is high).
        var ground=CadVisualEffects.GroundUnder(new(0,0,0),new(40,30,20))!.Value;
        Assert.Equal(20,ground.Center.X,12);Assert.Equal(15,ground.Center.Y,12);Assert.InRange(ground.Center.Z,-0.2,-0.05);
        Assert.Equal(50,ground.HalfX,12);Assert.Equal(45,ground.HalfY,12);
        var tall=CadVisualEffects.GroundUnder(new(-5,-5,10),new(5,5,110))!.Value;
        Assert.Equal(0,tall.Center.X,12);Assert.True(tall.Center.Z<10&&tall.Center.Z>9);Assert.Equal(105,tall.HalfX,12);Assert.Equal(105,tall.HalfY,12);
        foreach(var direction in new[]{left,right,top})
            Assert.True(Math.Abs(direction.X/direction.Z)*100<=100&&Math.Abs(direction.Y/direction.Z)*100<=100,"A shadow is longer than the model is high.");
        // A single point still has a ground; bounds that are not bounds have none.
        var point=CadVisualEffects.GroundUnder(new(3,4,5),new(3,4,5))!.Value;
        Assert.Equal(0.75,point.HalfX,12);Assert.Equal(0.75,point.HalfY,12);Assert.True(point.Center.Z<5);
        Assert.Null(CadVisualEffects.GroundUnder(new(0,0,0),new(-1,1,1)));
        Assert.Null(CadVisualEffects.GroundUnder(new(0,0,0),new(double.PositiveInfinity,1,1)));
        Assert.Null(CadVisualEffects.GroundUnder(new(double.NaN,0,0),new(1,1,1)));
    }
}
