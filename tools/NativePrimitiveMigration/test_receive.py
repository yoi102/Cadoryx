"""Small fail-closed reception fixtures; never mutate the real SDK/feed."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import receive


class ReceptionGuards(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(
            prefix='reception-fixture-', dir=receive.DEST)
        self.root = Path(self.temporary.name)
        assert self.root.resolve().is_relative_to(receive.DEST.resolve())
        self.sdk, self.dest = self.root/'sdk', self.root/'received'
        self.sdk.mkdir()

    def tearDown(self):
        self.temporary.cleanup()

    def call(self, pins):
        with patch.multiple(receive, SDK=self.sdk, DEST=self.dest, PINS=pins):
            receive.receive()

    def test_preserves_existing_reception(self):
        self.dest.mkdir()
        marker=self.dest/'marker'
        marker.write_bytes(b'preserve immutable reception')
        with self.assertRaisesRegex(ValueError,'Preserve prior reception'):
            self.call({})
        self.assertEqual(marker.read_bytes(),b'preserve immutable reception')

    def test_tampered_pin_fails_before_creating_destination(self):
        (self.sdk/'identity.json').write_bytes(b'tampered')
        with self.assertRaisesRegex(ValueError,'Pinned SDK input mismatch'):
            self.call({'identity.json':hashlib.sha256(b'qualified').hexdigest().upper()})
        self.assertFalse(self.dest.exists())

    def fixture(self, package_count, native_count, managed_count):
        paths={
            'Main/pack1/packages.json':{'version':receive.VERSION,'files':[{}]*package_count},
            'Main/pack1/native-payload.json':{str(i):'x' for i in range(native_count)},
            'Main/managedrelease1/managed-payload.json':{str(i):'x' for i in range(managed_count)}}
        pins={}
        for name,value in paths.items():
            path=self.sdk/name
            path.parent.mkdir(parents=True,exist_ok=True)
            path.write_text(json.dumps(value))
            pins[name]=receive.sha(path.read_bytes())
        return pins

    def test_partial_package_set_cannot_be_adopted(self):
        with self.assertRaises(AssertionError):
            self.call(self.fixture(13,62,13))
        self.assertFalse(self.dest.exists())

    def test_missing_native_module_cannot_be_adopted(self):
        with self.assertRaises(AssertionError):
            self.call(self.fixture(14,61,13))
        self.assertFalse(self.dest.exists())


if __name__=='__main__':
    unittest.main()
