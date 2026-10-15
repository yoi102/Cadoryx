"""Compare a complete SDK delivery with independently pinned payload manifests.

This does not qualify an SDK, infer a DLL closure from loaded modules, or change
the application's dependency. The caller must authenticate the manifests against
the completed SDK qualification and its explicit return before receiving a pack.
Legacy inspect_packages/native62 remains unchanged for historical candidates.
"""
from collections.abc import Mapping
from pathlib import Path, PurePosixPath
import hashlib
import re
import stat
import xml.etree.ElementTree as ET
import zipfile

from sdk_package_evidence import sha


MANAGED_IDS = frozenset({"OcctSharp", *("OcctSharp." + part for part in (
    "Runtime", "Foundation", "Geometry", "Modeling", "MeshData", "Mesh", "Documents",
    "DataExchange", "Visualization", "Xde", "IVtk", "Draw"))})
PACKAGE_IDS = MANAGED_IDS | {"OcctSharp.Native.win-x64"}
NATIVE_PREFIXES = {"runtimes/win-x64/native", "buildTransitive/win-x64/occt"}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def leaf(name):
    require(isinstance(name, str) and name and name == PurePosixPath(name).name
            and not any(ord(char) < 32 or char in '<>:"/\\|?*' for char in name)
            and not name.endswith((".", " "))
            and not re.match(r"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", name, re.I),
            "An ordinary Windows filename is required")
    return name


def digest(value):
    require(isinstance(value, str) and re.fullmatch(r"[0-9a-fA-F]{64}", value), "Invalid SHA256")
    return value.upper()


def manifest(values):
    require(isinstance(values, Mapping) and values, "A complete authenticated payload manifest is required")
    result, seen = {}, set()
    for name, value in values.items():
        leaf(name)
        require(name.lower().endswith(".dll") and name.casefold() not in seen, "Payload manifest has a Windows name collision")
        seen.add(name.casefold())
        result[name] = digest(value)
    return result


def inspect_delivery_packages(feed, rows, version, *, expected_managed, expected_native):
    expected_managed, expected_native = manifest(expected_managed), manifest(expected_native)
    require(set(expected_managed) == {identity + ".dll" for identity in MANAGED_IDS}, "Expected all thirteen managed SDK assemblies")
    require("OcctSharp.Native.dll" in expected_native, "Expected the complete native manifest including the bridge")
    require(isinstance(version, str) and version, "An exact SDK version is required")
    leaf("OcctSharp." + version + ".nupkg")
    rows = list(rows)
    require(len(rows) == 14 and len({row["name"].casefold() for row in rows}) == 14, "Expected fourteen distinct SDK packages")
    feed = Path(feed)
    identities, managed, native, packages = {}, {}, {}, []
    cases = {"managed": {}, "native": {}}
    for row in rows:
        name = leaf(row["name"])
        require(name.lower().endswith(".nupkg"), "Expected a NuGet archive")
        path = feed / name
        package_sha = digest(row["sha256"])
        require(sha(path) == package_sha, "Package SHA256 mismatch: " + name)
        with zipfile.ZipFile(path) as archive:
            names = archive.namelist()
            require(len(names) == len(set(names)), "Duplicate archive members")
            for item in archive.infolist():
                member = PurePosixPath(item.filename)
                require(item.filename and not member.is_absolute() and ".." not in member.parts
                        and "\\" not in item.filename and ":" not in item.filename
                        and stat.S_IFMT(item.external_attr >> 16) != stat.S_IFLNK, "Unsafe archive member")
            specs = [name for name in names if name.endswith(".nuspec")]
            require(len(specs) == 1, "Expected one NuGet identity")
            specification = ET.fromstring(archive.read(specs[0]))
            def local(tag):
                return [entry for entry in specification.iter() if entry.tag.split("}")[-1] == tag]
            ids, versions = local("id"), local("version")
            require(len(ids) == len(versions) == 1, "Ambiguous NuGet identity")
            identity = ids[0].text
            require(identity in PACKAGE_IDS and identity not in identities and versions[0].text == version
                    and name.casefold() == f"{identity}.{version}.nupkg".casefold(), "Unexpected SDK package identity/version")
            dependencies = [dict(entry.attrib) for entry in local("dependency")]
            for dependency in dependencies:
                if dependency.get("id", "").casefold().startswith("occtsharp"):
                    require(dependency["id"] in PACKAGE_IDS and dependency.get("version") == f"[{version}]", "SDK dependency is not exactly pinned")
            identities[identity] = dependencies
            for member in names:
                if not member.lower().endswith(".dll"):
                    continue
                item = PurePosixPath(member)
                filename = leaf(item.name)
                parent = str(item.parent)
                if parent == "lib/net10.0":
                    require(identity in MANAGED_IDS and filename == identity + ".dll", "Managed payload is in the wrong package")
                    kind, target = "managed", managed
                elif parent in NATIVE_PREFIXES:
                    require(identity == "OcctSharp.Native.win-x64", "Native payload is in the wrong package")
                    kind, target = "native", native
                else:
                    raise ValueError("DLL is outside the qualified payload layout: " + member)
                previous_case = cases[kind].setdefault(filename.casefold(), filename)
                require(previous_case == filename, "Windows DLL name collision")
                value = hashlib.sha256(archive.read(member)).hexdigest().upper()
                require(filename not in target or target[filename] == value, "Conflicting duplicate payload")
                target[filename] = value
            packages.append(dict(name=name, sha256=package_sha, id=identity, version=version, dependencies=dependencies))
    require(set(identities) == PACKAGE_IDS, "SDK package family is incomplete")
    require(managed == expected_managed, "Managed payload differs from the complete authenticated manifest")
    require(native == expected_native, "Native payload differs from the complete authenticated manifest")
    return dict(packages=packages, managed=managed, native=native,
                counts=dict(packages=14, managed=len(managed), native=len(native)),
                scope="Exact package/payload inspection only; SDK qualification and application acceptance remain separate")
