import json
import re
import os
from datetime import datetime
from pathlib import Path
from urllib.parse import unquote

from mitmproxy import http

LOGS = Path(os.environ["CRF_DATA"]) / "logs"
RUNTIME = Path.home() / ".cache/codex-runtimes/codex-primary-runtime"
VERSION = r"[0-9]{1,10}(?:\.[0-9]{1,10}){2}"
PACKAGE = re.compile(
    rf"/codex-primary-runtime/({VERSION})/codex-primary-runtime-win32-x64-\1\.tar\.gz"
)


def running():
    print("CRF_READY", flush=True)


def record(message):
    now = datetime.now()
    LOGS.mkdir(parents=True, exist_ok=True)
    with (LOGS / f"events-{now:%Y-%m-%d}.log").open("a", encoding="utf-8") as log:
        print(now.isoformat(sep=" ", timespec="seconds"), message, file=log)


def installed_version():
    try:
        info = json.loads((RUNTIME / "runtime.json").read_text(encoding="utf-8-sig"))
        version = info["bundleVersion"]
        if (info["targetPlatform"], info["targetArch"]) != ("win32", "x64"):
            return None
        if not re.fullmatch(VERSION, version):
            return None
        for item in ("dependencies/node/bin/node.exe", "dependencies/python/python.exe",
                     "plugins/openai-primary-runtime"):
            if not (RUNTIME / item).exists():
                return None
        return version
    except (OSError, ValueError, KeyError, TypeError):
        return None


def version_numbers(version):
    return tuple(int(part) for part in version.split("."))


def request(flow: http.HTTPFlow):
    req = flow.request
    if req.method != "GET" or req.scheme != "https" or req.port != 443:
        return
    if req.pretty_host.lower() != "persistent.oaistatic.com":
        return
    path = unquote(req.path.partition("?")[0])
    if not path.startswith("/codex-primary-runtime/"):
        return
    match = PACKAGE.fullmatch(path)
    if not match:
        if not path.endswith(".json"):
            record("ALLOW unrecognized package path")
        return
    target = match.group(1)
    current = installed_version()
    detail = f"installed={current} requested={target}"
    if not current or version_numbers(target) >= version_numbers(current):
        record(f"ALLOW {detail}")
        return
    flow.response = http.Response.make(
        403, b"Local runtime downgrade blocked", {"Cache-Control": "no-store"}
    )
    record(f"BLOCK {detail}")
