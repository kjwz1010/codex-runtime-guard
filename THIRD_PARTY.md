# 第三方组件

安装包附带 Windows x64 离线运行环境。各组件沿用其上游许可。安装后的 `runtime` 文件夹包含 Python 的 `LICENSE.txt`、Python 包的 `*.dist-info` 元数据及各组件随附的许可文件。

| 组件 | 上游与源代码 | 说明 |
| --- | --- | --- |
| CPython 3.13.15 | [CPython](https://github.com/python/cpython/tree/v3.13.15) | 嵌入式 Python |
| mitmproxy 12.3.2 | [mitmproxy](https://github.com/mitmproxy/mitmproxy/tree/v12.3.2) | 构建时从 `certs.py` 移除未使用的 eMudhra 私钥和证书链，并更新包内 RECORD |
| mitmproxy_rs 0.12.16 | [mitmproxy-rs](https://github.com/mitmproxy/mitmproxy_rs) | MIT，附带 mitmproxy_rs.LICENSE |
| mitmproxy-windows 0.12.16 | [mitmproxy-rs](https://github.com/mitmproxy/mitmproxy_rs) | LGPL-3.0-or-later，包含 Windows 网络重定向程序 |
| WinDivert 2.2.2 | [WinDivert](https://github.com/basil00/WinDivert) | 许可文本见 `runtime/packages/mitmproxy_windows/LICENSE` |
| pydivert 3.1.3、ldap3 2.9.1、urwid 4.2.5 | [pydivert](https://pypi.org/project/pydivert/3.1.3/#files) · [ldap3](https://pypi.org/project/ldap3/2.9.1/#files) · [urwid](https://pypi.org/project/urwid/4.2.5/#files) | 版本、作者和许可信息见各自的包元数据 |

完整 Python 依赖版本见[项目的 requirements.txt](https://github.com/kjwz1010/codex-runtime-guard/blob/v2.0.0/requirements.txt)。可在 [PyPI](https://pypi.org/) 按包名和版本查找上游源码与发行文件。

安装向导使用 [Inno Setup](https://jrsoftware.org/isinfo.php) 生成。
