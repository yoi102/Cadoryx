"""Read-only dependency adapter for the original full material UI assertions."""
import os
from pathlib import Path
import sys

ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/'tools/FinalCadAcceptance'))
from prepare_direct_candidate import read,require,sha
from prepare_direct_hosts import valid_id
from prepare_direct_material_ui import compatibility_values,runtime_context
from artifact_storage import _ordinary_ancestors

RUN_ID=valid_id(os.environ['CADORYX_DIRECT_MATERIAL_UI_RUN_ID'])
DRAFT=ROOT/'.local/evidence'/RUN_ID
AUDIT_OUTPUT=Path(os.environ['CADORYX_DIRECT_MATERIAL_UI_AUDIT_OUTPUT'])
require(AUDIT_OUTPUT.is_absolute() and AUDIT_OUTPUT.is_relative_to(DRAFT)
        and '..' not in AUDIT_OUTPUT.relative_to(DRAFT).parts,'UI auditor receipt escaped owned evidence')
_ordinary_ancestors(AUDIT_OUTPUT)
_checked=False


def require_original_dependencies(name):
    global _checked
    require(name in ('require-followup-runtime.py','audit-material-build.py','audit-material82.py'),'Unknown original material dependency')
    if _checked:return
    context=runtime_context(ROOT,RUN_ID)
    require(read(DRAFT/'runtime-context.json')==context,'Actual UI runtime context differs from independently checked dependencies')
    freeze,prepared,built=compatibility_values(context,sha(DRAFT/'freeze.json'))
    require(read(DRAFT/'freeze.json')==freeze and read(DRAFT/'material-preparation.json')==prepared
            and read(DRAFT/'material-build-verification.json')==built,'Adapted build/picker metadata differs from verified current inputs')
    _checked=True
