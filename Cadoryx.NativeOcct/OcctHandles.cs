namespace OCCT;

/// <summary>
/// Small helpers over the OCCT.Wrapper p60 proxies. Transients are <c>Handle_X</c> value proxies: an empty
/// native handle is a non-null proxy whose <c>IsNull()</c> is true, <c>Share()</c> returns an independent
/// reference, upcasts use <c>As&lt;Base&gt;()</c> and downcasts the static <c>Handle_X.DownCast</c>.
/// </summary>
public static class OcctHandles
{
    /// <summary>True for a missing proxy or an empty native handle.</summary>
    public static bool IsNullHandle(this Handle_Standard_Transient? handle) => handle is null || handle.IsNull();
}
