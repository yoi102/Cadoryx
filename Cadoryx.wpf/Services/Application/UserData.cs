using System.IO;

namespace Cadoryx.wpf.Services.Application;

/// <summary>
/// Where the application keeps what belongs to the user: settings, layout, recent files, recovery and the asset cache. Everything moves together into the
/// folder named in CADORYX_USER_DATA, so that a test or a portable copy never reads or writes the files of the installed application.
/// </summary>
public static class UserData
{
    private static string Root(Environment.SpecialFolder folder)=>Environment.GetEnvironmentVariable("CADORYX_USER_DATA") is {Length:>0} own?Path.GetFullPath(own):
        Path.Combine(Environment.GetFolderPath(folder),"Cadoryx");
    public static string Roaming=>Root(Environment.SpecialFolder.ApplicationData);
    public static string Local=>Root(Environment.SpecialFolder.LocalApplicationData);
}
