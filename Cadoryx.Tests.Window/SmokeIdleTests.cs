using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Cadoryx.wpf.Diagnostics;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The smoke runs' idle wait is bounded: when the interface never becomes idle it fails soon, naming the waiting line and
/// what was being done, instead of stopping the whole run silently until the outer limit (seen once on 2026-11-27).
/// </summary>
[Collection("Hidden desktop")]
public sealed class SmokeIdleTests(HiddenDesktop desktop)
{
    [Fact]
    public Task ABusyInterfaceIsReportedWithThePlaceAndTheCommandAndAnIdleOneIsNot()=>desktop.Run(async ()=>
    {
        var limit=SmokeIdle.Limit;SmokeIdle.Limit=TimeSpan.FromMilliseconds(500);
        try
        {
            await SmokeIdle.Wait("idle check");
            // Work that keeps reposting itself above ApplicationIdle, as a stuck loop would.
            bool busy=true;void Spin(){if(busy)Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background,Spin);}
            Spin();
            var clock=Stopwatch.StartNew();
            var error=await Assert.ThrowsAsync<TimeoutException>(()=>SmokeIdle.Wait("terminal command DRAWING CONTRACT"));
            busy=false;
            Assert.True(clock.Elapsed<TimeSpan.FromSeconds(5),$"The timeout took {clock.Elapsed}.");
            Assert.Contains("SmokeIdleTests.cs:",error.Message);
            Assert.Contains("terminal command DRAWING CONTRACT",error.Message);
            await SmokeIdle.Wait("idle again");
        }
        finally{SmokeIdle.Limit=limit;}
    });
}
