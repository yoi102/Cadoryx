namespace OCCT;

/// <summary>Loads the OCCT.CSharp.Wrapper native libraries once and reports a clear error when they are missing.</summary>
public static class OcctRuntime
{
    private static readonly Lazy<string> Version = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Forces OCCTWrap_TKernel (and through it the OCCT runtime) to load.</summary>
    public static void Initialize() => _ = Version.Value;

    /// <summary>OCCT version string of the loaded native runtime.</summary>
    public static string OcctVersion => Version.Value;

    private static string Load()
    {
        try
        {
            string version = TKernel.OCCT_Version_String_Extended();
            if (string.IsNullOrWhiteSpace(version)) throw new InvalidOperationException("The native OCCT version is missing.");
            return version;
        }
        catch (DllNotFoundException exception)
        {
            throw new InvalidOperationException(
                "OCCT native runtime not found: OCCTWrap_*.dll and the OCCT 8.1 DLLs must be next to the application.", exception);
        }
    }
}
