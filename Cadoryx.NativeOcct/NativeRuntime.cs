using System.Reflection;
using OCCT;

namespace Cadoryx.NativeOcct;

public sealed record NativeRuntimeSnapshot(string ManagedVersion, string PackageVersion,
    string AbiFingerprint, string OcctVersion);

public static class NativeRuntime
{
    private static readonly Lazy<NativeRuntimeSnapshot> Runtime = new(Read);

    public static NativeRuntimeSnapshot Info => Runtime.Value;

    private static NativeRuntimeSnapshot Read()
    {
        OcctRuntime.Initialize();
        var assembly = typeof(Standard_Transient).Assembly;
        string managedVersion = assembly.GetName().Version?.ToString()
            ?? throw new InvalidDataException("The OCCT.CSharp assembly version is missing.");
        string packageVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? managedVersion;
        string occtVersion = OcctRuntime.OcctVersion;
        // OCCT.CSharp.Wrapper has no separate ABI stamp: the managed package and the native OCCT build identify it.
        string fingerprint = $"OCCT.CSharp.Wrapper/{packageVersion}/OCCT {occtVersion}";
        return new(managedVersion, packageVersion, fingerprint, occtVersion);
    }
}
