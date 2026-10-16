"""Fake tiny DLL/file metadata only. No compiler, native load or window startup."""
from pathlib import Path
import hashlib
import tempfile
import unittest

from audit_direct_hosts import verify_host_payload
from prepare_direct_hosts import ordinary_files, verify_frozen_payload


class DirectHostPayloadTests(unittest.TestCase):
    def payload(self):
        folder = Path(tempfile.mkdtemp(prefix="cadoryx-host-payload-"))
        app, output = folder / "app", folder / "output"
        app.mkdir(); output.mkdir()
        def write(path, data):
            path.parent.mkdir(parents=True, exist_ok=True); path.write_bytes(data)
            return hashlib.sha256(data).hexdigest().upper()
        for index in range(19):
            name = "Cadoryx.wpf.dll" if index == 0 else f"Cadoryx.Fixture{index}.dll"
            data = name.encode(); write(app/name, data); write(output/name, data)
        for name in ("Cadoryx.wpf.exe", "Cadoryx.wpf.deps.json", "Cadoryx.wpf.runtimeconfig.json"):
            data = name.encode(); write(app/name, data); write(output/name, data)
        for culture in ("zh-CN", "ja-JP"):
            for base in (app, output): write(base/culture/"Cadoryx.Lang.resources.dll", culture.encode())
        managed, native = {}, {}
        for index in range(13):
            name = "OcctSharp.dll" if index == 0 else f"OcctSharp.Fixture{index}.dll"
            managed[name] = write(output/name, name.encode())
        for index in range(62):
            name = "OcctSharp.Native.dll" if index == 0 else f"TKFixture{index}.dll"
            native[name] = write(output/"occt"/name, name.encode())
        write(output/"WpfAutoRecoveryConsumer.exe", b"fake-metadata-only")
        return app, output, managed, native

    def test_exact_full_payload_passes_metadata_only(self):
        app, output, managed, native = self.payload()
        verify_host_payload("recovery24", output, app, managed, native)

    def test_missing_or_changed_production_assembly_rejects(self):
        app, output, managed, native = self.payload()
        (output/"Cadoryx.Fixture1.dll").write_bytes(b"different")
        with self.assertRaisesRegex(ValueError, "original19"):
            verify_host_payload("recovery24", output, app, managed, native)

    def test_native_subset_cannot_replace_full_disk_closure(self):
        app, output, managed, native = self.payload()
        # Change expected scope rather than delete fixture files during a live
        # production test. The actual original62 are still present on disk.
        native.pop("TKFixture61.dll")
        with self.assertRaisesRegex(ValueError, "complete retained13/62"):
            verify_host_payload("recovery24", output, app, managed, native)

    def test_changed_actual_native_bytes_reject(self):
        app, output, managed, native = self.payload()
        (output/"occt/TKFixture1.dll").write_bytes(b"different")
        with self.assertRaisesRegex(ValueError, "bytes changed"):
            verify_host_payload("recovery24", output, app, managed, native)

    def test_language_satellite_or_worker_configuration_must_match(self):
        for language in (True, False):
            app, output, managed, native = self.payload()
            target = output/"zh-CN/Cadoryx.Lang.resources.dll" if language else output/"Cadoryx.wpf.runtimeconfig.json"
            target.write_bytes(b"different")
            with self.subTest(language=language), self.assertRaisesRegex(ValueError, "satellite|worker/runtime"):
                verify_host_payload("recovery24", output, app, managed, native)

    def test_main_status_is_a_hook_for_the_qualified_real_application(self):
        app, output, managed, native = self.payload()
        with self.assertRaisesRegex(ValueError, "startup hook"):
            verify_host_payload("main-status36", output, app, managed, native)
        (output/"MainStatusRecovery.dll").write_bytes(b"fake-metadata-only")
        verify_host_payload("main-status36", output, app, managed, native)

    def test_unknown_observer_label_rejects(self):
        app, output, managed, native = self.payload()
        with self.assertRaisesRegex(ValueError, "Unknown"):
            verify_host_payload("other", output, app, managed, native)

    def test_build_time_manifest_also_binds_the_observer_assembly_itself(self):
        app, output, managed, native = self.payload()
        own=output/"WpfAutoRecoveryConsumer.dll";own.write_bytes(b"built-observer")
        frozen=[dict(name=file.relative_to(output).as_posix(),sha256=hashlib.sha256(file.read_bytes()).hexdigest().upper()) for file in ordinary_files(output)]
        verify_frozen_payload(output,frozen)
        own.write_bytes(b"changed-observer")
        # The production dependencies remain correct; the additional manifest
        # is what binds the executed observer to its actual compilation.
        verify_host_payload("recovery24",output,app,managed,native)
        with self.assertRaisesRegex(ValueError,"Build-time payload bytes"):
            verify_frozen_payload(output,frozen)

    def test_extra_duplicate_or_escaping_manifest_entry_rejects(self):
        app, output, managed, native = self.payload()
        frozen=[dict(name=file.relative_to(output).as_posix(),sha256=hashlib.sha256(file.read_bytes()).hexdigest().upper()) for file in ordinary_files(output)]
        for invalid in (frozen+[frozen[0]],frozen[:-1]+[dict(name="../never-read/legacy.dll",sha256="0"*64)]):
            with self.assertRaisesRegex(ValueError,"inventory differs"):
                verify_frozen_payload(output,invalid)
        (output/"unexpected.json").write_bytes(b"extra")
        with self.assertRaisesRegex(ValueError,"inventory differs"):
            verify_frozen_payload(output,frozen)


if __name__ == "__main__":
    unittest.main(verbosity=2)
