"""Read-only storage guard and stable manifest references across the artifacts junction."""
from __future__ import annotations

from dataclasses import dataclass
import json
import os
from pathlib import Path
import stat


def _absolute(path: Path, root: Path) -> Path:
    return Path(os.path.abspath(path if path.is_absolute() else root / path))


def _ordinary_ancestors(path: Path, *, alias: Path | None = None) -> None:
    for item in (path, *path.parents):
        try:
            info = item.lstat()
        except FileNotFoundError:
            continue
        if getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            if alias is None or item != alias:
                raise ValueError(f"Unexpected link in artifact path: {item}")


@dataclass(frozen=True)
class ArtifactStorage:
    repository: Path
    cache: Path
    alias: Path
    direct_physical: bool = False

    def reference(self, path: Path, *, artifacts_only: bool = False) -> str:
        """Return repository-relative references, including physical G paths.

        A missing output leaf is allowed; arbitrary intermediate links are not.
        This only maps paths and never creates or moves anything.
        """
        absolute = _absolute(path, self.repository)
        if self.direct_physical and absolute.is_relative_to(self.alias):
            raise ValueError("The legacy artifacts alias is unavailable in direct physical mode")
        _ordinary_ancestors(absolute, alias=None if self.direct_physical else self.alias)
        resolved = absolute.resolve()
        if resolved.is_relative_to(self.cache):
            return (Path("artifacts") / resolved.relative_to(self.cache)).as_posix()
        if not artifacts_only and resolved.is_relative_to(self.repository):
            return resolved.relative_to(self.repository).as_posix()
        raise ValueError(f"Path outside configured artifact storage: {path}")


def require_artifact_storage(repository: Path, *, direct_physical: bool = False) -> ArtifactStorage:
    """Fail before acceptance tools can read/create cache output at the wrong location."""
    root = _absolute(repository, Path.cwd())
    _ordinary_ancestors(root)
    cleanup_lock = root / ".local/artifact-retention/manual-cleanup.lock"
    if cleanup_lock.exists():
        if not direct_physical:
            raise RuntimeError("User manual cleanup is active; acceptance preparation is stopped")
        _ordinary_ancestors(cleanup_lock)
        cleanup = json.loads(cleanup_lock.read_text(encoding="utf-8-sig"))
        if cleanup.get("directPhysicalWorkAllowed") is not True:
            raise RuntimeError("User manual cleanup is active; independent physical work has not been enabled")
    config = json.loads((root / "artifact-storage.json").read_text(encoding="utf-8-sig"))
    if (config.get("schema") != 1 or config.get("project") != "Cadoryx"
            or config.get("repositoryAlias") != "artifacts"
            or config.get("persistentLocalRoot") != ".local"):
        raise ValueError("Invalid artifact-storage.json")
    configured = Path(config["cacheRoot"])
    if not configured.is_absolute() or configured.drive.startswith("\\\\"):
        raise ValueError("External local cache directory required")
    cache = _absolute(configured, root)
    if (cache == Path(cache.anchor) or cache.is_relative_to(root)
            or root.is_relative_to(cache)):
        raise ValueError("Cache must be a dedicated external directory")
    if not Path(cache.anchor).is_dir():
        raise RuntimeError("Cache volume unavailable; no fallback to C: is allowed")
    _ordinary_ancestors(cache)
    marker_path = cache / ".cadoryx-artifact-storage.json"
    _ordinary_ancestors(marker_path)
    marker = json.loads(marker_path.read_text(encoding="utf-8-sig"))
    if (marker.get("schema") != 1 or marker.get("project") != "Cadoryx"
            or Path(marker.get("cacheRoot", "")) != cache
            or Path(marker.get("repositoryRoot", "")) != root):
        raise ValueError("External storage identity mismatch")
    alias = root / "artifacts"
    if direct_physical:
        # The user can be deleting the entire old directory concurrently.
        # Never stat, resolve, scan, create or replace that alias in this mode.
        return ArtifactStorage(root, cache, alias, direct_physical=True)
    if not os.path.isjunction(alias) or alias.resolve() != cache:
        raise ValueError("artifacts must be the configured directory junction")
    return ArtifactStorage(root, cache, alias)
