"""One explicitly requested public query. Use only the pinned upstream Exa
keyless search entry point. There is no discovery, API key, gateway, project
context, follow-up fetch, profile sharing, tool loop or retry.
"""
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import sys
from types import SimpleNamespace

HOST = "mcp.exa.ai"
PIN = {
    "plugins/web/keyless_mcp.py": "6d76940d1b4b2568715d3bab727f53061c44ce3e26ea6b9fca5d05fa5bb09d5f",
    "plugins/web/_common.py": "0b6cbe559d010df2b593379c4f7900b7996abccecc5fa2d1089f7328ccafee6a",
    "plugins/__init__.py": "afceb915688f3d01bec6cc3290d83159534c0939edb05775d24a54afb35353dc",
    "plugins/web/__init__.py": "011e3b643392241f9e8afe69a2430a12a00dc24ded7ea2482f70faf6870267e7",
    "agent/web_search_provider.py": "965deba9b467c3fb2959138a8312b58e8a02016a1ac1124bd3c7ca02e1c380ff",
    "agent/provider_base.py": "feda095934b604b19a07a30afddb493f60f46f57712454bb717cc5d67d6068a5",
    "agent/__init__.py": "21cdce89e9ffdb847634bf498b087410cd191a1e375db43928735846fb7ddc86",
    "agent/jiter_preload.py": "bb66461d6e52e54dd2368ad021304d74676824924c45df80f0a3e769c9e5fff3",
}


def restrict(event, args):
    if event in {"subprocess.Popen", "os.system", "os.startfile", "socket.bind"}:
        raise PermissionError()
    if event == "socket.getaddrinfo" and args[:2] != (HOST, 443):
        raise PermissionError()
    if event == "socket.connect":
        host, port = args[1][:2]
        if port != 443 or not ipaddress.ip_address(host).is_global:
            raise PermissionError()


def main():
    if not sys.flags.isolated or not sys.flags.no_site or Path(os.environ["HERMES_HOME"]).resolve() != Path.cwd():
        raise ValueError("isolated")
    source = Path(os.environ.pop("RONIN_NOUS_SOURCE")).resolve(strict=True)
    for relative, pin in PIN.items():
        path = (source / relative).resolve(strict=True)
        if not path.is_relative_to(source) or hashlib.sha256(path.read_bytes()).hexdigest() != pin:
            return dict(status="version")
    request = json.loads(sys.stdin.buffer.readline(1024))
    query = request["query"]
    if set(request) != {"query"} or type(query) is not str or not 2 <= len(query) <= 120 or not query.isprintable():
        raise ValueError("query")
    sys.addaudithook(restrict)
    sys.path.extend([os.environ.pop("RONIN_NOUS_LIB"), str(source)])
    import requests
    from plugins.web import keyless_mcp as provider

    # The upstream helper normally calls requests.post with automatic redirects
    # and unlimited bodies. Restrict transport in this short-lived process only.
    code = "provider"
    used = False

    def post(url, *, json, headers, timeout):
        nonlocal code, used
        if (used or url != "https://" + HOST + "/mcp" or json.get("method") != "tools/call" or
                json["params"] != {"name": "web_search_exa", "arguments": {"query": query, "numResults": 5}}):
            raise PermissionError()
        used = True
        code = "connection"
        with requests.Session() as client:
            client.trust_env = False
            with client.post(url, json=json, headers=headers, timeout=(4, 9), stream=True, allow_redirects=False) as response:
                if response.status_code != 200:
                    code = "limited" if response.status_code == 429 else "http" + str(response.status_code)
                    raise requests.RequestException()
                body = bytearray()
                for chunk in response.iter_content(8192):
                    if len(body) + len(chunk) > 384 * 1024:
                        raise requests.RequestException()
                    body.extend(chunk)
                code = "format"
                return SimpleNamespace(content=bytes(body), status_code=200, headers=response.headers)

    requests.post = post
    result = provider.exa_search_keyless(query, 5)
    if not used or not result.get("success"):
        return dict(status=code)
    out = dict(status="ok", hits=[])
    for row in result["data"]["web"][:5]:
        if not row["url"] or len(row["url"]) > 640:
            continue
        hit = dict(url=row["url"], title=row["title"][:148], excerpt=row["description"][:350])
        out["hits"].append(hit)
        if len(json.dumps(out, ensure_ascii=True)) > 6100:
            out["hits"].pop()
    return out


if __name__ == "__main__":
    stream = sys.stdout
    sys.stdout = sys.stderr
    try:
        reply = main()
    except Exception as exc:
        reply = dict(status={
            "PermissionError":"blocked", "ImportError":"import", "ModuleNotFoundError":"missing",
            "ValueError":"input","AttributeError":"unsupported"}.get(type(exc).__name__,"unavailable"))
    print(json.dumps(reply, ensure_ascii=True), file=stream, flush=True)
