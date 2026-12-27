#!/usr/bin/env python3
"""Read-only startup smoke for a local FulfilDesk + NexaCart + Emplyo stack. No credentials or dependencies."""
import argparse
import json
import sys
import urllib.error
import urllib.parse
import urllib.request


def local_origin(value, name):
    url = urllib.parse.urlsplit(value)
    if (url.username or url.password or url.query or url.fragment or url.path not in ("", "/")
            or url.scheme != "http" or url.hostname != "127.0.0.1"):
        raise ValueError(f"{name}: use a credential-free http://127.0.0.1 origin")
    return urllib.parse.urlunsplit(("http", url.netloc, "", "", ""))


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, request, fp, code, message, headers, target):
        raise AssertionError("Unexpected redirect; check the configured loopback origin.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fulfildesk", default="http://127.0.0.1:5090")
    parser.add_argument("--nexacart", default="http://127.0.0.1:8080")
    parser.add_argument("--emplyo", default="http://127.0.0.1:5076")
    parser.add_argument("--timeout", type=int, default=15)
    args = parser.parse_args()
    fulfildesk = local_origin(args.fulfildesk, "--fulfildesk")
    nexacart = local_origin(args.nexacart, "--nexacart")
    emplyo = local_origin(args.emplyo, "--emplyo")

    # Do not inherit a workstation proxy or cookie jar. These services are loopback-only.
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    checks = []

    def request(base, path, method="GET", headers=None, status=200):
        body = b"" if method == "POST" else None
        req = urllib.request.Request(base + path, data=body, method=method, headers=headers or {})
        try:
            response = opener.open(req, timeout=args.timeout)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            content = response.read(1024 * 1024 + 1)
            assert len(content) <= 1024 * 1024, f"{method} {path}: response exceeded the smoke-check bound"
            assert response.status == status, f"{method} {path}: expected {status}, received {response.status}"
            checks.append(f"{base}{path}: {method} {response.status}")
            return content, response.headers

    health, headers = request(fulfildesk, "/healthz")
    assert health.decode("utf-8", "replace").strip() == "FulfilDesk operational", "/healthz: unexpected readiness body"
    assert not headers.get_all("Set-Cookie"), "/healthz: readiness must not issue a session cookie"
    assert "no-store" in headers.get("Cache-Control", ""), "/healthz: missing no-store"
    assert headers.get("X-Content-Type-Options") == "nosniff" and headers.get("X-Frame-Options") == "DENY", "/healthz: missing security headers"

    board, headers = request(fulfildesk, "/")
    board_text = board.decode("utf-8", "replace")
    assert "Daily board" in board_text and 'type="password"' not in board_text, "/: not the operational daily board"
    assert "default-src 'self'" in headers.get("Content-Security-Policy", ""), "/: missing restrictive CSP"
    assert "frame-ancestors 'none'" in headers.get("Content-Security-Policy", ""), "/: missing frame-ancestors denial"
    request(fulfildesk, "/Connection")

    rejected_host, _ = request(fulfildesk, "/healthz", headers={"Host": "rebinding.invalid"}, status=400)
    assert b"Unapproved Host or scheme" in rejected_host, "bad Host was not rejected by the origin check"
    rejected_post, _ = request(fulfildesk, "/", method="POST", status=400)
    assert b"Same-origin form submission required" in rejected_post, "cross-origin form guard did not reject a bodyless POST"

    health, _ = request(nexacart, "/actuator/health")
    assert json.loads(health).get("status") == "UP", "NexaCart actuator health is not UP"
    request(emplyo, "/health/live")
    request(emplyo, "/health/ready")
    login, _ = request(emplyo, "/Account/Login")
    assert b"Sign in" in login and b"__RequestVerificationToken" in login, "Emplyo login page missing form/antiforgery"

    print(json.dumps({
        "result": "PASS",
        "origins": {"fulfildesk": fulfildesk, "nexacart": nexacart, "emplyo": emplyo},
        "checks": checks,
        "scope": "Read-only startup smoke only; no login, roster upload, order refresh, picking, packing, or CSV export. See docs/VERIFICATION_RESULTS.md for live workflow evidence."
    }, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (AssertionError, urllib.error.URLError, OSError, KeyError, ValueError) as error:
        print(f"FAIL: {error}", file=sys.stderr)
        sys.exit(1)
