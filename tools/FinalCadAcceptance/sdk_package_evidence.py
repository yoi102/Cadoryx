"""Read exact local package identities and payloads without restoring or executing SDKs."""
from pathlib import Path,PurePosixPath
import hashlib,xml.etree.ElementTree as ET,zipfile

def sha(path):return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()

def inspect_packages(feed,rows,version):
    feed=Path(feed);assert len(rows)==14
    assert len({row['name'] for row in rows})==14
    identities={};managed={};native={};packages=[]
    for row in rows:
        name=row['name'];assert Path(name).name==name and name.endswith('.nupkg')
        path=feed/name;assert sha(path)==row['sha256']
        with zipfile.ZipFile(path) as archive:
            names=archive.namelist();assert len(names)==len(set(names))
            assert all(not PurePosixPath(n).is_absolute() and '..' not in PurePosixPath(n).parts and '\\' not in n for n in names)
            specs=[n for n in names if n.endswith('.nuspec')];assert len(specs)==1
            specification=ET.fromstring(archive.read(specs[0]))
            local=lambda tag:[e for e in specification.iter() if e.tag.split('}')[-1]==tag]
            ids=local('id');versions=local('version');assert len(ids)==len(versions)==1
            identity=ids[0].text;assert identity and identity.startswith('OcctSharp') and versions[0].text==version
            assert name==f'{identity}.{version}.nupkg' and identity not in identities
            dependencies=[dict(e.attrib) for e in local('dependency')]
            for dependency in dependencies:
                if dependency['id'].startswith('OcctSharp'):
                    assert dependency['version']==f'[{version}]',dependency
            identities[identity]=dependencies
            for member in names:
                if not member.endswith('.dll'):continue
                target=managed if member.startswith('lib/net10.0/') else native if member.startswith(('runtimes/win-x64/native/','buildTransitive/win-x64/occt/')) else None
                if target is None:continue
                filename=PurePosixPath(member).name;digest=hashlib.sha256(archive.read(member)).hexdigest().upper()
                assert filename not in target or target[filename]==digest
                target[filename]=digest
            packages.append(dict(name=name,sha256=row['sha256'],id=identity,version=version,dependencies=dependencies))
    assert len(managed)==13 and len(native)==62 and 'OcctSharp.Native.win-x64' in identities
    for identity,dependencies in identities.items():
        for dependency in dependencies:
            if dependency['id'].startswith('OcctSharp'):assert dependency['id'] in identities
    return dict(packages=packages,managed13=managed,native62=native)
