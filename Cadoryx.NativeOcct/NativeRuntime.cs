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
        string fingerprint = OCCTFoundation.OcctWrapperAbiFingerprint();
        OcctRuntime.CheckModuleAbi("Foundation", fingerprint);
        var assembly = typeof(OCCTFoundation).Assembly;
        string managedVersion = assembly.GetName().Version?.ToString()
            ?? throw new InvalidDataException("The Foundation assembly version is missing.");
        string packageVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidDataException("The Foundation package version is missing.");
        string occtVersion = OCCTFoundation.OcctVersion();
        if (string.IsNullOrWhiteSpace(occtVersion)) throw new InvalidDataException("The native OCCT version is missing.");
        return new(managedVersion, packageVersion, fingerprint, occtVersion);
    }
}
