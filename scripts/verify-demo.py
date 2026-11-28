#!/usr/bin/env python3
"""Bounded HTTP smoke check for the fictional demo. No credentials or dependencies."""
import argparse
import csv
import io
import json
import sys
import urllib.error
import urllib.parse
import urllib.request


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url", help="Actual HTTPS demo origin, without a path")
    parser.add_argument("--allow-local", action="store_true", help="Allow HTTP at literal 127.0.0.1 for local verification")
    args = parser.parse_args()
    url = urllib.parse.urlsplit(args.url)
    if (url.username or url.password or url.query or url.fragment or url.path not in ("", "/")
            or not url.hostname or (url.scheme != "https"
            and not (args.allow_local and url.scheme == "http" and url.hostname == "127.0.0.1"))):
        parser.error("Use a credential-free HTTPS origin, or explicit --allow-local HTTP at 127.0.0.1.")
    base = urllib.parse.urlunsplit((url.scheme, url.netloc, "", "", ""))
    checks = []

    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, request, fp, code, message, headers, target):
            raise AssertionError("Unexpected redirect; use the final canonical HTTPS origin.")

    # Do not inherit a workstation proxy or cookie jar. TLS certificate checks remain enabled.
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

    def request(path, method="GET", body=None, headers=None, status=200):
        req = urllib.request.Request(base + path, data=body, method=method, headers=headers or {})
        try:
            response = opener.open(req, timeout=120)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            content = response.read(2 * 1024 * 1024 + 1)
            assert len(content) <= 2 * 1024 * 1024, "Response exceeded the smoke-check bound"
            assert response.status == status, f"{method} {path}: expected {status}, received {response.status}"
            assert not response.headers.get_all("Set-Cookie"), "Demo unexpectedly issued a cookie"
            assert "no-store" in response.headers.get("Cache-Control", ""), "Missing no-store"
            assert response.headers.get("X-Frame-Options") == "DENY", "Missing frame denial"
            assert "frame-ancestors 'none'" in response.headers.get("Content-Security-Policy", ""), "Missing CSP"
            assert b"FICTIONAL-PROBE-DO-NOT-USE" not in content, "Probe input reflected"
            for marker in (b"DeveloperExceptionPage", b"StackTrace", b"Authorization: Bearer", b"Data Source="):
                assert marker not in content, "Unexpected diagnostic/credential marker"
            checks.append(f"{method} {path}: {status}")
            return content, response.headers

    def order(number):
        return f"d{number:07d}-0000-4000-8000-{number:012d}"

    paths = ["/", "/Roster", "/Connection", "/History", "/History?Date=2026-11-12"]
    paths += ["/Order/" + order(i) for i in range(1, 13)]
    paths += ["/Print/" + order(4), "/Print/" + order(5), "/Print/Shift"]
    history = None
    for path in paths:
        content, _ = request(path)
        assert b"Fictional portfolio demo" in content, f"{path}: not the real demo page (possibly a hosting loading page)"
        assert b'type="password"' not in content and b'type="file"' not in content, "Operational input exposed"
        assert b'method="post"' not in content.lower(), "Operational form exposed"
        if path == "/History":
            history = content
        if path == "/Print/Shift":
            assert b"FICTIONAL SHIFT PICK LIST" in content and b"DEMO-TOTE" in content
        elif path.startswith("/Print/"):
            assert b"FICTIONAL SAMPLE PICK LIST" in content and b"DEMO-TOTE" in content
    for path in ["/css/site.css", "/js/site.js", "/favicon.svg", "/healthz"]:
        request(path)
    for path in ["/.env", "/App_Data/fulfildesk.db", "/FulfilDesk.Web.pdb", "/Demo/PortfolioDemo.cs"]:
        request(path, status=404)
    content, _ = request("/", method="HEAD")
    assert content == b"", "HEAD unexpectedly returned a body"
    content, headers = request("/History?handler=Sample&Date=2026-11-13")
    assert content.startswith(b"\xef\xbb\xbf"), "CSV missing UTF-8 BOM"
    assert "FICTIONAL-DEMO" in headers.get("Content-Disposition", ""), "CSV filename not labelled"
    rows = list(csv.DictReader(io.StringIO(content.decode("utf-8-sig"))))
    assert len(rows) == 2 and {row["OrderId"] for row in rows} == {order(5), order(6)}, "Incorrect qualifying sample rows"
    assert all(row["DataClassification"] == "FICTIONAL PORTFOLIO DEMO - NOT FOR DISPATCH" for row in rows)
    handlers = {
        "/": ["Open", "Availability", "Refresh", "Assign", "BatchAssign"],
        "/Connection": ["Connect", "Disconnect"],
        "/Roster": ["Preview", "Confirm", "Cancel"],
        "/History": ["Export", "Sample"],
        "/Order/" + order(4): ["Start", "Check", "CheckAll", "Pack", "Assign", "Recheck"],
    }
    for path, names in handlers.items():
        for name in names:
            request(path + "?handler=" + name, method="POST",
                    body=b"accessToken=FICTIONAL-PROBE-DO-NOT-USE",
                    headers={"Content-Type": "application/x-www-form-urlencoded"}, status=405)
    request("/Roster?handler=Preview", method="POST", body=b"malformed fictional upload",
            headers={"Content-Type": "multipart/form-data"}, status=405)
    for method in ["PUT", "PATCH", "DELETE", "OPTIONS"]:
        request("/", method=method, status=405)
    assert request("/History")[0] == history, "Browsing/export/blocked actions changed the visible history"
    print(json.dumps({"result": "PASS", "origin": base, "checks": len(checks),
                      "scope": "HTTP smoke only; not proof of physical print layout, database immutability or source connectivity",
                      "requests": checks}, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (AssertionError, urllib.error.URLError, OSError, KeyError, ValueError) as error:
        print(f"FAIL: {error}", file=sys.stderr)
        sys.exit(1)
