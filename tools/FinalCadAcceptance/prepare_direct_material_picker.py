"""Recover original picker input bytes in persistent G inputs, without UI/native work."""
import argparse
import hashlib
import io
from pathlib import Path
import struct
import zlib

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files, registry, valid_id
from artifact_storage import require_artifact_storage

BASELINE = 'tools/CadMaterialDesktopProbe/original-picker-baseline.json'


def original_bytes():
    width,height=64,32
    pixels=bytes(channel for y in range(height) for x in range(width)
                 for channel in ((239,179,34,255) if (x//8+y//8)%2==0 else (30,119,215,255)))
    rows=b''.join(b'\x00'+pixels[y*width*4:(y+1)*width*4] for y in range(height))
    def chunk(kind,value):
        return struct.pack('>I',len(value))+kind+value+struct.pack('>I',zlib.crc32(kind+value)&0xffffffff)
    png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',width,height,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(rows,9))+chunk(b'IEND',b'')
    invalid=b'Cadoryx material acceptance deliberately invalid PNG fixture.\n'
    return png,invalid,pixels


def validate_bytes(baseline,png,invalid,pixels):
    digest=lambda data:hashlib.sha256(data).hexdigest().upper()
    require(baseline['width']==64 and baseline['height']==32 and baseline['schema']==1, 'Original picker dimensions differ')
    require(digest(png)==baseline['imageSha256'] and digest(invalid)==baseline['invalidImageSha256']
            and digest(pixels)==baseline['rgbaPixelSha256'], 'Regenerated picker bytes differ from original recorded hashes')
    from PIL import Image,UnidentifiedImageError
    with Image.open(io.BytesIO(png)) as image:
        image.load()
        require(image.format=='PNG' and image.size==(64,32) and image.convert('RGBA').tobytes()==pixels,
                'Full original picker pixel decode differs')
    try:
        with Image.open(io.BytesIO(invalid)) as image:image.load()
    except UnidentifiedImageError:
        return
    raise ValueError('Deliberately invalid PNG decoded as an image')


def prepare(root,run_id):
    valid_id(run_id)
    storage=require_artifact_storage(root,direct_physical=True)
    build,evidence=registry(root,storage,run_id)
    baseline=read(root/BASELINE)
    png,invalid,pixels=original_bytes();validate_bytes(baseline,png,invalid,pixels)
    destination=storage.cache/'inputs'/run_id/'picker'
    storage.reference(destination,artifacts_only=True)
    require(not destination.exists(), 'Preserve all previous picker preparations')
    destination.mkdir(parents=True)
    image=destination/'checkerboard-64x32.png';bad=destination/'invalid-png.png'
    with image.open('xb') as stream:stream.write(png)
    with bad.open('xb') as stream:stream.write(invalid)
    result=dict(schema=1,state='ORIGINAL_PICKER_INPUT_BYTES_AND_PIXELS_RECOVERED_NOT_UI_ACCEPTED',runId=run_id,
                build=str(build),evidence=str(evidence),inputs=str(destination),baseline=reference(root/BASELINE),
                tool=reference(Path(__file__)),image=reference(image),invalidImage=reference(bad),width=64,height=32,
                rgbaPixelSha256=baseline['rgbaPixelSha256'],actualDesktopActionsRequired=baseline['actualDesktopActionsRequired'],
                originalPngBytesRegeneratedExactly=True,fullPixelDecodeMatches=True,invalidImageRejected=True,
                compilationStarted=False,nativeStarted=False,desktopInputStarted=False,oldArtifactsAccessed=False,AFComplete=False)
    save_new(evidence/'picker-preparation.json',result)
    return verify(root,run_id)


def verify(root,run_id):
    valid_id(run_id)
    storage=require_artifact_storage(root,direct_physical=True)
    build,evidence=registry(root,storage,run_id,require_active=False)
    result=read(evidence/'picker-preparation.json')
    destination=storage.cache/'inputs'/run_id/'picker'
    storage.reference(destination,artifacts_only=True)
    require(result['schema']==1 and result['runId']==run_id and Path(result['build'])==build
            and Path(result['evidence'])==evidence and Path(result['inputs'])==destination
            and result['baseline']==reference(root/BASELINE) and result['tool']==reference(Path(__file__)), 'Picker source identity changed')
    image=destination/'checkerboard-64x32.png';bad=destination/'invalid-png.png'
    require(result['image']==reference(image) and result['invalidImage']==reference(bad)
            and set(ordinary_files(destination))=={image,bad}, 'Exact persistent picker input inventory changed')
    baseline=read(root/BASELINE)
    validate_bytes(baseline,image.read_bytes(),bad.read_bytes(),original_bytes()[2])
    require(result['actualDesktopActionsRequired']==baseline['actualDesktopActionsRequired']
            and result['rgbaPixelSha256']==baseline['rgbaPixelSha256'] and (result['width'],result['height'])==(64,32)
            and result['originalPngBytesRegeneratedExactly'] is True and result['fullPixelDecodeMatches'] is True
            and result['invalidImageRejected'] is True and result['compilationStarted'] is False
            and result['nativeStarted'] is False and result['desktopInputStarted'] is False
            and result['oldArtifactsAccessed'] is False and result['AFComplete'] is False, 'Picker preparation claimed runtime or changed original conditions')
    return result


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode',choices=('prepare','verify'));parser.add_argument('--run-id',required=True)
    args=parser.parse_args();result=prepare(ROOT,args.run_id) if args.mode=='prepare' else verify(ROOT,args.run_id)
    print(__import__('json').dumps(result))
