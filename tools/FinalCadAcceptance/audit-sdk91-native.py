"""Audit terminal contextual native hosts without loading or executing OCCT."""
from collections import Counter
from pathlib import Path
import json
from sdk_package_evidence import sha

ROOT = Path(__file__).resolve().parents[2]
SDK = ROOT.parent / "OcctSharp/OcctSharp"
STAGE = SDK / "artifacts/d8-context-unit-1"
read = lambda p: json.loads(p.read_text(encoding="utf-8-sig"))
ref = lambda p: dict(path=str(p), sha256=sha(p))


def case_names(folder, count):
    lines = (folder / "runtime.log").read_text(encoding="utf-8-sig").splitlines()
    runs = [s[4:] for s in lines if s.startswith("RUN ")]
    passes = [s[5:] for s in lines if s.startswith("PASS ")]
    assert runs == passes and len(runs) == len(set(runs)) == count
    return Counter(runs)


old = SDK / "artifacts/d8-local90-unit-1/native-fixture-main-release-3"
original = case_names(old, 71)
previous = read(ROOT / "artifacts/d8-context-native-initial-reception1/verification.json")
expected_new = Counter(previous["new13Names"])
assert len(expected_new) == 13
observations = []
for config, attempt in (("Release", 2), ("Debug", 1)):
    folder = STAGE / f"native-fixture-main-{config.lower()}-{attempt}"
    terminal = read(folder / "exit.json")
    result = read(folder / "result.json")
    inputs = read(folder / "inputs.json")
    assert terminal["exitCode"] == 0
    assert result["state"] == "PASS_ACTUAL_NATIVE_QUALIFICATION_HOST_NOT_MANAGED_OR_PACKAGE"
    assert result["passedCases"] == 84 and not result["productionBridgeDllLoaded"]
    current = case_names(folder, 84)
    assert not original - current and current - original == expected_new
    assert all(current[n] == v for n, v in original.items())
    assert sha(folder / "source.cpp") == inputs["sourceSha256"]
    assert sha(Path(inputs["compiler"])) == inputs["compilerSha256"]
    assert sha(Path(inputs["bridge"])) == inputs["bridgeSha256"]
    generated = STAGE / "workspace/OcctSharp/src/OcctSharp.Native/generated/Modeling/OcctSharp.Modeling.DirectionalBoundary.Generated.cpp"
    assert sha(generated) == inputs["generatedBodySha256"]
    assert inputs["fixtureNeverPackaged"] and not inputs["productionBridgeDllLoaded"]
    assert len(inputs["productionObjects"]) == 204
    for row in inputs["productionObjects"]:
        assert sha(Path(row["path"])) == row["sha256"]
    for module in result["actualCoreModules"]:
        assert Path(module).parent.resolve() == (STAGE / f"workspace/OcctSharp/artifacts/native/{config}").resolve()
        assert Path(module).is_file() and Path(module).name != "OcctSharp.Native.dll"
    observations.append(dict(configuration=config, result=ref(folder / "result.json"),
                             inputs=ref(folder / "inputs.json"), terminal=ref(folder / "exit.json"),
                             retained=71, added=13, productionObjectHashes=204))
assert (STAGE / "native-fixture-main-release-2/source.cpp").read_bytes() == (STAGE / "native-fixture-main-debug-1/source.cpp").read_bytes()
out = ROOT / "artifacts/d8-context-native-both-reception1"
assert not out.exists(), "Preserve prior independent audit"
out.mkdir()
(out / "verification.json").write_text(json.dumps(dict(
    state="CONTEXT91_BOTH_NATIVE84_ORIGINAL71_PLUS13_SOURCE_AND_OBJECTS_VERIFIED",
    configurations=observations, original71=ref(old / "result.json"),
    productionBridgeDllLoaded=False, managedRuntimeAccepted=False,
    packageAccepted=False, SDKGrantStillActive=True, AFComplete=False), indent=2) + "\n", encoding="utf-8")
print("Both native hosts84 verified; original71 retained; no production DLL or package acceptance inferred.")
