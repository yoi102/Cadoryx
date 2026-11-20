namespace Cadoryx.Tests;

/// <summary>
/// Resource check for fixtures disposed by <c>await using</c>. An exception thrown from DisposeAsync replaces whatever the
/// test body threw, and C# gives the fixture no access to that exception. So the check keeps the last few exceptions
/// thrown in the same test flow and reports them together with the held resources. The check itself is unchanged:
/// every counter must be zero when the fixture is disposed.
/// </summary>
internal sealed class FixtureLeakCheck
{
    private const int Kept=5;
    private static readonly AsyncLocal<FixtureLeakCheck?> Current=new();
    static FixtureLeakCheck()=>AppDomain.CurrentDomain.FirstChanceException+=(_,e)=>Current.Value?.Record(e.Exception);

    private readonly Queue<Exception> thrown=new();
    private bool disposing;
    private FixtureLeakCheck(){}

    /// <summary>Starts recording exceptions thrown in the calling test's flow (child tasks included).</summary>
    internal static FixtureLeakCheck Begin(){var check=new FixtureLeakCheck();Current.Value=check;return check;}

    /// <summary>Stops recording, so exceptions raised while the fixture tears down do not crowd out the body's.</summary>
    internal void BeginDispose(){lock(thrown)disposing=true;}

    internal void AssertZero(params (string Name,long Value)[] counters)
    {
        var held=counters.Where(c=>c.Value!=0).ToArray();if(held.Length==0)return;
        Exception[] seen;lock(thrown)seen=[..thrown];
        var message="Fixture still holds resources at dispose: "+string.Join(", ",held.Select(c=>$"{c.Name} = {c.Value}"))+".";
        if(seen.Length>0)message+=" Exceptions thrown in this test before dispose, oldest first (the test may have caught some of them): "+
            string.Join(" | ",seen.Select(e=>e.GetType().FullName+": "+e.Message));
        throw new FixtureLeakException(message,seen.LastOrDefault());
    }

    private void Record(Exception error)
    {
        lock(thrown)
        {
            if(disposing)return;
            thrown.Enqueue(error);if(thrown.Count>Kept)thrown.Dequeue();
        }
    }
}

internal sealed class FixtureLeakException(string message,Exception? inner):Exception(message,inner);
