"""Independently receive the immutable qualified native primitive SDK on G:."""
import hashlib
import json
from pathlib import Path
import shutil
import xml.etree.ElementTree as ET
import zipfile

SDK = Path('G:/proCache/OcctSharp/persistent/analytic-owner-direct-g-001/analytic-sdk93-1/primitive-maker98-development7')
DEST = Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
VERSION = '8.0.1-preview.98.native-primitives.7'
PINS = {
    'identity.json': 'BEE034726FFE094DB9097ABEC3CC3A94387DBD39790285C4A932779665416578',
    'Main/finalize1/qualification.json': '3AE409771EB4364FA2193561D5D3B6BD65EF7AA2F31D865E36CC1FB2BB2CDB39',
    'terminal-resource-return1.json': '381192CA4BF76D3840761616A6402518E33E9B321AE27B55B931687F8DAA2F73',
    'delivery-record1.json': '72D5930A2134BF77A9594131B059FB3141A37993A76D8D4F84C21FA24ADED26E',
    'Main/pack1/packages.json': '11C120F95CB97DB92D92BB5C2A85D6CB164490409E609E7BC8F4B8A6F50A254B',
    'Main/pack1/native-payload.json': 'F9DE5C4409E155A3B41F86BAA060BBCA587A1B35A0BADF8B322AD9C066491015',
    'Main/managedrelease1/managed-payload.json': '53C0CA83A6444C453595C04B75F7598B701DBEF40B560FEC021D3CE02E376CC3',
}


def sha(data):
    return hashlib.sha256(data).hexdigest().upper()


def receive():
    if DEST.exists():
        raise ValueError('Preserve prior reception; use its receipt rather than overwrite')
    refs = []
    for relative, expected in PINS.items():
        path = SDK / relative
        if sha(path.read_bytes()) != expected:
            raise ValueError(f'Pinned SDK input mismatch: {relative}')
        refs.append({'path': str(path), 'sha256': expected})
    packages = json.loads((SDK / 'Main/pack1/packages.json').read_text())
    native = json.loads((SDK / 'Main/pack1/native-payload.json').read_text())
    managed = json.loads((SDK / 'Main/managedrelease1/managed-payload.json').read_text())
    assert packages['version'] == VERSION and len(packages['files']) == 14
    assert len(native) == 62 and len(managed) == 13
    observed_native, observed_managed, identities = {}, {}, []
    for row in packages['files']:
        path = Path(row['path'])
        assert path.parent == SDK / 'feed1'
        assert sha(path.read_bytes()) == row['sha256']
        with zipfile.ZipFile(path) as archive:
            assert len(archive.namelist()) == len(set(archive.namelist()))
            spec = ET.fromstring(archive.read(next(n for n in archive.namelist() if n.endswith('.nuspec'))))
            fields = {e.tag.rsplit('}', 1)[-1]: e.text for e in spec.iter()}
            assert fields['id'] == row['id'] and fields['version'] == VERSION
            for node in spec.iter():
                if node.tag.rsplit('}', 1)[-1] == 'dependency' and node.attrib['id'].startswith('OcctSharp'):
                    assert node.attrib['version'].strip('[]') == VERSION
            for name in archive.namelist():
                base = Path(name).name
                if name.endswith('.dll') and '/occt/' in name:
                    assert base in native and sha(archive.read(name)) == native[base]
                    assert base not in observed_native
                    observed_native[base] = native[base]
                elif name.startswith('lib/') and base in managed:
                    assert sha(archive.read(name)) == managed[base]['sha256']
                    observed_managed[base] = managed[base]['sha256']
        identities.append(row)
    assert set(observed_native) == set(native) and set(observed_managed) == set(managed)
    assert len({r['id'] for r in identities}) == 14
    (DEST / 'feed').mkdir(parents=True)
    for row in identities:
        target = DEST / 'feed' / Path(row['path']).name
        shutil.copyfile(row['path'], target)
        assert sha(target.read_bytes()) == row['sha256']
    receipt = {'schema': 1, 'state': 'RECEIVED_QUALIFIED_LOCAL_DEVELOPMENT_NOT_FULLSDK',
               'version': VERSION, 'nativeAbi': '1.130', 'bridgeVersion': '0.146.0',
               'references': refs, 'packages': identities, 'native62': observed_native,
               'managed13': observed_managed, 'feed': str(DEST / 'feed'),
               'applicationBuild': 'NOT RUN', 'applicationRuntime': 'NOT RUN',
               'fullSDK': 'NOT RUN', 'publication': 'NOT RUN'}
    (DEST / 'reception.json').write_text(json.dumps(receipt, indent=2) + '\n')
    print(json.dumps({'receipt': str(DEST / 'reception.json'), 'sha256': sha((DEST / 'reception.json').read_bytes()),
                      'packages': 14, 'managed': 13, 'native': 62}))


if __name__ == '__main__':
    receive()
