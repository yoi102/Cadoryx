"""Accept complete runtime evidence, independently pinning every declared input."""
from collections import Counter
from pathlib import Path
import xml.etree.ElementTree as ET
import run as app

def audit():
    p=app.read(app.DEST/'preparation2.json');t=app.read(app.DEST/'terminal.json')
    assert t['state']=='PASS_FULL_MAIN_TESTS_NOT_AF_COMPLETE' and t['failure'] is None
    assert t['preparation']==app.ref(app.DEST/'preparation2.json')
    lease=app.read(app.pin(t['lease']));assert lease['preparation']==t['preparation']
    app.pin(lease['sdkReturn']);app.pin(p['driver']);app.pin(p['frozenDriver'])
    assert app.sha(p['driver']['path'])==p['frozenDriver']['sha256']
    prior=app.read(app.pin(p['priorApplication']));old=app.read(app.pin(p['priorBuildTerminal']))
    assert prior['outcome']=='Passed' and prior['projects']==55 and old['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
    for command in old['commands']:
        assert command['exitCode']==0
        for name in ('stdout','stderr'):app.pin(dict(path=command[name],sha256=command[name+'Sha256']))
        if command['name'].startswith('build'):
            text=Path(command['stdout']).read_text(encoding='utf-8-sig')
            assert '0 Warning(s)' in text and '0 Error(s)' in text
    for row in p['sourceFiles']:
        assert app.sha(app.DEST/'source'/row['path'])==row['sha256']
        current=app.ROOT/row['path']
        if current.is_file() and not row['path'].startswith('docs/'):assert app.sha(current)==row['sha256']
    if 'rebuilt109' in p:
        rebuilt=app.read(app.pin(p['rebuilt109']))
        assert rebuilt['state']=='BOTH55_REBUILT_WITH_ORIGINAL_CONTRACT_SMOKE_NOT_FULL_AF'
        assert rebuilt['changedProductInputs']==['Cadoryx.Agent/AgentRequestContextBuilder.cs']
        assert rebuilt['originalTestSourcesUnchanged'] is True
        for command in rebuilt['commands']:
            assert command['exitCode']==0
            app.pin(command['stdout']);app.pin(command['stderr'])
            if command['name'].startswith('build'):
                log=app.pin(command['stdout']).read_text('utf-8-sig')
                assert '0 Warning(s)' in log and '0 Error(s)' in log
        for smoke in rebuilt['smoke']:
            assert app.audit_results(app.pin(smoke['trx']),Counter(smoke['originalNames']))==len(smoke['originalNames'])
    locks=app.read(app.pin(p['locks']));assert len(locks)==55
    for row in locks:assert app.sha(app.ROOT/row['path'])==row['sha256']
    reception=app.read(app.pin(p['reception']))
    for row in reception['packages']:assert app.sha(app.OLD/'feed'/Path(row['path']).name)==row['sha256']
    assert len(reception['native62'])==62 and len(reception['managed13'])==13
    original=app.read(app.pin(p['originalFullDiscovery']))['discoveredNames']
    policy=app.read(app.pin(p['policy']));assert policy['state']=='USER_DEFERRED_EXACT_24_KNOWN_STRICT_STEP_FAILURES_NOT_PASSED'
    assert [(c['configuration'],c['name'],c['exitCode']) for c in t['commands']]==[(cfg,name,0) for cfg in ('Release','Debug') for name in ('discover','full')]
    for command in t['commands']:
        app.pin(command['stdout']);app.pin(command['stderr'])
        folder=app.DEST/command['configuration'];start=app.read(folder/(command['name']+'-start.json'))
        assert start['pid']>0 and start['parent']>0
        assert app.read(folder/(command['name']+'-exit.json'))==command
        directory=Path(p['configurations'][command['configuration']]['directory'])
        expected_args=['vstest',str(directory/'Cadoryx.Tests.dll')]
        if command['name']=='discover':expected_args+=['/ListTests']
        else:expected_args+=['/TestCaseFilter:'+app.test_filter(policy['exactTestNames']),'/Logger:trx;LogFileName=runtime.trx','/ResultsDirectory:'+str(folder/'results')]
        assert start['args']==expected_args
    counts=[];first=None
    for cfg in ('Release','Debug'):
        folder=app.DEST/cfg;discovery=app.read(folder/'discovery.json')
        expected=app.expected_cases(discovery['names'],policy['exactTestNames'],original)
        assert first is None or Counter(discovery['names'])==first
        first=Counter(discovery['names']);directory=Path(p['configurations'][cfg]['directory'])
        for row in p['configurations'][cfg]['files']:assert app.sha(directory/row['name'])==row['sha256']
        metadata=app.read(app.pin(p['configurations'][cfg]['sourceMetadata']))
        assert len(metadata['assemblies'])==55
        for row in metadata['assemblies']:assert app.sha(row['file'])==row['sha256']
        result=folder/'results/runtime.trx';count=app.audit_results(result,expected)
        tree=ET.parse(result);defs=tree.findall('.//{*}UnitTest')
        assert tree.find('.//{*}ResultSummary').get('outcome')=='Completed'
        assert all(str(Path(d.get('storage'))).casefold()==str(directory/'Cadoryx.Tests.dll').casefold() for d in defs)
        modules=app.read(folder/'actual-native.json');paths=modules['native']
        assert len(paths)==len({r['name'] for r in paths})==62
        assert {r['name'] for r in paths}==set(reception['native62'])
        for row in paths:assert Path(row['path'])==directory/'occt'/row['name'] and app.sha(app.pin(row))==reception['native62'][row['name']]
        counts.append(dict(configuration=cfg,discovered=len(discovery['names']),passed=count,failed=0,skipped=0,
            original7568Preserved=True,exactDeferredNotPassed=24,trx=app.ref(result),own62=app.ref(folder/'actual-native.json')))
    assert app.sha(app.ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml')=='41F81F57990541085FAFE72D1F7D81EC3AC47D0CB76F4D42C8929AC9909BE154'
    app.write(app.DEST/'independent-runtime-reception.json',dict(state='FULL_MAIN_TESTS_VERIFIED_NOT_AF_COMPLETE',
        configurations=counts,prior55BuildsReused=True,newCompilation=False,preparation=t['preparation'],terminal=app.ref(app.DEST/'terminal.json'),
        desktop='NOT RUN',model='NOT RUN',performance='NOT RUN',AFComplete=False))
    print('PASS full main runtime both configurations',[(r['configuration'],r['passed']) for r in counts],flush=True)

if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser();parser.add_argument('--run-id',default='af-fullapp109-001');args=parser.parse_args()
    app.configure(args.run_id);audit()
