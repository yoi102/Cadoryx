"""Check the historical live-clip patch on its retained physical-G source base."""
from pathlib import Path
import argparse,importlib.util,os,sys
ROOT=Path(__file__).resolve().parents[2]
def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-root',required=True,type=Path)
    args=parser.parse_args()
    sys.path.insert(0,str(ROOT/'tools/ArtifactRetention'))
    from artifact_storage import require_artifact_storage,_ordinary_ancestors
    storage=require_artifact_storage(ROOT,direct_physical=True)
    base=Path(os.path.abspath(args.base_root))
    if not base.is_relative_to(storage.cache/'inputs'):
        raise ValueError('Use a retained physical-G input base; never the old artifacts entry')
    _ordinary_ancestors(base)
    path=Path(__file__).with_name('Verify-LiveClipPatch.py')
    spec=importlib.util.spec_from_file_location('historical_liveclip_check',path)
    module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
    module.ROOT=base
    module.main()
if __name__=='__main__':main()
