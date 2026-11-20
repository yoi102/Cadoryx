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
        OcctRuntime.Initialize(); // p60/p63: validates the packaged deployment manifests and sets OCCT resource paths.
        var assembly = typeof(Handle_Standard_Transient).Assembly;
        string managedVersion = assembly.GetName().Version?.ToString()
            ?? throw new InvalidDataException("The OCCT.Wrapper.Foundation assembly version is missing.");
        string packageVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? managedVersion;
        string occtVersion = OCCTFoundation.OcctVersion();
        if (string.IsNullOrWhiteSpace(occtVersion)) throw new InvalidDataException("The native OCCT version is missing.");
        // ABI fingerprint stamped into the OCCT.Wrapper Foundation bridge by the p60 package build.
        string fingerprint = OCCTFoundation.OcctWrapperAbiFingerprint();
        if (string.IsNullOrWhiteSpace(fingerprint)) throw new InvalidDataException("The OCCT.Wrapper ABI fingerprint is missing.");
        return new(managedVersion, packageVersion, fingerprint, occtVersion);
    }
}
