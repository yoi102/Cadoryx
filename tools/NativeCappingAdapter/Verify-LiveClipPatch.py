"""Check a frozen, uncompiled live-clip adaptation without changing production."""
from pathlib import Path
import hashlib,json,subprocess

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest().upper()
def check(condition,message):
    if not condition:raise RuntimeError(message)
def main():
    p=json.loads((HERE/'liveclip-source-pins.json').read_bytes())
    check(p['productionApplied'] is False and p['compiled'] is False,'This is a source-only check')
    check({r['path'] for r in p['files']}=={'Cadoryx.Rendering.Occt/OcctViewport.cs','Cadoryx.Rendering.Occt/OcctViewport.SectionCapping.cs'} and len(p['files'])==2,'Unexpected adaptation scope')
    for key in ('patch','sdkContractReception','legacyViewer','originalTransactionTests'):
        row=p[key];check(sha(Path(row['path']))==row['sha256'],'Changed frozen '+key)
    check(Path(p['patch']['path'])==HERE/'preview97-liveclip.patch','Unexpected patch path')
    for row in p['files']:
        check(sha(ROOT/row['path'])==row['baseSha256'],'Base changed; do not reapply adaptation')
        for key in ('base','prepared'):
            ref=row[key];check(sha(Path(ref['path']))==ref['sha256'],'Changed frozen '+key)
        text=Path(row['prepared']['path']).read_text(encoding='utf-8-sig')
        check(hashlib.sha256(text.encode()).hexdigest().upper()==row['utf8LfSha256'],'Changed normalized prepared source')
        if row['path'].endswith('SectionCapping.cs'):
            check('plane.GetEquation()' in text and 'plane.SetEquation(new OcctSharp.Values.Vector4d(' in text,'Live equation calls missing')
            check('=> plane.Equation' not in text and 'plane.Update(equation)' not in text,'Legacy cache/update still used')
        else:
            check('.IsEnabled' not in text and '.SetEnabled(' not in text,'Legacy state API still used')
            check('previous.Select(plane=>plane.IsOn())' in text and 'clipPlanes[index].SetOn(enabled[index])' in text,'Live state backup/restore missing')
    subprocess.run(['git','apply','--check','--',str(HERE/'preview97-liveclip.patch')],cwd=ROOT,check=True)
    print(json.dumps(dict(state='LIVECLIP_SOURCE_HASH_AND_PATCH_CHECK_ONLY',files=2,
        productionApplied=False,compilation='NOT RUN',nativeExecution='NOT RUN',desktop='NOT RUN',AFComplete=False)))
if __name__=='__main__':main()
