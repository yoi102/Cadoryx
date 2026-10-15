"""Check current full regression and terminal provider evidence before F4 runtime."""
from pathlib import Path
from collections import Counter
import hashlib,json,sys,xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
def resolve(row):
    path=Path(row['path'])
    if not path.is_absolute():path=ROOT/path
    assert sha(path)==row['sha256'],path
    return path

if __name__=='__main__':
    preparation,full,provider=map(lambda p:read(Path(p)),sys.argv[1:])
    freezeRef=preparation['applicationFreeze']
    assert full['freeze']==provider['freeze']==freezeRef
    freeze=read(resolve(freezeRef))
    assert preparation['sdk']==freeze['version']
    assert freeze['version'] in ('8.0.1-preview.88','8.0.1-preview.89','8.0.1-preview.90','8.0.1-preview.91')
    assert len(freeze['deferredNames'])==24
    assert freeze['expectedExecuted']==freeze['expectedTotal']-24
    expectedNative={r['name']:r['sha256'] for r in freeze['native62']}
    assert len(expectedNative)==62
    assert len(full['configurations'])==2 and {c['configuration'] for c in full['configurations']}=={'Release','Debug'}
    for configuration in full['configurations']:
        label=configuration['configuration']
        source=next(c for c in freeze['configurations'] if c['configuration']==label)
        assert configuration['failed']==configuration['skipped']==0
        assert configuration['passed']==freeze['expectedExecuted']
        terminal=read(resolve(configuration['terminal']))
        assert terminal['exitCode']==0 and terminal['actualNativeBinding'] and not terminal['STEP24Retried']
        tree=ET.parse(resolve(configuration['trx'])).getroot()
        ns={'t':tree.tag.split('}')[0].strip('{')}
        rows=tree.findall('.//t:UnitTestResult',ns)
        assert len(rows)==len({r.attrib['testId'] for r in rows})==freeze['expectedExecuted']
        assert all(r.attrib['outcome']=='Passed' for r in rows)
        expected=Counter(source['discoveredNames'])
        assert sum(expected.values())==freeze['expectedTotal']
        for name in freeze['deferredNames']:
            assert expected[name]==1
            del expected[name]
        assert Counter(r.attrib['testName'] for r in rows)==expected
        binding=read(resolve(configuration['native']))
        assert len(binding['native'])==62
        assert {r['name']:r['sha256'] for r in binding['native']}==expectedNative
        for row in source['payload']:
            assert sha(Path(source['testDirectory'])/row['path'])==row['sha256']
    suite=read(resolve(provider['suite']))
    assert suite['modelsTerminal']
    assert len(provider['scenarios'])==2 and {s['scenario'] for s in provider['scenarios']}=={'drawing','workspace'}
    assert all(s['actualNative62Matched'] and s['assetsAfterClose']==0 for s in provider['scenarios'])
    print('Current exact '+freeze['version']+' regression and terminal model evidence verified; model success and F4 acceptance are separate.')
