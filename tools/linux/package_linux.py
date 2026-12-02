import os
import sys
import tarfile
import zipfile

def package_linux(source_dir, tar_path, zip_path=None):
    source_dir = os.path.abspath(source_dir)
    base_name = os.path.basename(source_dir)

    print(f"Creating tar.gz: {tar_path}")
    with tarfile.open(tar_path, "w:gz") as tar:
        for root, dirs, files in os.walk(source_dir):
            for file in files:
                full_path = os.path.join(root, file)
                rel_path = os.path.relpath(full_path, os.path.dirname(source_dir))
                tarinfo = tar.gettarinfo(full_path, arcname=rel_path)

                # Executable permissions for binary and shell scripts
                if file == "ArtUro" or file.endswith(".sh"):
                    tarinfo.mode = 0o755
                else:
                    tarinfo.mode = 0o644

                tarinfo.uid = 1000
                tarinfo.gid = 1000
                tarinfo.uname = "arturo"
                tarinfo.gname = "arturo"

                with open(full_path, "rb") as f:
                    tar.addfile(tarinfo, f)

    if zip_path:
        print(f"Creating zip: {zip_path}")
        with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
            for root, dirs, files in os.walk(source_dir):
                for file in files:
                    full_path = os.path.join(root, file)
                    rel_path = os.path.relpath(full_path, os.path.dirname(source_dir))

                    zinfo = zipfile.ZipInfo(rel_path)
                    zinfo.date_time = (2026, 9, 3, 12, 0, 0)
                    zinfo.compress_type = zipfile.ZIP_DEFLATED

                    # Set Unix permission bits in zip external_attr
                    if file == "ArtUro" or file.endswith(".sh"):
                        zinfo.external_attr = 0o755 << 16
                    else:
                        zinfo.external_attr = 0o644 << 16

                    with open(full_path, "rb") as f:
                        zf.writestr(zinfo, f.read())

    print("Packaging complete.")

if __name__ == "__main__":
    if len(sys.argv) < 3:
        print("Usage: python package_linux.py <source_dir> <output_tar_gz> [output_zip]")
        sys.exit(1)
    source = sys.argv[1]
    tar_out = sys.argv[2]
    zip_out = sys.argv[3] if len(sys.argv) > 3 else None
    package_linux(source, tar_out, zip_out)
