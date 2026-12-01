from __future__ import annotations

import os
import pathlib
import sys
import zipfile


def package(app_path: pathlib.Path, destination: pathlib.Path) -> None:
    app_path = app_path.resolve(strict=True)
    destination = destination.resolve()
    executable = app_path / "Contents" / "MacOS" / "ArtUro"
    if not executable.is_file():
        raise RuntimeError(f"Eseguibile mancante: {executable}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_suffix(destination.suffix + ".partial")
    if temporary.exists():
        temporary.unlink()
    with zipfile.ZipFile(temporary, "w", zipfile.ZIP_DEFLATED, compresslevel=7) as archive:
        for current, directories, files in os.walk(app_path):
            directories.sort()
            files.sort()
            current_path = pathlib.Path(current)
            relative_dir = current_path.relative_to(app_path.parent).as_posix() + "/"
            directory_info = zipfile.ZipInfo(relative_dir)
            directory_info.create_system = 3
            directory_info.external_attr = (0o40755 << 16) | 0x10
            archive.writestr(directory_info, b"")
            for name in files:
                source = current_path / name
                relative = source.relative_to(app_path.parent).as_posix()
                info = zipfile.ZipInfo.from_file(source, relative)
                info.create_system = 3
                mode = 0o100755 if source == executable else 0o100644
                info.external_attr = mode << 16
                with source.open("rb") as stream:
                    archive.writestr(info, stream.read(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=7)
    temporary.replace(destination)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Uso: package_mac.py <ArtUro.app> <destinazione.zip>")
    package(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
