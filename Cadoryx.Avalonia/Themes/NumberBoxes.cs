using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Cadoryx.Ava.Themes;

/// <summary>
/// The up and down buttons of every number box as narrow as MahApps' NumericUpDown has them (UpDownButtonsWidth 22). Fluent's are 34 px
/// each, set in its template, which a style cannot override; a box 90 px wide (the WPF width of many) kept about 4 px for its number
/// (2026-12-08: the sketch editor's grid step showed half of "1" in the published application's pictures). The text box's own padding is
/// narrowed in Themes/Panels.axaml.
/// </summary>
internal static class NumberBoxes
{
    public const double ButtonWidth=22;
    private static bool registered;

    /// <summary>Once for the application: every spinner of a number box gets its narrow buttons when its template is applied.</summary>
    public static void Register()
    {
        if(registered)return;
        registered=true;
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<ButtonSpinner>((spinner,e)=>
        {
            if(spinner.TemplatedParent is not NumericUpDown)return;
            foreach(var name in new[]{"PART_IncreaseButton","PART_DecreaseButton"})
                if(e.NameScope.Find<RepeatButton>(name) is {} button){button.MinWidth=ButtonWidth;button.Width=ButtonWidth;}
        });
    }
}
