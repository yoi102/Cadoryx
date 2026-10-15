"""Prepare contextual From/Until consumers only after independent SDK91 reception."""
import argparse
import hashlib
import json
import shutil
from pathlib import Path
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[2]


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def reference(path):
    return {"path": str(path), "sha256": digest(path)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reception", type=Path, required=True)
    parser.add_argument("--attempt", type=int, default=1)
    args = parser.parse_args()
    if not 1 <= args.attempt <= 20:
        raise ValueError("Attempt must be 1 through 20")
    receipt = args.reception.resolve()
    sdk = json.loads(receipt.read_text(encoding="utf-8-sig"))
    if (sdk["state"] != "FINAL91_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN"
            or sdk["version"] != "8.0.1-preview.91"
            or sdk["nativeAbi"] != "1.123" or sdk["bridgeVersion"] != "0.138.0"):
        raise ValueError("Independently received contextual SDK91 required")
    if len(sdk["packages"]) != 14 or len(sdk["native62"]) != 62:
        raise ValueError("Complete package and native inventories required")
    for row in sdk["packages"]:
        if digest(Path(sdk["feed"]) / row["name"]) != row["sha256"]:
            raise ValueError("Qualified SDK package bytes changed")
    for key in ("explicitReturn", "qualification"):
        row = sdk[key]
        if digest(Path(row["path"])) != row["sha256"]:
            raise ValueError("SDK qualification or return evidence changed")

    # Preserve every original passing reader/material test byte. The original
    # failed standalone FromUntil run remains separate and is never overwritten.
    baseline = ROOT / "artifacts/d8-projected-material9"
    verified = json.loads((baseline / "verification.json").read_text(encoding="utf-8-sig"))
    if verified["state"] != "BOTH_NATIVE26_READER_RECTANGLE_AND_HOLE_MATERIAL_VERIFIED":
        raise ValueError("Original 26-case baseline required")
    preparation = json.loads((baseline / "preparation.json").read_text(encoding="utf-8-sig"))
    originals = []
    for row in preparation["files"]:
        path = Path(row["path"])
        if digest(path) != row["sha256"]:
            raise ValueError(f"Frozen original input changed: {path}")
        originals.append(path)

    stage = ROOT / f"artifacts/d8-context-material91-{args.attempt}"
    if stage.exists():
        raise FileExistsError("Preserve prior qualification attempts")
    work = stage / "workspace"
    work.mkdir(parents=True)
    for path in originals:
        target = work / path.relative_to(baseline / "workspace")
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(path, target)
    extra = []
    for name in ("FiniteFromUntilNativeCandidate90.cs",
                 "DirectionalBoundaryCoefficientCertificate91.cs", "CertifiedProjectedFace91.cs",
                 "FiniteFromUntilNativeCandidate91.cs", "FiniteFromUntilNativeCandidate91Tests.cs",
                 "FiniteFromUntilCut91NativeTests.cs", "SurfaceEvaluatorBranchProof.cs",
                 "SurfaceEvaluatorBranchProofTests.cs", "NativeSurfaceEvaluatorProof91.cs",
                 "NativeSurfaceEvaluatorProof91Tests.cs", "FiniteFromUntilOverlap91NativeTests.cs"):
        path = ROOT / "tools/GeneralSurfaceKernelCandidate/drafts" / name
        shutil.copyfile(path, work / name)
        extra.append(reference(path))
    # The original26 boundary-only project did not require the whole surface
    # reader. Native FromUntil and evaluator binding consume this production
    # definition directly, rather than a duplicate or test-only substitute.
    reader = ROOT / "Cadoryx.Kernel.Occt/OcctGeneralSurfaceDataReader.cs"
    shutil.copyfile(reader, work / reader.name)
    extra.append(reference(reader))
    project = work / "Reader.Tests.csproj"
    text = project.read_text(encoding="utf-8-sig")
    if text.count("[8.0.1-preview.90]") != 1:
        raise ValueError("Exact original package reference required")
    project.write_text(text.replace("[8.0.1-preview.90]", "[8.0.1-preview.91]"), encoding="utf-8")
    (work / "expected-native.json").write_text(json.dumps(sdk["native62"], indent=2) + "\n", encoding="utf-8")
    feed = escape(sdk["feed"], {'"': '&quot;'})
    (work / "NuGet.Config").write_text(f'''<configuration><packageSources><clear/>
<add key="exact91" value="{feed}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/>
</packageSources><packageSourceMapping><packageSource key="exact91"><package pattern="OcctSharp*"/></packageSource>
<packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>''', encoding="utf-8")
    result = dict(state="CONTEXT91_ORIGINAL26_FROMUNTIL16_EVALUATOR21_PREPARED_NOT_COMPILED",
                  reception=reference(receipt), baseline=reference(baseline / "verification.json"),
                  workspace=str(work), addedSources=extra, expectedCases=63, expectedNativeCases=46,
                  originalCaseNames=verified["cases"],
                  files=[reference(p) for p in sorted(work.rglob("*")) if p.is_file()],
                  compiled=False, productApplied=False, generalWeightedEvaluatorProof=False,
                  AFComplete=False)
    (stage / "preparation.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(f"Prepared {stage}; no build or native execution started.")


if __name__ == "__main__":
    main()
