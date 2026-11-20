namespace Cadoryx.NativeOcct.Xde;

/// <summary>Controls one native command and aborts it when disposed before commit.</summary>
public sealed class XdeTransaction : IDisposable
{
    private XdeDocument? document;
    private readonly string? name;

    internal XdeTransaction(XdeDocument document, string? name) { this.document = document; this.name = name; }

    public bool Commit()
    {
        XdeDocument owner = document ?? throw new ObjectDisposedException(nameof(XdeTransaction));
        bool changed = owner.CommitTransaction(name);
        document = null;
        return changed;
    }

    public void Abort()
    {
        XdeDocument owner = document ?? throw new ObjectDisposedException(nameof(XdeTransaction));
        owner.AbortTransaction();
        document = null;
    }

    public void Dispose()
    {
        XdeDocument? owner = Interlocked.Exchange(ref document, null);
        if (owner is null) return;
        try { if (owner.HasOpenTransaction) owner.AbortTransaction(); }
        catch (ObjectDisposedException) { }
    }
}
