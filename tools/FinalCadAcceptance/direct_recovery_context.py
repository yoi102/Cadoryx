"""Owned metadata adapter for the unchanged original recovery assertion bodies."""
import os
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools/FinalCadAcceptance"))
from prepare_direct_candidate import read, sha, reference as ref
from prepare_direct_hosts import valid_id
from prepare_direct_recovery import accepted_application
from artifact_storage import _ordinary_ancestors

RUN_ID = valid_id(os.environ["CADORYX_DIRECT_RECOVERY_RUN_ID"])
DRAFT = ROOT / ".local/evidence" / RUN_ID
a = ROOT / ".local/evidence"
AUDIT_OUTPUT = Path(os.environ["CADORYX_DIRECT_RECOVERY_AUDIT_OUTPUT"])
if not AUDIT_OUTPUT.is_absolute() or not AUDIT_OUTPUT.is_relative_to(DRAFT) or ".." in AUDIT_OUTPUT.relative_to(DRAFT).parts:
    raise ValueError("Original auditor output escaped owned runtime evidence")
_ordinary_ancestors(AUDIT_OUTPUT)


def accepted_app(label, ui_culture_revision=False):
    return accepted_application(ROOT, RUN_ID, label, ui_culture_revision)
