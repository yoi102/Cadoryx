"""Freeze app inputs and migrate test/diagnostic setup without changing assertions."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
DEST = Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')


def sha(data):
    return hashlib.sha256(data).hexdigest().upper()


def actual_test_class(text):
    declarations = re.findall(r'public sealed(?: partial)? class (\w+)', text)
    if not declarations:
        raise ValueError('Actual public test class required, not filename inference')
    return declarations[0]


def main():
    receipt = DEST / 'source-migration.json'
    if receipt.exists():
        raise ValueError('Preserve source migration receipt')
    tracked = subprocess.check_output(['git', 'ls-files'], cwd=ROOT, text=True).splitlines()
    projects = [Path(p) for p in tracked if p.endswith('.csproj')]
    active = []
    # Old explicitly pinned candidate/revision/draft projects remain historical inputs.
    for project in projects:
        text = (ROOT / project).read_text(encoding='utf-8-sig')
        if project.as_posix() == 'Cadoryx.Tests/Cadoryx.Tests.csproj' or (
                project.parts[0] in ('tools', 'integrations') and '$(OcctSharpVersion)' in text):
            active.append(project)
    changed, linked = [], []
    helper = ROOT / 'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs'
    for project in active:
        matches = []
        for name in tracked:
            p = Path(name)
            if p.suffix != '.cs' and not name.endswith('.cs.txt'):
                continue
            if project.parent not in p.parents:
                continue
            if any(s in p.parts for s in ('drafts', 'revision2', 'revision3', 'revision4')):
                continue
            before = (ROOT / p).read_bytes()
            after, count = re.subn(rb'\bShapeFactory\.(CreateBox|CreateSphere|CreateCylinder|CreateCone)\b',
                                   rb'NativePrimitiveFixtures.\1', before)
            if count:
                assert after.replace(b'NativePrimitiveFixtures.', b'ShapeFactory.') == before
                (ROOT / p).write_bytes(after)
                matches.append(name)
                changed.append({'path': name, 'calls': count, 'before': sha(before), 'after': sha(after)})
        if matches:
            before = (ROOT / project).read_bytes()
            newline = b'\r\n' if b'\r\n' in before else b'\n'
            relative = os.path.relpath(helper, ROOT / project.parent).replace('\\', '/')
            item = ('  <ItemGroup><Compile Include="' + relative +
                    '" Link="NativePrimitiveFixtures.cs" /></ItemGroup>').encode() + newline
            assert before.count(b'</Project>') == 1
            (ROOT / project).write_bytes(before.replace(b'</Project>', item + b'</Project>'))
            linked.append(project.as_posix())
    source = DEST / 'source'
    source.mkdir()
    files = set(tracked) | {'tools/NativePrimitiveMigration/receive.py',
                           'tools/NativePrimitiveMigration/prepare.py',
                           'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs'}
    inputs = []
    # Use the exact working source, including but never committing the user's XAML.
    for name in sorted(files):
        if (not name.endswith(('.cs', '.csproj', '.props', '.targets', '.slnx', '.json', '.config', '.Config',
                               '.xaml', '.resx', '.txt', '.csv', '.step', '.xbf', '.xml', '.png', '.ico', '.manifest', '.stp', '.igs', '.iges', '.brep', '.ttf', '.otf', '.svg', '.pdf', '.bin', '.cadoryx'))
                and not name.startswith('Cadoryx.Tests/Fixtures/')):
            continue
        if name.startswith(('capability-evidence/', '.github/', 'docs/')):
            continue
        path = ROOT / name
        if not path.is_file():
            continue
        target = source / name
        target.parent.mkdir(parents=True, exist_ok=True)
        data = path.read_bytes()
        target.write_bytes(data)
        inputs.append({'path': name, 'sha256': sha(data)})
    receipt.write_text(json.dumps({'schema': 1, 'source': str(source), 'inputs': inputs,
        'testDiagnosticChanges': changed, 'fixtureLinkedOnlyTo': linked,
        'productionOldCallCount': 0, 'historicalCandidatesNotMigrated': True,
        'userXamlSha256': sha((ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml').read_bytes())}, indent=2)+'\n')
    print(json.dumps({'source': str(source), 'files': len(inputs), 'testDiagnosticCalls': sum(r['calls'] for r in changed),
                      'fixtureProjects': len(linked), 'receiptSha256': sha(receipt.read_bytes())}))


if __name__ == '__main__':
    main()
