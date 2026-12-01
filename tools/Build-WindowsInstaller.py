import argparse
import hashlib
import json
import re
import shutil
import subprocess
from pathlib import Path, PurePosixPath, PureWindowsPath
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def nsis_path(path):
    return str(PureWindowsPath(path)).replace("$", "$$").replace('"', '$\\"')


def main():
    parser = argparse.ArgumentParser(description="Crea il setup NSIS dal pacchetto ufficiale ArtUro Windows x64.")
    parser.add_argument("archive", type=Path, help="ZIP per Windows prodotto da Publish-WindowsBeta.ps1")
    parser.add_argument("--sha256", required=True, help="Checksum SHA-256 dello ZIP Windows")
    parser.add_argument("--nsis-dir", required=True, type=Path, help="Cartella di NSIS con Bin/makensis.exe e COPYING")
    parser.add_argument("--output-dir", type=Path, default=Path.cwd(), help="Cartella di destinazione del setup")
    args = parser.parse_args()

    with args.archive.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != args.sha256.lower():
            parser.error("Il checksum SHA-256 dello ZIP non corrisponde.")

    nsis = args.nsis_dir.resolve()
    compiler = nsis / "Bin/makensis.exe"
    copyright_notice = nsis / "COPYING"
    if not compiler.is_file() or not copyright_notice.is_file():
        parser.error("Indica una cartella NSIS con Bin/makensis.exe e COPYING.")

    output_dir = args.output_dir.resolve()
    output_dir.mkdir(parents=True, exist_ok=True)
    with ZipFile(args.archive) as archive, TemporaryDirectory(prefix="arturo-setup-") as workdir:
        manifest = json.loads(archive.read("release-manifest.json"))
        version = manifest["version"]
        parts = re.fullmatch(r"(\d+)\.(\d+)\.(\d+)(?:-[A-Za-z]+(?:\.(\d+))?)?", version)
        if manifest["product"] != "ArtUro" or manifest["platform"] != "win-x64" or not parts:
            parser.error("Lo ZIP deve contenere una build Windows x64 di ArtUro con versione valida.")
        file_version = ".".join(part or "0" for part in parts.groups())
        output = output_dir / f"ArtUro-{version}-win-x64-Setup.exe"
        if output.exists():
            parser.error(f"Il setup esiste già: {output}")

        work = Path(workdir)
        payload = work / "payload"
        payload.mkdir()
        files = {}
        for member in archive.infolist():
            path = PurePosixPath(member.filename)
            if member.is_dir() or path.as_posix() in {"startup-smoke.json", "self-test.json"}:
                continue
            windows_path = PureWindowsPath(member.filename)
            if windows_path.anchor or ".." in path.parts or "\\" in member.filename or ":" in member.filename:
                parser.error(f"Percorso inatteso nel pacchetto: {path}")
            # Keep compiler input paths short. /oname restores the original names in the installer.
            entry = payload / f"{len(files):04d}.bin"
            with archive.open(member) as contents, entry.open("wb") as stream:
                shutil.copyfileobj(contents, stream)
            files[path] = entry

        notice = PurePosixPath("Legal/NSIS-COPYING.txt")
        files[notice] = payload / "NSIS-COPYING.txt"
        shutil.copyfile(copyright_notice, files[notice])

        install = ["!macro InstallPayload"]
        remove = ["!macro RemovePayload"]
        remove_directories = ["!macro RemoveEmptyDirectories"]
        for directory in sorted({path.parent for path in files}):
            destination = "$INSTDIR" if not directory.parts else f'$INSTDIR\\{nsis_path(directory)}'
            install.append(f'    SetOutPath "{destination}"')
            for path in sorted(path for path in files if path.parent == directory):
                install.append(f'    File "/oname={nsis_path(path.name)}" "payload\\{files[path].name}"')
        for path in sorted(files):
            remove.append(f'    Delete "$INSTDIR\\{nsis_path(path)}"')
        all_directories = {parent for path in files for parent in path.parents if parent.parts}
        for directory in sorted(all_directories, key=lambda path: (-len(path.parts), path)):
            remove_directories.append(f'    RMDir "$INSTDIR\\{nsis_path(directory)}"')
        for lines in (install, remove, remove_directories):
            lines.append("!macroend")

        shutil.copyfile(Path(__file__).with_name("ArtUro.nsi"), work / "ArtUro.nsi")
        (work / "Payload.nsh").write_text("\n".join(install + remove + remove_directories) + "\n", encoding="utf-8")
        subprocess.run(
            [
                str(compiler), "/V2", "/WX", "/INPUTCHARSET", "UTF8",
                f"/DPRODUCT_VERSION={version}", f"/DFILE_VERSION={file_version}",
                f"/DSETUP_FILE={output}", "ArtUro.nsi",
            ],
            cwd=work, check=True,
        )
    print(output)


if __name__ == "__main__":
    main()
