import _winapi
import os
import sys
import threading
from pathlib import Path

from mitmproxy.certs import CertStore
from mitmproxy.tools.main import mitmdump
import mitmproxy_windows
from mitmproxy_rs.local import LocalRedirector


def watch_parent():
    # A process handle stays bound to the original UI even if Windows reuses its PID.
    parent = _winapi.OpenProcess(_winapi.SYNCHRONIZE, False, os.getppid())

    def wait_for_exit():
        try:
            _winapi.WaitForSingleObject(parent, _winapi.INFINITE)
        finally:
            os._exit(1)

    threading.Thread(target=wait_for_exit, daemon=True).start()


def check_dependencies():
    if not mitmproxy_windows.executable_path().is_file():
        raise RuntimeError("Missing Windows redirector")
    problem = LocalRedirector.unavailable_reason()
    if problem:
        raise RuntimeError(problem)


def main(action):
    root = Path(__file__).resolve().parent
    certs = Path(os.environ["CRF_DATA"]) / "certs"
    check_dependencies()
    if action in ("check", "prepare"):
        sys.path.append(str(root))
        import guard

        if action == "prepare":
            CertStore.from_store(certs, "mitmproxy", 3072)
        print(guard.installed_version() or "unknown")
        return
    if action == "start":
        watch_parent()
        return mitmdump([
            "--mode", "local:ChatGPT.exe",
            "--allow-hosts", r"^persistent\.oaistatic\.com:443$",
            "--set", f"confdir={certs}", "--set", "flow_detail=0",
            "-s", str(root / "guard.py"),
        ])
    raise ValueError("Expected check, prepare or start")


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1]))
