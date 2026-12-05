# ZAP baseline hooks for the authenticated scan (#93): tests/e2e/scripts/zap-scan.ts runs
# `zap-baseline.py --hook=/zap/wrk/hooks.py` with this file copied next to the reports.
#
# - zap_started: every request ZAP sends gets the persona's BFF session cookie (ZAP_SESSION_COOKIE, set by the scan
#   script after a real Keycloak sign-in) and the anti-forgery header X-CSRF: 1 (ADR-018 section 1), through replacer
#   rules, so the spider and the seeded URLs reach the authenticated pages and the /api routes. The URLs the SPA
#   requested while a browser opened every screen (ZAP_SEED_FILE) are requested through ZAP, so the passive rules see
#   the API responses that no HTML link leads to. Logout and the live hub are never requested.
# - zap_pre_shutdown: writes zap-coverage.json, the status codes of the /api and /bff responses ZAP saw, so the scan
#   script can tell an authenticated scan from one that only collected 401s.
#
# The cookie value is never logged.
import json
import os
import re

_EXCLUDED = r".*/bff/(logout|hubs/).*"


def zap_started(zap, target):
    cookie = os.environ.get("ZAP_SESSION_COOKIE", "")
    if not cookie:
        raise RuntimeError("ZAP_SESSION_COOKIE is not set: the scan would not be authenticated.")

    # Replacer rules: REQ_HEADER replaces the header when present and adds it when absent.
    zap.replacer.add_rule(description="carebridge-session", enabled="true", matchtype="REQ_HEADER",
                          matchregex="false", matchstring="Cookie", replacement=cookie)
    zap.replacer.add_rule(description="carebridge-csrf", enabled="true", matchtype="REQ_HEADER",
                          matchregex="false", matchstring="X-CSRF", replacement="1")

    # Signing out would end the session for the rest of the scan; the live hub is a WebSocket.
    zap.spider.exclude_from_scan(_EXCLUDED)

    seed_file = os.environ.get("ZAP_SEED_FILE", "")
    seeded = 0
    if seed_file and os.path.exists(seed_file):
        with open(seed_file, encoding="utf-8") as seeds:
            for url in (line.strip() for line in seeds):
                if url.startswith(target) and not re.match(_EXCLUDED, url):
                    zap.core.access_url(url=url, followredirects="false")
                    seeded += 1
    print(f"[hooks] authenticated replacer rules added; {seeded} recorded URLs requested through ZAP")


def zap_pre_shutdown(zap):
    counts = {"messages": 0, "api": {}, "bff": {}}
    total = int(zap.core.number_of_messages())
    counts["messages"] = total
    start = 0
    while start < total:
        for message in zap.core.messages(start=str(start), count="500"):
            status_line = message.get("responseHeader", "").split("\r\n", 1)[0].split(" ")
            status = status_line[1] if len(status_line) > 1 else "none"
            path = re.sub(r"^https?://[^/]+", "", message.get("requestHeader", "").split(" ")[1]
                          if " " in message.get("requestHeader", "") else "")
            for prefix in ("api", "bff"):
                if path.startswith(f"/{prefix}/"):
                    counts[prefix][status] = counts[prefix].get(status, 0) + 1
        start += 500
    with open("/zap/wrk/zap-coverage.json", "w", encoding="utf-8") as output:
        json.dump(counts, output, indent=2)
    print(f"[hooks] coverage: {json.dumps(counts)}")
