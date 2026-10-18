"""Verify the archived pre-integration patch against an explicitly retained base."""
import argparse
import importlib.util
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--base-root", required=True, type=Path)
args = parser.parse_args()
if not args.base_root.is_absolute() or not args.base_root.is_dir():
    raise ValueError("An absolute retained source directory is required")
original = Path(__file__).with_name("Verify-SourcePatch.py")
spec = importlib.util.spec_from_file_location("archived_capping_source_verifier", original)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
# Keep the frozen original verifier and its receipt hashes unchanged.
module.ROOT = args.base_root
module.main()
