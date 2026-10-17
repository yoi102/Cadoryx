"""Exercise the development SDK boundary using tiny archive fixtures, no native load."""
import base64
import hashlib
import json
from pathlib import Path
from types import SimpleNamespace
import unittest
from unittest.mock import patch

import prepare_direct_candidate as candidate
import test_sdk_delivery_package_evidence as fixtures


class ReceivedDevelopmentSdkTests(unittest.TestCase):
    def setUp(self):
        self.fixture = fixtures.DeliveryPackageEvidenceTests()
        self.fixture.setUp()
        self.fixture.family(count=62)
        self.root = self.fixture.root
        self.cache = self.root / "cache"
        self.feed = self.cache / "persistent/feed"
        self.feed.mkdir(parents=True)
        for row in self.fixture.rows:
            (self.root / row["name"]).rename(self.feed / row["name"])
        self.version = self.fixture.version
        (self.root / "Directory.Build.props").write_text(
            f"<Project><PropertyGroup><OcctSharpVersion>{self.version}</OcctSharpVersion></PropertyGroup></Project>")
        self.baseline = dict(occtSharpPackage=self.version, nativeAbi="1.126", bridgeVersion="0.141.0",
            nativeSha256=self.fixture.native["OcctSharp.Native.dll"].lower())
        self.save("Cadoryx.wpf/runtime-baseline.json", self.baseline)
        self.lock = {row["name"].removesuffix(f".{self.version}.nupkg"): dict(resolved=self.version,
            contentHash=base64.b64encode(hashlib.sha512((self.feed / row["name"]).read_bytes()).digest()).decode())
            for row in self.fixture.rows}
        self.save("Cadoryx.Kernel.Occt/packages.lock.json", dict(dependencies={"net10.0": self.lock}))
        self.receipt = dict(schema=1, state="RECEIVED_LOCAL_DEVELOPMENT14_MANAGED13_NATIVE62", version=self.version,
            nativeAbi="1.126", bridgeVersion="0.141.0", feed=str(self.feed), packages=self.fixture.rows,
            relevantHeadlessGatesPassed=True, applicationAcceptance="NOT RUN", publicPublication="NOT RUN",
            fullSDKDelivery="NOT RUN", outstandingGates=["Cold", "desktop"])
        for kind, values in (("managed", self.fixture.managed), ("native", self.fixture.native)):
            path = self.save(f".local/evidence/sdk/{kind}.json",
                dict(files=[dict(path=name, sha256=value) for name, value in values.items()]))
            self.receipt[kind + "Manifest"] = candidate.reference(path)
        self.path = self.save(".local/evidence/sdk/reception.json", self.receipt)
        self.storage = patch.object(candidate, "require_artifact_storage", return_value=SimpleNamespace(cache=self.cache))
        self.storage.start()

    def tearDown(self):
        self.storage.stop()
        self.fixture.tearDown()

    def save(self, relative, value):
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(value), encoding="utf-8")
        return path

    def inspect(self):
        return candidate.inspect_received_development(self.root, self.path, candidate.sha(self.path))

    def test_exact_received_family_keeps_outstanding_delivery_gates(self):
        result = self.inspect()
        self.assertEqual(dict(packages=14, managed=13, native=62), result["counts"])
        self.assertTrue(result["developmentCandidate"])
        self.assertEqual("NOT RUN", result["fullSDKDelivery"])
        self.assertEqual(["Cold", "desktop"], result["outstandingGates"])

    def test_reception_hash_cannot_be_replaced(self):
        with self.assertRaisesRegex(ValueError, "SHA256 mismatch"):
            candidate.inspect_received_development(self.root, self.path, "0" * 64)

    def test_manifest_mutation_is_rejected(self):
        Path(self.receipt["nativeManifest"]["path"]).write_text("{}")
        with self.assertRaisesRegex(ValueError, "manifest changed"):
            self.inspect()

    def test_receipt_cannot_traverse_into_old_artifacts_before_io(self):
        path = self.root / ".local/evidence/../../artifacts/forbidden.json"
        with patch.object(candidate, "_ordinary_ancestors", side_effect=AssertionError("Unexpected IO")):
            with self.assertRaisesRegex(ValueError, "retained"):
                candidate.inspect_received_development(self.root, path, "0" * 64)

    def test_runtime_identity_must_match(self):
        self.baseline["nativeAbi"] = "1.123"
        self.save("Cadoryx.wpf/runtime-baseline.json", self.baseline)
        with self.assertRaisesRegex(ValueError, "runtime baseline differs"):
            self.inspect()

    def test_partial_family_is_rejected(self):
        self.receipt["packages"] = self.receipt["packages"][:-1]
        self.save(".local/evidence/sdk/reception.json", self.receipt)
        with self.assertRaisesRegex(ValueError, "fourteen"):
            self.inspect()

    def test_lock_hash_must_match_the_exact_archives(self):
        self.lock["OcctSharp"]["contentHash"] = "wrong"
        self.save("Cadoryx.Kernel.Occt/packages.lock.json", dict(dependencies={"net10.0": self.lock}))
        with self.assertRaisesRegex(ValueError, "differs from lock"):
            self.inspect()


if __name__ == "__main__":
    unittest.main()

