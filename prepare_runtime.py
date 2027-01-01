"""Prepare a clean installer payload without modifying the supplied runtime."""

import base64
import hashlib
import re
import shutil
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT / "payload" / "runtime"
OUTPUT = ROOT / "out" / "runtime"
PRIVATE_KEY = re.compile(rb"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----\s+[A-Za-z0-9+/=]{16,}")


def strip_unused_chain(runtime):
    packages = runtime / "packages"
    module = packages / "mitmproxy" / "certs.py"
    data = module.read_bytes()
    if not PRIVATE_KEY.search(data):
        return
    start = data.index(b"# Compromised eMudhra intermediate CA")
    marker = b'EMUDHRA_CHAIN_PEM = b"""'
    end = data.index(b'"""', data.index(marker, start) + len(marker)) + 3
    cleaned = data[:start] + b'# Unused certificate chain removed by Codex Runtime Guard.\nEMUDHRA_CHAIN_PEM = b""' + data[end:]
    module.write_bytes(cleaned)

    record = packages / "mitmproxy-12.3.2.dist-info" / "RECORD"
    digest = base64.urlsafe_b64encode(hashlib.sha256(cleaned).digest()).rstrip(b"=")
    entry = b"mitmproxy/certs.py,sha256=" + digest + b"," + str(len(cleaned)).encode()
    updated, count = re.subn(rb"(?m)^mitmproxy/certs\.py,[^\r\n]*", entry, record.read_bytes())
    if count != 1:
        raise ValueError("Unexpected mitmproxy package metadata")
    record.write_bytes(updated)


def prepare():
    OUTPUT.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=OUTPUT.parent) as staging:
        runtime = Path(staging) / "runtime"
        shutil.copytree(SOURCE, runtime, ignore=shutil.ignore_patterns("__pycache__", "*.pyc", "*.log"))
        strip_unused_chain(runtime)
        for path in runtime.rglob("*"):
            if path.is_file() and (path.suffix.lower() in {".pfx", ".p12", ".key"} or PRIVATE_KEY.search(path.read_bytes())):
                raise ValueError(f"Possible private key in {path.relative_to(runtime)}")
        if OUTPUT.is_symlink() or OUTPUT.is_junction():
            raise ValueError("The build directory must not be a link")
        if OUTPUT.exists():
            shutil.rmtree(OUTPUT)
        runtime.rename(OUTPUT)


if __name__ == "__main__":
    prepare()
