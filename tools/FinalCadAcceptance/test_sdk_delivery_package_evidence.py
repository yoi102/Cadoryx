"""Tiny archive fixtures only. No SDK restore, native load, or production cleanup."""
from pathlib import Path
import hashlib
import shutil
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile

from sdk_delivery_package_evidence import MANAGED_IDS, PACKAGE_IDS, inspect_delivery_packages
from sdk_package_evidence import inspect_packages, sha


class DeliveryPackageEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(tempfile.mkdtemp(prefix="cadoryx-delivery-evidence-"))
        self.version = "8.0.1-preview.93"

    def tearDown(self):
        # Only our newly created ordinary Temp fixture. Never use old artifacts,
        # repository obj, or a path enumerated and passed to another shell.
        resolved = self.root.resolve()
        if resolved.parent != Path(tempfile.gettempdir()).resolve() or not resolved.name.startswith("cadoryx-delivery-evidence-") or self.root.is_symlink():
            raise RuntimeError("Fixture cleanup target escaped its exact Temp scope")
        shutil.rmtree(resolved)

    def family(self, count=84, lowercase=False):
        self.rows, self.managed, self.native = [], {}, {}
        for identity in sorted(PACKAGE_IDS):
            name = f"{identity}.{self.version}.nupkg"
            if lowercase:
                name = name.lower()
            package = ET.Element("package")
            metadata = ET.SubElement(package, "metadata")
            ET.SubElement(metadata, "id").text = identity
            ET.SubElement(metadata, "version").text = self.version
            dependencies = ET.SubElement(metadata, "dependencies")
            dependency_ids = sorted(MANAGED_IDS - {"OcctSharp"}) if identity == "OcctSharp" else ["OcctSharp.Native.win-x64"] if identity == "OcctSharp.Runtime" else []
            for dependency in dependency_ids:
                ET.SubElement(dependencies, "dependency", id=dependency, version=f"[{self.version}]")
            with zipfile.ZipFile(self.root / name, "w") as archive:
                archive.writestr(identity + ".nuspec", ET.tostring(package))
                if identity in MANAGED_IDS:
                    filename, data = identity + ".dll", ("managed fixture:" + identity).encode()
                    self.managed[filename] = hashlib.sha256(data).hexdigest().upper()
                    archive.writestr("lib/net10.0/" + filename, data)
                else:
                    for filename in ["OcctSharp.Native.dll", *(f"TK{n:03}.dll" for n in range(count - 1))]:
                        data = ("native fixture:" + filename).encode()
                        self.native[filename] = hashlib.sha256(data).hexdigest().upper()
                        archive.writestr("buildTransitive/win-x64/occt/" + filename, data)
            self.rows.append(dict(name=name, sha256=sha(self.root / name)))
        return self.rows

    def inspect(self):
        return inspect_delivery_packages(self.root, self.rows, self.version, expected_managed=self.managed, expected_native=self.native)

    def rewrite(self, identity, replacements=None, extras=None):
        row = next(row for row in self.rows if row["name"].casefold() == f"{identity}.{self.version}.nupkg".casefold())
        path = self.root / row["name"]
        with zipfile.ZipFile(path) as archive:
            members = {name: archive.read(name) for name in archive.namelist()}
        members.update(replacements or {})
        members.update(extras or {})
        replacement = path.with_suffix(".replacement")
        with zipfile.ZipFile(replacement, "w") as archive:
            for name, data in members.items():
                archive.writestr(name, data)
        replacement.replace(path)
        row["sha256"] = sha(path)

    def test_exact_84_manifest_passes_without_relabeling_it_as_native62(self):
        self.family()
        result = self.inspect()
        self.assertEqual(dict(packages=14, managed=13, native=84), result["counts"])
        self.assertEqual(self.native, result["native"])
        self.assertNotIn("native62", result)
        with self.assertRaises(AssertionError):
            inspect_packages(self.root, self.rows, self.version)

    def test_original_62_package_inspector_retains_its_existing_gate(self):
        self.family(62)
        self.assertEqual(62, len(inspect_packages(self.root, self.rows, self.version)["native62"]))
        self.assertEqual(62, self.inspect()["counts"]["native"])

    def test_loaded_subset_53_cannot_substitute_for_complete_84_manifest(self):
        self.family(53)
        self.native.update({f"absent-{n}.dll": "A" * 64 for n in range(31)})
        with self.assertRaisesRegex(ValueError, "Native payload differs"):
            self.inspect()

    def test_recovered_global_cache_lowercase_filenames_keep_exact_nuspec_ids(self):
        self.family(lowercase=True)
        self.assertEqual(84, self.inspect()["counts"]["native"])

    def test_outer_package_hash_is_required_before_reading_payload(self):
        self.family()
        self.rows[0]["sha256"] = "0" * 64
        with self.assertRaisesRegex(ValueError, "Package SHA256"):
            self.inspect()

    def test_changed_native_bytes_fail_even_with_a_new_correct_package_hash(self):
        self.family()
        self.rewrite("OcctSharp.Native.win-x64", {"buildTransitive/win-x64/occt/TK000.dll": b"changed fixture"})
        with self.assertRaisesRegex(ValueError, "Native payload differs"):
            self.inspect()

    def test_windows_case_collision_is_not_hidden_by_identical_dll_bytes(self):
        self.family()
        self.rewrite("OcctSharp.Native.win-x64", extras={"buildTransitive/win-x64/occt/tk000.dll": b"native fixture:TK000.dll"})
        with self.assertRaisesRegex(ValueError, "Windows DLL name collision"):
            self.inspect()

    def test_floating_sdk_dependencies_are_rejected(self):
        self.family()
        text = f'<package><metadata><id>OcctSharp</id><version>{self.version}</version><dependencies><dependency id="OcctSharp.Runtime" version="*" /></dependencies></metadata></package>'
        self.rewrite("OcctSharp", {"OcctSharp.nuspec": text.encode()})
        with self.assertRaisesRegex(ValueError, "exactly pinned"):
            self.inspect()

    def test_archive_traversal_is_rejected_before_any_extraction(self):
        self.family()
        self.rewrite("OcctSharp.Native.win-x64", extras={"../outside.dll": b"fixture"})
        with self.assertRaisesRegex(ValueError, "Unsafe archive member"):
            self.inspect()

    def test_unaccounted_dll_layout_is_not_silently_ignored(self):
        self.family()
        self.rewrite("OcctSharp.Native.win-x64", extras={"untracked/extra.dll": b"fixture"})
        with self.assertRaisesRegex(ValueError, "outside the qualified payload layout"):
            self.inspect()

    def test_expected_manifest_cannot_hide_a_windows_name_collision(self):
        self.family()
        self.native["tk000.dll"] = self.native["TK000.dll"]
        with self.assertRaisesRegex(ValueError, "manifest has a Windows name collision"):
            self.inspect()

    def test_complete_manifest_is_mandatory(self):
        self.family()
        self.native = {}
        with self.assertRaisesRegex(ValueError, "complete authenticated payload manifest"):
            self.inspect()


if __name__ == "__main__":
    unittest.main(verbosity=2)
