"""Write a manual review queue from registration metadata, never scan/delete caches.

This is a documentation export requested by the user. It does not call Plan,
Verify or Apply, lift the manual lock, inspect legacy artifacts or prove that a
candidate directory currently exists/contains no unique files/is unused.
"""
from collections import defaultdict
from datetime import datetime,timezone
import hashlib
import json
from pathlib import Path,PureWindowsPath
import re

ROOT=Path(__file__).resolve().parents[2]
CACHE=PureWindowsPath(r'G:\proCache\Cadoryx')
DOC=ROOT/'docs/MANUAL_DELETE_LEDGER.md'
REPORT=ROOT/'capability-evidence/diagnostics/artifact-retention/manual-delete-ledger.json'
TEXT=ROOT/'docs/MANUAL_DELETE_CANDIDATES.txt'

def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest().upper()
def safe_local(p):
    path=Path(p)
    assert path.is_absolute() and '..' not in path.parts and path.is_relative_to(ROOT)
    assert not path.is_relative_to(ROOT/'artifacts'),'Never probe legacy artifacts'
    return path

def main():
    rows=[]
    for path in sorted((ROOT/'.local/artifact-retention/runs').glob('*.json')):
        r=read(path);assert re.fullmatch(r'[a-z0-9][a-z0-9-]{0,79}',r['id'])
        expected=CACHE/'runs'/r['id']/'build'
        assert PureWindowsPath(r['build'])==expected
        assert r['state'] in ('Active','Completed','Cleaned') and type(r['pinned']) is bool
        rows.append(r)
    protected=defaultdict(list);groups=defaultdict(list)
    for r in rows:
        groups[r['family']].append(r)
        if r['state']=='Active':protected[r['id']].append('登记仍Active，不能据此推断是否有实际进程；保留待核')
        if r['pinned']:protected[r['id']].append('Pinned固定保留')
    for group in groups.values():
        completed=sorted((r for r in group if r['state']=='Completed'),key=lambda r:r['completedUtc'],reverse=True)
        for r in completed[:4]:protected[r['id']].append('该类最新四个完成候选')
        passed=next((r for r in completed if r['outcome']=='Passed'),None)
        if passed:protected[passed['id']].append('该类最近通过候选')
    queue=[];holds=[];keep=[]
    for r in rows:
        item=dict(id=r['id'],path=r['build'],family=r['family'],state=r['state'],pinned=r['pinned'])
        if r['id'] in protected:
            keep.append(dict(**item,reasons=protected[r['id']]));continue
        if r['state']!='Completed':continue
        try:
            qpath=safe_local(r['qualification']['path'])
            assert qpath.is_relative_to(ROOT/'.local/evidence'/r['id'])
            assert sha(qpath)==r['qualification']['sha256'],'完成回执哈希已改变'
            q=read(qpath)
            assert q['schema']==1 and q['runId']==r['id'] and q['outcome']==r['outcome']
            assert q['replay']['command'] and q['replay']['inputs'],'没有完整回放记录'
            for source in q['replay']['inputs']:
                assert sha(safe_local(source['path']))==source['sha256'],'保留回放输入缺失或哈希改变'
            queue.append(dict(**item,qualification=r['qualification'],replayInputsChecked=len(q['replay']['inputs']),
                replayCommand=q['replay']['command'],status='已过登记保留窗口；目录内容/当前消费者/间接依赖仍待删除前复核'))
        except (OSError,ValueError,AssertionError,KeyError) as error:
            holds.append(dict(**item,reason=str(error) or type(error).__name__))
    report=dict(schema=1,recordedUtc=datetime.now(timezone.utc).isoformat(),scope='METADATA_ONLY_MANUAL_REVIEW_QUEUE_NOT_DELETE_AUTHORIZATION',
        registryCount=len(rows),queued=queue,hold=holds,protected=keep,cacheContentsScanned=False,legacyArtifactAccessed=False,
        sizesMeasured=False,deleteExecuted=False,manualLockUnchanged=True,
        userInstruction='要删除的都记录下来、我可以自己删除',
        requiredBeforeManualDelete=['当前测试/构建/SDK作业结束且不再消费该目录','确认目录只是可重建编译输出，没有唯一源码、模型、包或证据','保留源码/包/回放记录；删除后需要重新恢复编译'],
        explicitKeep=[r'G:\proCache\Cadoryx\runs\swig-migration-001',r'G:\proCache\Cadoryx\runs\af-context-full109-001',r'G:\proCache\Cadoryx\runs\af-fullapp109-001',r'G:\proCache\Cadoryx\runs\af-native-construction109-001',
            r'G:\proCache\Cadoryx\persistent',r'G:\proCache\Cadoryx\inputs',str(ROOT/'.local')])
    REPORT.parent.mkdir(parents=True,exist_ok=True)
    REPORT.write_text(json.dumps(report,indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
    lines=['# 手动删除记录','',f'更新：{report["recordedUtc"]}。本次未删除文件。','',
        '## 先看范围','',
        f'已读取 {len(rows)} 条任务登记：{len(queue)} 个旧 build 进入待删复核队列，{len(holds)} 个因回放依据不足暂缓，{len(keep)} 个按保留规则保护。',
        '本次只读取登记、完成回执和直接回放输入哈希。缓存目录内容、占用大小、目录存在性和当前消费者仍待逐目录核对，大小记为未测量。',
        '手动删除前需确认目录内容均可恢复、没有消费者和唯一数据。当前SWIG迁移任务仍为Active/Pinned，保留其全部输入和证据。',
        '删除范围只到每行末尾的 `build` 整目录，不扩大到父目录。删除后重放需要重新恢复/编译；缺失目录不计为本次释放空间。','',
        '## 当前明确保留','',
        r'- `G:\proCache\Cadoryx\runs\swig-migration-001` 与 `G:\proCache\Cadoryx\persistent\swig-migration-001` 保存当前SWIG迁移登记、源码、原实现依据和preimage。整体迁移仍在进行，集中编译和测试待全部源码切换后执行。',
        r'- `G:\proCache\Cadoryx\runs\af-context-full109-001` 保存迁移前契约提示修复的双配置构建及回归记录，继续保留。',
        r'- `G:\proCache\Cadoryx\runs\af-fullapp109-001`：原7572通过/1失败候选；失败来源和回放依赖尚在保留。',
        r'- `G:\proCache\Cadoryx\runs\af-native-construction109-001`：当前109.2已验收编译基线，仍用于程序集核对和后续消费者。',
        r'- `G:\proCache\Cadoryx\persistent`、`G:\proCache\Cadoryx\inputs`、仓库 `.local`：源码、包、模型、工具链、回放输入和失败/测试证据，不能按缓存一并删除。',
        '- OcctSharp 的目录范围由其[手动删除清单](../../OcctSharp/docs/CACHE_DELETION_HANDOFF.md)记录。本次没有重新核对该仓库的目录存在性和大小。',
        '- 原仓库 `artifacts` 的手动清理锁保持，本记录没有访问或检查该入口。','',
        '## 旧 build 待删复核队列','',
        '下列目录已超过登记保留窗口，且完成回执及直接回放输入哈希通过；仍须完成上面的目录内容和消费者复核。','',
        '| 目录完整路径 | 类别 | 完成记录/回放输入 |','| --- | --- | --- |']
    lines += [f'| `{r["path"]}` | {r["family"]} | {r["replayInputsChecked"]} 个输入；{r["state"]} |' for r in queue]
    lines += ['','## 暂缓：回放依据需要修复','','| 目录完整路径 | 原因 |','| --- | --- |']
    lines += [f'| `{r["path"]}` | {r["reason"].replace("|","/")} |' for r in holds]
    if not holds:lines.append('| 无 | 当前直接回放输入均可核对 |')
    lines += ['','## 其余保护目录','','完整逐条保护原因在 [JSON清单](../capability-evidence/diagnostics/artifact-retention/manual-delete-ledger.json) 的 `protected` 中，包括全部Active/Pinned、每类最新四个和最近通过候选。登记Active并不等于已经核实实际进程还在运行，不能自行当作废弃目录。','',
        '便于复制路径的纯文本：[MANUAL_DELETE_CANDIDATES.txt](MANUAL_DELETE_CANDIDATES.txt)。它和本表是同一份待复核队列，未授权自动删除。','',
        '更新方式：`python -B tools/ArtifactRetention/Write-ManualDeleteLedger.py`。此入口只读取登记和已有本地回执，不调用Plan/Verify/Apply，不解除手动锁，也没有删除功能。']
    DOC.write_text('\n'.join(lines)+'\n',encoding='utf-8')
    TEXT.write_text('# 待复核队列；先等当前作业终态。只删build，不删父目录/源码/包/证据。\n'+'\n'.join(r['path'] for r in queue)+'\n',encoding='utf-8')
    print(json.dumps(dict(registered=len(rows),queued=len(queue),held=len(holds),protected=len(keep),report=str(DOC),deleted=0),ensure_ascii=False))

if __name__=='__main__':main()
