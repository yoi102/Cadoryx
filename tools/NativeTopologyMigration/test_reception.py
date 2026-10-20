"""Exercise the new package reception without loading any SDK/native payload."""
import hashlib
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile
import qualify_app as q


class TopologyReceptionTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(prefix='receive-',dir=os.environ['CADORYX_TOPOLOGY_FIXTURE_ROOT'])
        self.root=Path(self.temp.name);q.shared.physical(self.root)
        self.sdk=self.root/'sdk';self.dest=self.root/'received';self.sdk.mkdir();self.pack=self.sdk/'packages1';self.pack.mkdir()
        self.feed=self.pack/'feed1';self.feed.mkdir()

    def tearDown(self):self.temp.cleanup()

    def fixture(self, native_count=62, bad_sibling=False, duplicate_id=False):
        native={f'Native{n}.dll':hashlib.sha256(f'native{n}'.encode()).hexdigest().upper() for n in range(native_count)}
        managed={name+'.dll':{'sha256':hashlib.sha256(name.encode()).hexdigest().upper()} for name in q.PACKAGE_IDS if name!='OcctSharp.Native.win-x64'}
        packages=[]
        for index,name in enumerate(sorted(q.PACKAGE_IDS)):
            file=self.feed/(name+'.nupkg')
            with zipfile.ZipFile(file,'w') as archive:
                version='[wrong]' if bad_sibling and index==0 else '['+q.VERSION+']'
                archive.writestr(name+'.nuspec','<package><metadata><id>'+name+'</id><version>'+q.VERSION+
                    '</version><dependencies><dependency id="OcctSharp.Runtime" version="'+version+'" /></dependencies></metadata></package>')
                if name=='OcctSharp.Native.win-x64':
                    for n in range(native_count):archive.writestr(f'runtimes/win-x64/native/occt/Native{n}.dll',f'native{n}'.encode())
                else:archive.writestr('lib/net10.0/'+name+'.dll',name.encode())
            packages.append({'id':name,**q.ref(file)})
        if duplicate_id:packages[-1]['id']=packages[0]['id']
        for name,value in [('packages.json',{'version':q.VERSION,'files':packages}),('native-payload.json',native),('managed-payload.json',managed)]:
            q.write(self.pack/name,value)
        (self.sdk/'source.zip').write_bytes(b'source archive fixture')
        (self.sdk/'audit.json').write_bytes(b'audit fixture')
        gates=[]
        for n in range(29):
            file=self.sdk/(str(n)+'.json');q.write(file,{'state':'AUDITED_PASS','audit':q.ref(self.sdk/'audit.json')});gates.append(q.ref(file))
        q.write(self.pack/'qualification.json',{'state':'LOCAL_NATIVE_BUILDERS_MAIN_COLD_AFFECTED_SCOPE_PASS_NOT_FULLSDK',
            'nativeBuilds':{'Main':{'freshNativeCompilation':False},'Cold':{'freshNativeCompilation':True}},'gates':gates})
        identity={'state':'IMMUTABLE_LOCAL_NATIVE_BUILDERS102_AFFECTED_SCOPE_NOT_FULLSDK','version':q.VERSION,
            'nativeAbi':'1.132','bridgeVersion':'0.150.0','feed':str(self.feed),
            'qualification':q.ref(self.pack/'qualification.json'),'sourceArchive':q.ref(self.sdk/'source.zip'),
            'packages':q.ref(self.pack/'packages.json'),'nativePayload':q.ref(self.pack/'native-payload.json'),
            'managedPayload':q.ref(self.pack/'managed-payload.json')}
        q.write(self.pack/'identity.json',identity)
        q.write(self.sdk/'resource-return.json',{'state':'NATIVE_BUILDERS102_QUALIFIED_RETURNED','sdkHeavyAllowed':False,
            'identity':q.ref(self.pack/'identity.json'),'qualification':identity['qualification']})
        return q.sha(self.pack/'identity.json'),q.sha(self.sdk/'resource-return.json')

    def call(self, pins):
        with patch.multiple(q,DEST=self.dest,SDK=self.sdk):q.receive(*pins)

    def test_exact_package_set_is_received(self):
        self.call(self.fixture());data=q.read(self.dest/'reception.json')
        self.assertEqual((len(data['packages']),len(data['native62']),len(data['managed13'])),(14,62,13))

    def test_changed_identity_rejects_before_destination_creation(self):
        pins=self.fixture();(self.pack/'identity.json').write_bytes(b'tampered')
        with self.assertRaisesRegex(ValueError,'Pinned input changed'):self.call(pins)
        self.assertFalse(self.dest.exists())

    def test_incomplete_native_payload_rejects(self):
        with self.assertRaises(AssertionError):self.call(self.fixture(native_count=61))
        self.assertFalse(self.dest.exists())

    def test_wrong_sibling_version_rejects(self):
        with self.assertRaises(AssertionError):self.call(self.fixture(bad_sibling=True))
        self.assertFalse(self.dest.exists())

    def test_duplicate_package_identity_rejects(self):
        with self.assertRaises(AssertionError):self.call(self.fixture(duplicate_id=True))
        self.assertFalse(self.dest.exists())

    def test_existing_reception_is_preserved(self):
        pins=self.fixture();self.dest.mkdir();marker=self.dest/'marker';marker.write_bytes(b'keep')
        with self.assertRaisesRegex(ValueError,'Preserve existing'):self.call(pins)
        self.assertEqual(marker.read_bytes(),b'keep')


if __name__=='__main__':unittest.main()
