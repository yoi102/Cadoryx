"""Read-only verification of the uncompiled Preview.96 application source patch."""

from pathlib import Path
import hashlib
import json
import re
import subprocess


ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
EXPECTED = {
    "Cadoryx.Rendering.Occt/CadViewportGraphicsFault.cs",
    "Cadoryx.Rendering.Occt/OcctViewport.cs",
    "Cadoryx.Rendering.Occt/OcctViewport.SectionCapping.cs",
    "Cadoryx.Rendering.Occt/SectionClipTestVisibility.cs",
    "Cadoryx.Rendering.Occt/SectionClipTransaction.cs",
    "Cadoryx.Tests/NativeSectionClipTransactionTests.cs",
}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def main():
    pins = json.loads((HERE / "source-pins.json").read_bytes())
    rows = pins["files"]
    require(len(rows) == 6 and {row["path"] for row in rows} == EXPECTED,
            "Unexpected source file set")
    patch = HERE / "preview96.patch"
    require(digest(patch) == pins["patch"]["sha256"], "Patch changed")
    for row in rows:
        current = ROOT / row["path"]
        actual = digest(current) if current.exists() else None
        require(actual == row["baseSha256"], f"Base changed: {current}")
        prepared = Path(row["prepared"]["path"])
        require(digest(prepared) == row["prepared"]["sha256"], f"Prepared source changed: {prepared}")
        text = prepared.read_text(encoding="utf-8-sig")
        normalized = hashlib.sha256(text.encode("utf-8")).hexdigest().upper()
        require(normalized == row["utf8LfSha256"], f"Normalized source changed: {prepared}")

    tests = next(row for row in rows if row["path"].startswith("Cadoryx.Tests/"))
    text = Path(tests["prepared"]["path"]).read_text(encoding="utf-8-sig")
    attributed = list(re.finditer(
        r"(?P<attrs>(?:^    \[[^\n]+\]\n)+)^    public void (?P<name>\w+)\(", text, re.M))
    anticipated = sum(len(re.findall(r"\bInlineData\(", match["attrs"])) or 1 for match in attributed)
    require(len(attributed) == pins["expectedTestMethods"] and anticipated == pins["anticipatedCases"],
            "Source test inventory changed; this is not runtime discovery")
    subprocess.run(["git", "apply", "--check", "--", str(patch)], cwd=ROOT, check=True)
    print(json.dumps(dict(state="SOURCE_HASH_AND_PATCH_CHECK_ONLY", files=6,
                          sourceMethods=len(attributed), anticipatedCases=anticipated,
                          actualDiscovery="NOT RUN", compilation="NOT RUN", execution="NOT RUN",
                          productionApplied=False, AFComplete=False)))


if __name__ == "__main__":
    main()
