"""Integration checks against a temporary database. Run after dotnet build.
Overrides: DOTNET_EXECUTABLE, TEST_PORT (default 5097).
SQL Server instead of SQLite: set TEST_SQLSERVER to a server connection string without a database
(e.g. "Server=localhost;User Id=sa;Password=...;TrustServerCertificate=True") and TEST_SQLCMD to a sqlcmd
command for the same server (e.g. "sqlcmd -S localhost -U sa -P ... -C"). A throwaway database is created and dropped.
No external messages, provider calls or persistent workspace records are created.
"""
import base64
import http.cookiejar
import http.server
import datetime
import json
import re
import os
from pathlib import Path
import shlex
import shutil
import socket
import sqlite3
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parent.parent
DOTNET = os.environ.get("DOTNET_EXECUTABLE", shutil.which("dotnet") or "/workspace/.dotnet/dotnet")
PORT = int(os.environ.get("TEST_PORT", "5097"))
BASE = f"http://127.0.0.1:{PORT}"
PASSWORD = "test-only-password-5289!"
SQLSERVER = os.environ.get("TEST_SQLSERVER", "")
SQLCMD = shlex.split(os.environ.get("TEST_SQLCMD", ""))
DATABASE = f"zapim_smoke_{os.getpid()}"
checks = 0


def check(value, label):
    global checks
    assert value, label
    checks += 1
    print("PASS", label, flush=True)


class Client:
    def __init__(self):
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        self.token = ""

    def call(self, path, method="GET", data=None, expected=200, csrf=True):
        headers = {"Content-Type": "application/json"}
        if csrf:
            headers["X-CSRF-TOKEN"] = self.token
        body = json.dumps(data).encode() if data is not None else (b"" if method != "GET" else None)
        req = urllib.request.Request(BASE + path, body, headers, method=method)
        try:
            response = self.opener.open(req, timeout=10)
        except urllib.error.HTTPError as e:
            response = e
        raw = response.read()
        assert response.code == expected, f"{method} {path}: expected {expected}, got {response.code}: {raw[:500]}"
        return json.loads(raw) if raw else {}

    def upload(self, path, filename, data, content_type, expected=200):
        boundary = "zapim-test-boundary"
        body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{filename}\"\r\nContent-Type: {content_type}\r\n\r\n").encode() + data + f"\r\n--{boundary}--\r\n".encode()
        req = urllib.request.Request(BASE + path, body, {"Content-Type": f"multipart/form-data; boundary={boundary}", "X-CSRF-TOKEN": self.token}, method="POST")
        try:
            response = self.opener.open(req, timeout=10)
        except urllib.error.HTTPError as e:
            response = e
        raw = response.read()
        assert response.code == expected, f"upload {path}: expected {expected}, got {response.code}: {raw[:300]}"
        return json.loads(raw) if raw else {}

    def raw(self, path):
        return self.opener.open(urllib.request.Request(BASE + path), timeout=10).read()

    def session(self):
        s = self.call("/api/session")
        self.token = s["csrfToken"]
        return s

    def login(self, email):
        self.session()
        self.call("/api/login", "POST", {"email": email, "password": PASSWORD})
        return self.session()


def sql(tmp, query, database=DATABASE):
    """Run a query directly against the app database and return the first value, if any."""
    if SQLSERVER:
        out = subprocess.run(SQLCMD + ["-d", database, "-b", "-y", "0", "-Q", "SET NOCOUNT ON; " + query], capture_output=True, text=True, check=True).stdout.strip()
        return out.splitlines()[0].strip() if out else ""
    with sqlite3.connect(Path(tmp) / "marketing.db") as db:
        rows = db.execute(query).fetchall()
    return rows[0][0] if rows else ""


def minutes_ago(n):
    return f"DATEADD(minute, -{n}, SYSUTCDATETIME())" if SQLSERVER else f"datetime('now', '-{n} minutes')"


def brand(name):
    return {"name": name, "website": "https://example.com", "color": "#087f76", "tone": "Helpful", "audience": "Teams", "description": "A test brand"}


WEBSITE_KEY = "test-website-key-0123456789abcdefghij"
# A 64×64 JPEG standing in for OpenAI's generated artwork.
TINY_JPEG = "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCABAAEADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD4ahhq7DDRDDV6GHpxX7dOZ71GiEMPTirsMNEMNXYYa4JzPapUghhq7FFRFFV6GGuCcz2qNEIYauww0Qw1ehhrgnM9qjRPL4YenFXYYaIYauww1705nxdKkEMNXYoqIoqvQw1wTme1RohDDV2GGiGGr0MNcE5ntUaIQw1dhhohhq9DDivPnM9qjRPLoYauxRURRVehhr35zPi6NEIYauww0Qw1ehhrgnM9qjRCGGrsMNEMNXoYcV585ntUaIQw4q7DDRDDV2GGuCcz2qVI8vhhq7DDRDDV6GGvfnM+Lo0Qhhq7DDRDDV6GHFefOZ7VGiEMOKuww0Qw1dhhrgnM9qlSCGGr0MNEMNXYYenFcE5ntUaJ/9k="


def jpeg_size(data):
    """Width and height from a JPEG's frame header."""
    i = 2
    while i < len(data):
        marker, length = data[i + 1], int.from_bytes(data[i + 2:i + 4], "big")
        if marker in (0xC0, 0xC1, 0xC2):
            return int.from_bytes(data[i + 7:i + 9], "big"), int.from_bytes(data[i + 5:i + 7], "big")
        i += 2 + length
    return None


class FakeMetricool(http.server.BaseHTTPRequestHandler):
    """Stands in for app.metricool.com: one brand (4242) with LinkedIn and Facebook connected. Records every request."""
    requests = []
    autopilot_topics = []
    edits = []
    style_images = 0
    next_id = 99
    networks = {}
    failed_once = False

    def handle_one(self):
        if self.headers.get("Transfer-Encoding") == "chunked":
            body = b""
            while size := int(self.rfile.readline().strip(), 16):
                body += self.rfile.read(size)
                self.rfile.readline()
            self.rfile.readline()
        else:
            body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        try:
            parsed = json.loads(body) if body else None
        except ValueError:
            parsed = body  # multipart or form data, kept as bytes
        FakeMetricool.requests.append({"method": self.command, "path": self.path, "auth": self.headers.get("X-Mc-Auth"), "body": parsed, "type": self.headers.get("Content-Type", "")})
        if self.path.startswith("/api/studio/"):  # a brand's website (the Laravel site's Studio API)
            if self.headers.get("Authorization") != "Bearer " + WEBSITE_KEY:
                return self.reply(401, {"error": "Invalid Studio API key."})
            if self.path == "/api/studio/ping":
                return self.reply(200, {"site": "Test website", "url": "https://example.com"})
            if self.path.startswith("/api/studio/blogs?") and self.command == "GET":
                return self.reply(200, {"items": [{"id": 7, "title": "From test", "live": False}], "page": 1, "pages": 1, "total": 1})
            if self.path == "/api/studio/blogs" and self.command == "POST":
                field = lambda name: re.search(rb'name="?' + name + rb'"?[^\r\n]*\r\n(?:[^\r\n]+\r\n)*\r\n([^\r\n]*)', body)
                live = (m := field(b"live")) is not None and m.group(1) == b"1"
                if live and field(b"image") is None:
                    return self.reply(422, {"error": "Add a cover image before publishing."})
                return self.reply(201, {"id": 7, "title": "From test", "live": live})
            if self.path == "/api/studio/blogs/7":
                return self.reply(200, {"deleted": True} if self.command == "DELETE" else {"id": 7, "title": "From test", "live": False})
            if self.path == "/api/studio/blogs/7/status" and self.command == "POST":
                return self.reply(200, {"id": 7, "title": "From test", "live": body == b"live=1"})
            if self.path == "/api/studio/blogs/99":
                return self.reply(404, {"error": "This blog no longer exists on the website."})
            if self.path.startswith("/api/studio/news?") and self.command == "GET":
                return self.reply(200, {"items": [{"id": 4, "title": "In the news", "live": True}], "page": 1, "pages": 1, "total": 1})
            if self.path == "/api/studio/news/preview" and self.command == "POST":
                url = urllib.parse.parse_qs(body.decode())["url"][0]
                return self.reply(200, {"title": "Story", "source": "Example Times", "description": "About Zapim.", "image": "", "duplicate": url.endswith("/old")})
            if self.path == "/api/studio/news" and self.command == "POST":
                if re.search(rb'name="?source"?[^\r\n]*\r\n(?:[^\r\n]+\r\n)*\r\n\r\n', body):
                    return self.reply(422, {"error": "Add the name of the publication."})
                return self.reply(201, {"id": 4, "title": "In the news", "live": True})
            if self.path == "/api/studio/news/4":
                return self.reply(200, {"deleted": True} if self.command == "DELETE" else {"id": 4, "title": "In the news", "live": True})
            if self.path == "/api/studio/news/4/status" and self.command == "POST":
                return self.reply(200, {"id": 4, "title": "In the news", "live": body == b"live=1"})
            if self.path == "/api/studio/team" and self.command == "GET":
                return self.reply(200, {"items": [{"id": 3, "name": "Riya", "live": True}]})
            if self.path == "/api/studio/team" and self.command == "POST":
                if b'name="image"' not in body and b"name=image" not in body:
                    return self.reply(422, {"error": "Add a photo. The About us page shows one for everyone."})
                return self.reply(201, {"id": 3, "name": "Riya", "live": True})
            if self.path == "/api/studio/team/3/status" and self.command == "POST":
                return self.reply(200, {"id": 3, "name": "Riya", "live": body == b"live=1"})
            if self.path == "/api/studio/team/3" and self.command == "DELETE":
                return self.reply(200, {"deleted": True})
            if self.path.startswith("/api/studio/enquiries?") and self.command == "GET":
                return self.reply(200, {"items": [{"form": "demo", "id": 9, "name": "Asha"}], "page": 1, "pages": 1, "total": 1, "forms": []})
            if self.path.startswith("/api/studio/enquiries/export?"):
                return self.reply(200, {"items": [{"date": "2026-11-26 10:00:49", "formLabel": "Request a demo", "name": "Asha \"A\" Rao", "email": "asha@example.com", "phone": "+919800000001", "message": "=HYPERLINK(\"http://x\")"}]})
            if self.path == "/api/studio/enquiries/demo/9" and self.command == "DELETE":
                return self.reply(200, {"deleted": True})
            if self.path == "/api/studio/seo" and self.command == "GET":
                return self.reply(200, {"pages": [{"pageId": "sms", "label": "SMS", "custom": False, "fallback": "generic"}], "other": []})
            if self.path == "/api/studio/seo/sms" and self.command == "POST":
                return self.reply(200, {"pageId": "sms", "label": "SMS", "custom": True, "meta_title": urllib.parse.parse_qs(body.decode())["meta_title"][0]})
            if self.path == "/api/studio/seo/sms" and self.command == "DELETE":
                return self.reply(200, {"deleted": True})
            if self.path == "/api/studio/dashboard":
                return self.reply(200, {"site": {"name": "Test website", "url": "https://example.com"}, "blogs": {"available": True, "total": 3, "live": 2, "latest": []}})
            return self.reply(404, {})
        if self.path.startswith("/models/"):
            if self.headers.get("Authorization") != "Bearer test-openai-key-0123456789":
                return self.reply(401, {})
            return self.reply(200 if self.path in ("/models/gpt-4.1-mini", "/models/gpt-image-2.6-flare") else 404, {})
        if self.path == "/responses" and self.command == "POST":
            if self.headers.get("Authorization") != "Bearer test-openai-key-0123456789":
                return self.reply(401, {})
            request = FakeMetricool.requests[-1]["body"]
            if request["text"]["format"]["name"] == "design_style":
                FakeMetricool.style_images = sum(1 for c in request["input"][0]["content"] if c["type"] == "input_image")
                result = {"style": "Navy background with glossy 3D shapes; headline bottom-left in bold white.", "avoid": "No red."}
                return self.reply(200, {"output": [{"type": "message", "content": [{"type": "output_text", "text": json.dumps(result)}]}]})
            data = json.loads(request["input"])
            if request["text"]["format"]["name"] == "content_plan" and "dates" in data:
                wrong = {"date": "2000-01-01", "platform": "Instagram", "time": "11:15", "pillar": "Picked", "title": "Dated post", "caption": "On the day.", "creativeHeadline": "Today", "kicker": "today", "layout": "editorial", "slides": [], "imagePrompt": "", "rationale": "Because."}
                result = {"summary": "One per date.", "posts": [wrong for _ in data["dates"]]}
            elif request["text"]["format"]["name"] == "content_plan":
                start = datetime.date.fromisoformat(data["startDate"])
                post = {"time": "09:30", "pillar": "Channel explainers", "title": "What is RCS?", "caption": "RCS explained.", "creativeHeadline": "Texts that act like apps", "kicker": "rcs explained", "layout": "editorial", "slides": [], "imagePrompt": "", "rationale": "Mid-week reach."}
                slides = [{"headline": f"Slide {n}", "body": "Body"} for n in range(1, 4)]
                result = {"summary": "Two explainers.", "posts": [
                    dict(post, date=str(start), platform="LinkedIn", layout="carousel", slides=slides),
                    dict(post, date=str(start + datetime.timedelta(days=2)), platform="LinkedIn", layout="sculpture", time="7pm"),
                    dict(post, date=str(start + datetime.timedelta(days=1)), platform="Instagram"),
                    dict(post, date=str(start + datetime.timedelta(days=30)), platform="LinkedIn")]}
            elif request["text"]["format"]["name"] == "carousel":
                result = {"title": "Five steps", "caption": "Swipe through.", "slides": [{"headline": f"Step {n}", "body": "Do this."} for n in range(1, 6)]}
            elif request["text"]["format"]["name"] == "autopilot_post":
                FakeMetricool.autopilot_topics.append(data["topic"])
                result = {"title": f"About {data['topic']}", "caption": "Calls that sound human. See https://example.com/voice\n\n#VoiceAI #Zapim #CX #AI #Calls", "creativeHeadline": "Calls that sound human", "kicker": "voice ai", "artDirection": "A glowing sound wave over a city."}
            elif request["text"]["format"]["name"] == "seo_article":
                result = {"title": "AI voice agents for collections", "metaDescription": "How AI voice agents help lenders collect on time.", "slug": "AI Voice Agents: Collections!", "primaryKeyword": "ai voice agent",
                          "secondaryKeywords": ["collections", "nbfc"], "body": "## Why it matters\n\n" + "Lenders call borrowers every day. " * 40, "faq": [{"question": "Is it multilingual?", "answer": "Yes."}]}
            else:
                result = {"title": "Picked by AI", "caption": "A caption.", "creativeHeadline": "One platform", "kicker": "every channel", "layout": "none", "imagePrompt": "An office.", "time": "18:00", "rationale": "Evening reach."}
            return self.reply(200, {"output": [{"type": "message", "content": [{"type": "output_text", "text": json.dumps(result)}]}]})
        if self.path == "/images/edits" and self.command == "POST":
            if self.headers.get("Authorization") != "Bearer test-openai-key-0123456789":
                return self.reply(401, {})
            body = FakeMetricool.requests[-1]["body"]
            FakeMetricool.edits.append({"images": len(body["images"]), "prompt": body["prompt"], "dataUrls": all(i["image_url"].startswith("data:image/jpeg;base64,") for i in body["images"])})
            return self.reply(200, {"data": [{"b64_json": TINY_JPEG}]})
        if self.path == "/images/generations" and self.command == "POST":
            if self.headers.get("Authorization") != "Bearer test-openai-key-0123456789":
                return self.reply(401, {})
            return self.reply(200, {"data": [{"b64_json": TINY_JPEG}]})
        if self.headers.get("X-Mc-Auth") != "test-metricool-token":
            return self.reply(401, {})
        if self.path.startswith("/admin/simpleProfiles?"):
            return self.reply(200, [{"id": 4242, "label": "Zapim in Metricool", "linkedinCompany": "zapim", "facebookPageId": "123", "instagram": None}])
        if self.path.startswith("/v2/scheduler/posts?") and self.command == "POST":
            network = parsed["providers"][0]["network"]
            # A post whose text contains FAIL-ONCE is rejected once on Facebook, to exercise retrying one network.
            if "FAIL-ONCE" in parsed["text"] and network == "facebook" and not FakeMetricool.failed_once:
                FakeMetricool.failed_once = True
                return self.reply(500, {})
            FakeMetricool.next_id += 1
            FakeMetricool.networks[FakeMetricool.next_id] = network
            return self.reply(200, {"data": {"id": FakeMetricool.next_id}})
        if (m := re.match(r"/v2/scheduler/posts/(\d+)\?", self.path)) and self.command == "GET":
            pid = int(m.group(1))
            return self.reply(200, {"data": {"id": pid, "providers": [{"network": FakeMetricool.networks.get(pid, "linkedin"), "status": "PUBLISHED", "publicUrl": f"https://www.linkedin.com/feed/update/urn:li:activity:{pid}"}]}})
        if self.path.startswith("/v2/analytics/brand-summary/posts?"):
            return self.reply(200, {"data": [{"id": "1", "network": "linkedin", "text": "Read our guide", "link": "https://www.linkedin.com/feed/update/urn:li:activity:100", "picture": "https://example.com/p.jpg",
                                              "publicationDate": {"dateTime": "2026-11-20T10:00:00", "timezone": "UTC"}, "type": "image", "metrics": {"impressions": 1200, "likes": 31, "comments": 4}}]})
        if self.path.startswith("/v2/analytics/timelines?"):
            metric = urllib.parse.parse_qs(urllib.parse.urlparse(self.path).query)["metric"][0]
            return self.reply(200, {"data": [{"metric": metric, "values": [{"dateTime": "2026-11-01T00:00:00", "value": 100}, {"dateTime": "2026-11-02T00:00:00", "value": 105}], "aggregate": {"aggregation": "SUM", "value": 205}}]})
        if self.path.startswith("/v2/scheduler/besttimes/"):
            return self.reply(200, {"data": [{"dayOfWeek": 1, "bestTimesByHour": [{"hourOfDay": 10, "value": 80}, {"hourOfDay": 17, "value": 60}]}]})
        self.reply(404, {})

    do_GET = do_POST = do_DELETE = handle_one

    def reply(self, code, data):
        raw = json.dumps(data).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def log_message(self, *args):
        pass


def main():
    global checks
    with tempfile.TemporaryDirectory(prefix="zapim-tests-", ignore_cleanup_errors=True) as tmp:
        metricool = http.server.ThreadingHTTPServer(("127.0.0.1", 0), FakeMetricool)
        threading.Thread(target=metricool.serve_forever, daemon=True).start()
        env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development", ASPNETCORE_URLS=BASE, StoragePath=tmp, Publishing__Enabled="false", AI__ApiKey="", Bootstrap__Email="", Bootstrap__Password="", Logging__LogLevel__Default="Warning",
                   Metricool__BaseUrl=f"http://127.0.0.1:{metricool.server_port}", AI__BaseUrl=f"http://127.0.0.1:{metricool.server_port}", Metricool__UserToken="test-metricool-token", Metricool__UserId="777",
                   Autopilot__IntervalSeconds="1", Autopilot__LiveCheckSeconds="2", AI__RequestsPerMinute="100")
        if SQLSERVER:
            assert SQLCMD, "TEST_SQLCMD is required with TEST_SQLSERVER"
            env["ConnectionStrings__SqlServer"] = f"{SQLSERVER.rstrip(';')};Database={DATABASE}"
        log = open(Path(tmp) / "server.log", "w+")
        dll = ROOT / "bin/Debug/net10.0/Zapim.Marketing.dll"
        assert dll.exists(), "Run dotnet build first"

        def start():
            p = subprocess.Popen([DOTNET, str(dll)], cwd=ROOT, env=env, stdout=log, stderr=log)
            for _ in range(80):
                if p.poll() is not None:
                    log.seek(0)
                    raise AssertionError(log.read())
                try:
                    Client().call("/health")
                    return p
                except (urllib.error.URLError, ConnectionError):
                    time.sleep(.15)
            p.terminate()
            raise AssertionError("Server startup timed out")

        process = start()
        try:
            admin = Client()
            s = admin.session()
            check(s["setupRequired"] and s["setupAllowed"], "Fresh development setup is available")
            admin.call("/api/posts", expected=401)
            check(True, "Anonymous API access is denied")
            admin.call("/api/setup", "POST", {"email": "admin@example.com", "password": PASSWORD}, csrf=False, expected=400)
            check(True, "CSRF is required for mutations")
            admin.call("/api/setup", "POST", {"email": "admin@example.com", "password": PASSWORD})
            admin.call("/api/setup", "POST", {"email": "second@example.com", "password": PASSWORD}, expected=409)
            check(True, "First-admin setup cannot be reused")
            s = admin.login("admin@example.com")
            check(s["user"]["role"] == "Admin" and "passwordHash" not in s["user"], "Authenticated session never returns password hash")
            a = admin.call("/api/brands", "POST", brand("Brand A"))
            b = admin.call("/api/brands", "POST", brand("Brand B"))
            for role in ["Editor", "Approver"]:
                admin.call("/api/team", "POST", {"name": role, "email": f"{role.lower()}@example.com", "password": PASSWORD, "role": role, "brandIds": [a["id"]]})
            editor = Client()
            editor.login("editor@example.com")
            check([x["id"] for x in editor.call("/api/brands")] == [a["id"]], "Editor can only list assigned brands")
            editor.call(f'/api/brands/{b["id"]}/assets', expected=404)
            editor.call("/api/brands", "POST", brand("Unauthorized"), expected=403)
            check(True, "Cross-brand assets and admin-only actions are denied")
            payload = {"title": "A real draft", "platform": "LinkedIn", "caption": "A caption to review", "assetId": ""}
            editor.call(f'/api/brands/{b["id"]}/posts', "POST", payload, expected=404)
            post = editor.call(f'/api/brands/{a["id"]}/posts', "POST", payload)
            check(post["status"] == "Draft", "New posts start as drafts")
            pth = f'/api/posts/{post["id"]}'
            editor.call(pth + "/transition", "POST", {"action": "approve", "version": post["version"]}, expected=403)
            check(True, "Editor cannot approve")
            post = editor.call(pth + "/transition", "POST", {"action": "review", "version": post["version"]})
            reviewer = Client()
            reviewer.login("approver@example.com")
            post = reviewer.call(pth + "/transition", "POST", {"action": "approve", "version": post["version"]})
            check(post["status"] == "Approved" and post["approvedBy"], "Assigned approver can approve a reviewed post")
            reviewer.call(pth + "/transition", "POST", {"action": "publish", "version": post["version"]}, expected=400)
            check(True, "Disabled publishing never reports success")
            editor.call(pth, "PUT", dict(payload, version=1), expected=409)
            check(True, "Stale post update is rejected")
            post = editor.call(pth, "PUT", dict(payload, caption="Revised copy", version=post["version"]))
            check(post["status"] == "Draft" and post["approvedBy"] is None, "Editing invalidates approval")
            generated = editor.call(f'/api/brands/{a["id"]}/generate', "POST", {"brief": "Explain helpful customer follow-up", "platform": "Instagram"})
            check(generated["source"] == "Starter template", "Unconfigured AI is clearly labelled as a template")
            private = admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Private B"))
            editor.call(f'/api/posts/{private["id"]}/transition', "POST", {"action": "review", "version": private["version"]}, expected=404)
            check(all(p["brandId"] == a["id"] for p in editor.call("/api/posts")), "Post listing and direct mutation respect brand isolation")
            archived = admin.call(f'/api/posts/{private["id"]}/transition', "POST", {"action": "archive", "version": private["version"]})
            restored = admin.call(f'/api/posts/{private["id"]}/transition', "POST", {"action": "draft", "version": archived["version"]})
            check(archived["status"] == "Archived" and restored["status"] == "Draft", "An archived post can be restored to draft")
            account = admin.call(f'/api/brands/{a["id"]}/accounts', "POST", {"platform": "Facebook", "name": "Test only", "externalId": "123456789", "token": "test-token-never-used-externally", "expiresAt": "2035-01-01T00:00:00Z"})
            check("protectedToken" not in account and "token" not in account, "Account responses never expose tokens")
            check(all("protectedToken" not in x for x in editor.call(f'/api/brands/{a["id"]}/accounts')), "Account listing redacts secrets")
            protected = sql(tmp, "SELECT ProtectedToken FROM Accounts")
            check("test-token" not in protected and len(protected) > 40, "Social tokens are encrypted at rest")
            check(len(editor.call("/api/audit")) >= 4, "Review history is recorded")
            check(s["metricoolConfigured"], "Session reports Metricool configuration")
            check(admin.call("/api/settings/metricool")["source"] == "server", "Metricool settings fall back to server configuration")
            editor.call("/api/settings/metricool", expected=403)
            editor.call("/api/settings/metricool", "PUT", {"userId": "777", "token": "test-metricool-token"}, expected=403)
            admin.call("/api/settings/metricool", "PUT", {"userId": "abc", "token": "test-metricool-token"}, expected=400)
            check(True, "Only admins can read or change Metricool settings, and the user ID is validated")
            saved = admin.call("/api/settings/metricool", "PUT", {"userId": "777", "token": "test-metricool-token"})
            check(saved["source"] == "app" and "token" not in json.dumps(saved).lower().replace('"token"', ''), "Metricool settings saved from the app never return the token")
            stored = (Path(tmp) / "metricool.json").read_text()
            check("test-metricool-token" not in stored and "777" in stored, "The Metricool token is encrypted at rest")
            check(admin.call("/api/settings/metricool", "PUT", {"userId": "777", "token": ""})["configured"], "A blank token keeps the saved token")
            check(not admin.call("/api/settings/openai")["configured"], "OpenAI starts unconfigured")
            editor.call("/api/settings/openai", "PUT", {"apiKey": "test-openai-key-0123456789"}, expected=403)
            admin.call("/api/settings/openai", "PUT", {"apiKey": "wrong-openai-key-0123456789"}, expected=400)
            admin.call("/api/settings/openai", "PUT", {"apiKey": "test-openai-key-0123456789", "textModel": "no-such-model"}, expected=400)
            check(not admin.call("/api/settings/openai")["configured"], "A rejected key or unavailable model is never saved")
            ai = admin.call("/api/settings/openai", "PUT", {"apiKey": "test-openai-key-0123456789"})
            check(ai["configured"] and ai["textModel"] == "gpt-4.1-mini" and "test-openai-key" not in json.dumps(ai), "A checked OpenAI key is saved and never returned")
            check("test-openai-key" not in (Path(tmp) / "openai.json").read_text() and admin.session()["aiEnabled"], "The OpenAI key is encrypted at rest and enables AI")
            plan_start = str(datetime.date.today() + datetime.timedelta(days=1))
            plan_input = {"startDate": plan_start, "weeks": 1, "postsPerWeek": 2, "platforms": ["LinkedIn"], "goal": "", "timeZone": "Asia/Kolkata"}
            admin.call(f'/api/brands/{a["id"]}/plan', "POST", dict(plan_input, weeks=5), expected=400)
            admin.call(f'/api/brands/{a["id"]}/plan', "POST", dict(plan_input, platforms=[]), expected=400)
            editor.call(f'/api/brands/{b["id"]}/plan', "POST", plan_input, expected=404)
            check(True, "Plans are validated and limited to the user's brands")
            plan = editor.call(f'/api/brands/{a["id"]}/plan', "POST", plan_input)
            check([x["date"] for x in plan["posts"]] == [plan_start, str(datetime.date.fromisoformat(plan_start) + datetime.timedelta(days=2))] and all(x["platform"] == "LinkedIn" for x in plan["posts"]), "Plans keep only posts on the chosen channels and dates")
            check(plan["posts"][1]["layout"] == "editorial" and plan["posts"][1]["time"] == "10:00" and plan["posts"][0]["kicker"] == "RCS EXPLAINED", "Invalid AI layouts and times fall back to safe defaults")
            sent = [r["body"] for r in FakeMetricool.requests if r["path"] == "/responses"][-1]
            check("CPaaS" in sent["input"] or "Brand A" in sent["input"], "The plan request carries the brand context")
            picked = editor.call(f'/api/brands/{a["id"]}/generate', "POST", {"brief": "", "platform": "Instagram"})
            check(picked["title"] == "Picked by AI" and picked["layout"] == "editorial" and picked["time"] == "18:00", "AI can pick the topic, and never chooses text-only for Instagram")
            check(plan["posts"][0]["layout"] == "carousel" and len(plan["posts"][0]["slides"]) == 3, "Plans can propose LinkedIn carousels with their slides")
            day1 = str(datetime.date.today() + datetime.timedelta(days=5)); day2 = str(datetime.date.today() + datetime.timedelta(days=9))
            dated_input = dict(plan_input, dates=[{"date": day1, "platform": "LinkedIn", "note": "Webinar launch"}, {"date": day2, "platform": "Google", "note": ""}])
            admin.call(f'/api/brands/{a["id"]}/plan', "POST", dict(plan_input, dates=[{"date": "2020-01-01", "platform": "LinkedIn", "note": ""}]), expected=400)
            editor.call(f'/api/brands/{a["id"]}/plan', "POST", dict(plan_input, dates=[{"date": day1, "platform": "Myspace", "note": ""}]), expected=400)
            check(True, "Specific dates must be current and on a known channel")
            dated = editor.call(f'/api/brands/{a["id"]}/plan', "POST", dated_input)
            check([(x["date"], x["platform"], x["pillar"]) for x in dated["posts"]] == [(day1, "LinkedIn", "Webinar launch"), (day2, "Google", "Picked")] and dated["posts"][0]["time"] == "11:15", "A plan on specific dates keeps each chosen date and channel, with the AI's time")
            reviewer.session()
            repurpose = {"startDate": plan_start, "platforms": ["LinkedIn"], "posts": 2}
            reviewer.call(f'/api/brands/{a["id"]}/repurpose', "POST", dict(repurpose, url="http://example.com/blog"), expected=400)
            reviewer.call(f'/api/brands/{a["id"]}/repurpose', "POST", dict(repurpose, url="https://other.org/blog"), expected=400)
            reviewer.call(f'/api/brands/{a["id"]}/repurpose', "POST", dict(repurpose, url="https://example.com:8443/blog"), expected=400)
            reviewer.call(f'/api/brands/{a["id"]}/repurpose', "POST", dict(repurpose, text="Too short."), expected=400)
            check(True, "Repurposing only reads https pages on the brand's own site, and needs real source text")
            series = reviewer.call(f'/api/brands/{a["id"]}/repurpose', "POST", dict(repurpose, text="Lenders call borrowers every day. " * 20, title="Collections"))
            check(len(series["posts"]) == 2 and all(x["platform"] == "LinkedIn" for x in series["posts"]), "An article becomes dated posts on the chosen channels")
            carousel = reviewer.call(f'/api/brands/{a["id"]}/carousel', "POST", {"brief": "Collections", "slides": 5})
            check(len(carousel["slides"]) == 5 and carousel["title"] == "Five steps", "AI writes carousel slides")
            article = reviewer.call(f'/api/brands/{a["id"]}/article', "POST", {"topic": "Collections", "keyword": "", "words": 1200})
            check(article["slug"] == "ai-voice-agents-collections" and article["words"] > 100 and article["faq"][0]["question"], "AI writes SEO articles with a clean slug and FAQ")
            check(not admin.call("/api/settings/openai", "DELETE")["configured"] and not admin.session()["aiEnabled"], "Removing the OpenAI key disables AI")
            admin.call(f'/api/brands/{a["id"]}/plan', "POST", plan_input, expected=400)
            check(True, "Planning without an OpenAI key is refused clearly")
            soon = (datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(days=3)).strftime("%Y-%m-%dT%H:%M:%SZ")
            planned = editor.call(f'/api/brands/{a["id"]}/posts', "POST", dict(payload, title="Planned", suggestedAt=soon))
            check(planned["status"] == "Draft" and planned["scheduledAt"].startswith(soon[:16]), "A draft keeps its suggested publish time without being scheduled")
            planned = editor.call(f'/api/posts/{planned["id"]}', "PUT", dict(payload, title="Planned", version=planned["version"]))
            check(planned["scheduledAt"] is None, "Saving without a suggested time clears it")
            editor.call(f'/api/brands/{a["id"]}/posts', "POST", dict(payload, suggestedAt="2099-01-01T00:00:00Z"), expected=400)
            check(True, "Suggested times are bounded")
            zapim = next(x for x in admin.call("/api/brands") if x["name"] == "Zapim")
            check("CPaaS" in zapim["description"] and zapim["color"] == "#0038C9" and len(zapim["description"]) <= 3000 and len(zapim["tone"]) <= 1000 and len(zapim["audience"]) <= 1000, "New workspaces start with the full Zapim context, within the brand form's limits")
            admin.call(f'/api/brands/{zapim["id"]}', "PUT", {k: zapim[k] for k in ("name", "website", "color", "tone", "audience", "description", "logoAssetId")})
            check(True, "The Zapim context can be saved again from the brand form")
            presets = {x["name"]: x for x in admin.call("/api/brands")}
            check(all(n in presets and len(presets[n]["description"]) <= 3000 and len(presets[n]["tone"]) <= 1000 and len(presets[n]["audience"]) <= 1000 for n in ("Vesper Telecom", "Welco Infotech")), "Vesper Telecom and Welco Infotech are added, within the brand form's limits")
            vesper = presets["Vesper Telecom"]
            admin.call(f'/api/brands/{vesper["id"]}', "PUT", dict({k: vesper[k] for k in ("website", "color", "tone", "audience", "description", "logoAssetId")}, name="Vesper"))
            check(True, "A preset brand can be renamed and saved from the brand form")
            editor.call(f'/api/brands/{a["id"]}/metricool', "PUT", {"blogId": "4242"}, expected=403)
            admin.call(f'/api/brands/{b["id"]}/metricool', "PUT", {"blogId": "not-a-number"}, expected=400)
            admin.call(f'/api/brands/{b["id"]}/metricool', "PUT", {"blogId": "5555"}, expected=400)
            check(True, "Only admins can map a brand, and only to a Metricool brand that exists")
            mapped = admin.call(f'/api/brands/{b["id"]}/metricool', "PUT", {"blogId": "4242"})
            check(mapped["account"]["name"] == "Zapim in Metricool" and mapped["networks"] == ["LinkedIn", "Facebook"], "Mapping reads the Metricool brand and its connected networks")
            check(admin.call(f'/api/brands/{a["id"]}/metricool')["account"] is None, "Metricool mapping is per brand")
            check(all(r["auth"] == "test-metricool-token" and "blogId=4242" in r["path"] and "userId=777" in r["path"] for r in FakeMetricool.requests if "4242" in r["path"]), "Metricool calls carry the token header, userId and blogId")

            # Posts for several networks at once.
            multi = admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Everywhere", platform="Facebook,LinkedIn"))
            check(multi["platform"] == "LinkedIn,Facebook" and multi["networks"] == ["LinkedIn", "Facebook"], "A post can go to several networks, kept in a standard order")
            admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, platform="LinkedIn,LinkedIn"), expected=400)
            admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, platform="LinkedIn,Myspace"), expected=400)
            admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, platform="LinkedIn,Instagram", caption="x" * 2201), expected=400)
            check(admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Long with Google", platform="LinkedIn,Google", caption="x" * 2000))["platform"] == "LinkedIn,Google", "Captions fit every chosen network; Google gets a shortened copy when sent with others")
            reviewer.call(f'/api/posts/{post["id"]}/transition', "POST", {"action": "publish", "version": next(x for x in reviewer.call("/api/posts") if x["id"] == post["id"])["version"]}, expected=403)
            check(True, "Only administrators can post a draft immediately")

            # Autopilot: settings, a run that fills the posting slots with premium creatives, approval and regeneration.
            admin.call("/api/settings/openai", "PUT", {"apiKey": "test-openai-key-0123456789"})
            status = admin.call("/api/autopilot")
            check(not status["saved"] and status["config"]["paused"] and status["config"]["times"] == ["10:00", "17:00"] and status["config"]["networkMode"] == "all", "Autopilot starts paused with the agreed defaults")
            editor.call("/api/autopilot", expected=403)
            reviewer.call("/api/autopilot", "PUT", status["config"], expected=403)
            check(True, "Only administrators change Autopilot; approvers can see it")
            config = dict(status["config"], brandIds=[b["id"]], days=["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], aheadDays=2, timeZone="UTC", themes=["Voice AI agents", "RCS messaging", "WhatsApp Business API"], noRepeatDays=7)
            admin.call("/api/autopilot", "PUT", dict(config, times=["25:00"]), expected=400)
            admin.call("/api/autopilot", "PUT", dict(config, brandIds=[99999]), expected=400)
            admin.call("/api/autopilot", "PUT", dict(config, timeZone="Mars/Olympus"), expected=400)
            check(True, "Autopilot settings are validated")
            saved_ap = admin.call("/api/autopilot", "PUT", config)
            check(saved_ap["saved"] and saved_ap["config"]["brandIds"] == [b["id"]] and saved_ap["config"]["paused"], "Autopilot settings are saved")
            editor.call("/api/autopilot/run", "POST", {"brandId": b["id"]}, expected=403)
            admin.call("/api/autopilot/run", "POST", {"brandId": b["id"]})
            for _ in range(120):
                auto = [p for p in admin.call("/api/posts") if p["brandId"] == b["id"] and p["autopilot"]]
                if auto and not admin.call("/api/autopilot")["running"]:
                    break
                time.sleep(.5)
            now = datetime.datetime.now(datetime.timezone.utc)
            slots = sorted(p["scheduledAt"] for p in auto)
            assert auto, "Autopilot created nothing: " + admin.call("/api/autopilot")["message"]
            check(len(auto) >= 2 and all(p["status"] == "InReview" and p["platform"] == "LinkedIn,Facebook" and p["assetId"] for p in auto), "Autopilot writes posts for every connected network, with a creative, waiting for approval")
            check(len(set(slots)) == len(slots) and all(s[11:16] in ("10:00", "17:00") for s in slots), "Each Autopilot post takes its own posting slot")
            check(not any(p["autopilot"] for p in admin.call("/api/posts") if p["brandId"] != b["id"]), "Starter drafts and people's posts are never mistaken for Autopilot posts")
            check(all(now + datetime.timedelta(minutes=59) < datetime.datetime.fromisoformat(s.rstrip("Z") + "+00:00") < now + datetime.timedelta(days=2, minutes=1) for s in slots), "Autopilot fills only the days it is set to keep ready")
            image = admin.raw(f'/api/assets/{auto[0]["assetId"]}')
            check(image[:3] == b"\xff\xd8\xff" and jpeg_size(image) == (1080, 1080), "Premium creatives are composed on the server as 1080×1080 JPEGs")
            check(len(set(FakeMetricool.autopilot_topics[:3])) == min(3, len(auto)), "Autopilot rotates topics instead of repeating one")
            briefs = [json.loads(r["body"]["input"]) for r in FakeMetricool.requests if r["path"] == "/responses" and isinstance(r["body"], dict) and r["body"].get("text", {}).get("format", {}).get("name") == "autopilot_post"]
            check(briefs and all(x["visualType"].startswith("Visual type for this post") for x in briefs), "Each Autopilot post gets its own visual: a new cast and place, or a graphic idea")
            admin.call("/api/autopilot", "PUT", dict(config, visualMix="nope"), expected=400)
            check(admin.call("/api/autopilot", "PUT", dict(config, visualMix="graphic"))["config"]["visualMix"] == "graphic", "What Autopilot pictures show can be set")
            admin.call("/api/autopilot", "PUT", config)
            spent = admin.call("/api/autopilot")
            check(abs(spent["spentThisMonth"] - 0.17 * len(auto)) < 0.001 and "wrote" in spent["message"], "Image spending is counted against the monthly budget")
            designed = admin.call(f'/api/brands/{b["id"]}/creative', "POST", {"headline": "Every channel, one inbox", "kicker": "omnichannel", "style": "ai"})
            ai_prompt = [r for r in FakeMetricool.requests if r["path"] == "/images/generations"][-1]["body"]["prompt"]
            check(("calm, soft and uncluttered" in ai_prompt or "frosted glass card" in ai_prompt) and "no text" in ai_prompt.lower() and jpeg_size(admin.raw(f'/api/assets/{designed["id"]}')) == (1080, 1080), "AI-designed posts leave room for the headline and logo, which Studio sets as clean text")
            before = len(auto)
            admin.call("/api/autopilot/run", "POST", {"brandId": b["id"]})
            for _ in range(60):
                if not admin.call("/api/autopilot")["running"]:
                    break
                time.sleep(.5)
            check(len([p for p in admin.call("/api/posts") if p["brandId"] == b["id"] and p["autopilot"]]) == before and "already has a post" in admin.call("/api/autopilot")["message"], "A second run leaves filled slots alone")
            first = auto[0]
            first = admin.call(f'/api/posts/{first["id"]}/networks', "PUT", {"networks": ["LinkedIn"], "version": first["version"]})
            check(first["platform"] == "LinkedIn" and first["status"] == "InReview", "The approver can untick a network without resetting the review")
            admin.call("/api/autopilot", "PUT", dict(config, monthlyBudget=0))
            admin.call(f'/api/posts/{first["id"]}/regenerate', "POST", {"part": "image", "version": first["version"]}, expected=400)
            check(True, "No image is generated beyond the monthly budget")
            admin.call("/api/autopilot", "PUT", config)
            old_asset = first["assetId"]
            first = admin.call(f'/api/posts/{first["id"]}/regenerate', "POST", {"part": "image", "version": first["version"]})
            check(first["assetId"] != old_asset and first["status"] == "InReview", "An approver can ask for a new premium image")
            edited = admin.call(f'/api/posts/{auto[1]["id"]}', "PUT", {"title": auto[1]["title"], "platform": auto[1]["platform"], "caption": "Edited by the approver.", "assetId": auto[1]["assetId"], "version": auto[1]["version"]})
            check(edited["status"] == "InReview" and edited["scheduledAt"] == auto[1]["scheduledAt"], "An approver's edit keeps the post in review and in its slot")
            first = admin.call(f'/api/posts/{first["id"]}/transition', "POST", {"action": "approve", "version": first["version"]})
            check(first["status"] == "Approved", "With publishing off, an approved Autopilot post waits for publishing to be turned on")
            creative = admin.call(f'/api/brands/{b["id"]}/creative', "POST", {"headline": "Every channel, one inbox", "kicker": "omnichannel"})
            check(creative["contentType"] == "image/jpeg" and jpeg_size(admin.raw(f'/api/assets/{creative["id"]}')) == (1080, 1080), "Hand-written posts can get a premium creative too")

            # Design styles: saved theme designs, reference images and rules that every styled image follows.
            jpeg = base64.b64decode(TINY_JPEG)
            theme = admin.upload(f'/api/brands/{b["id"]}/assets', "theme.jpg", jpeg, "image/jpeg")
            ref = admin.upload(f'/api/brands/{b["id"]}/assets', "product.jpg", jpeg, "image/jpeg")
            other = admin.upload(f'/api/brands/{a["id"]}/assets', "other.jpg", jpeg, "image/jpeg")
            style_in = {"name": "Navy 3D series", "layout": "overlay", "prompt": "", "avoid": "", "themeAssetIds": [theme["id"]], "referenceAssetIds": [ref["id"]], "logo": True}
            editor.call(f'/api/brands/{b["id"]}/design-styles', "POST", style_in, expected=403)
            admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", dict(style_in, themeAssetIds=[], referenceAssetIds=[], prompt="short"), expected=400)
            admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", dict(style_in, themeAssetIds=[other["id"]]), expected=400)
            admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", dict(style_in, layout="full", themeAssetIds=[]), expected=400)
            admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", dict(style_in, themeAssetIds=[theme["id"]] * 9), expected=400)
            check(True, "Design styles are admin-only and only use the brand's own images")
            described = admin.call(f'/api/brands/{b["id"]}/design-styles/describe', "POST", {"themeAssetIds": [theme["id"]], "referenceAssetIds": [ref["id"]]})
            check("glossy 3D" in described["style"] and described["avoid"] == "No red." and FakeMetricool.style_images == 2, "The AI describes a style from its uploaded images")
            style = admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", dict(style_in, prompt=described["style"], avoid=described["avoid"]))
            admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", style_in, expected=400)
            listed = admin.call(f'/api/brands/{b["id"]}/design-styles')
            check(len(listed) == 1 and listed[0]["id"] == style["id"] and not listed[0]["autopilot"], "Design styles are listed per brand (names are unique)")
            styled = admin.call(f'/api/brands/{b["id"]}/creative', "POST", {"headline": "Every channel, one inbox", "kicker": "omnichannel", "styleId": style["id"]})
            edit = FakeMetricool.edits[-1]
            check(edit["images"] == 2 and edit["dataUrls"] and "glossy 3D" in edit["prompt"] and "No red." in edit["prompt"] and jpeg_size(admin.raw(f'/api/assets/{styled["id"]}')) == (1080, 1080), "A styled creative sends the style's images and rules, then sets the text on top")
            full = admin.call(f'/api/brands/{b["id"]}/design-styles', "POST", dict(style_in, name="Full designs", layout="full", referenceAssetIds=[]))
            admin.call(f'/api/brands/{b["id"]}/creative', "POST", {"headline": "Every channel, one inbox", "styleId": full["id"]})
            check(FakeMetricool.edits[-1]["images"] == 1 and "Every channel, one inbox" in FakeMetricool.edits[-1]["prompt"], "A full-design style asks the AI to draw the whole post, headline included")
            check("contact footer" in FakeMetricool.edits[-1]["prompt"] and "Website line" not in FakeMetricool.edits[-1]["prompt"], "A full-design style leaves the footer to Studio, which adds phone, website and email")
            # Master prompt: brand-wide art direction added to every premium image of the brand.
            master_in = {"prompt": "Premium B2B look. Primary purple #6F4DC3, lavender, white. Real people at work with clean glass UI cards.", "avoid": "No hacker themes.", "phone": "+91 70655 80655", "email": "support@example.com"}
            editor.call(f'/api/brands/{b["id"]}/design-master', "PUT", master_in, expected=403)
            admin.call(f'/api/brands/{b["id"]}/design-master', "PUT", {"prompt": "x" * 10001}, expected=400)
            admin.call(f'/api/brands/{b["id"]}/design-master', "PUT", dict(master_in, email="not-an-email"), expected=400)
            admin.call(f'/api/brands/{b["id"]}/design-master', "PUT", dict(master_in, phone="call me"), expected=400)
            saved = admin.call(f'/api/brands/{b["id"]}/design-master', "PUT", master_in)
            check(saved["phone"] == "+91 70655 80655" and saved["email"] == "support@example.com", "Phone and email for designs are saved with the master prompt")
            check(saved["prompt"] == master_in["prompt"] and admin.call(f'/api/brands/{b["id"]}/design-master')["avoid"] == "No hacker themes." and admin.call(f'/api/brands/{a["id"]}/design-master')["prompt"] == "", "A master prompt is saved per brand by an admin")
            admin.call(f'/api/brands/{b["id"]}/creative', "POST", {"headline": "Every channel, one inbox", "kicker": "omnichannel"})
            plain = [r for r in FakeMetricool.requests if r["path"] == "/images/generations"][-1]["body"]["prompt"]
            check("#6F4DC3" in plain and "No hacker themes." in plain and "deep blues" not in plain, "Premium images follow the brand's master prompt instead of the default palette")
            admin.call(f'/api/brands/{b["id"]}/creative', "POST", {"headline": "Every channel, one inbox", "styleId": style["id"]})
            check("#6F4DC3" in FakeMetricool.edits[-1]["prompt"] and "glossy 3D" in FakeMetricool.edits[-1]["prompt"], "Styled images get the master prompt as well as the style's rules")
            cleared = admin.call(f'/api/brands/{b["id"]}/design-master', "PUT", {"prompt": "", "avoid": ""})
            check(cleared["prompt"] == "" and admin.call(f'/api/brands/{b["id"]}/design-master')["prompt"] == "", "An empty master prompt removes it")
            admin.call(f'/api/brands/{a["id"]}/creative', "POST", {"headline": "Wrong brand", "styleId": style["id"]}, expected=400)
            check(True, "A brand's style cannot be used for another brand")
            admin.call("/api/autopilot", "PUT", dict(config, designStyleIds=["nope"]), expected=400)
            ap_styles = admin.call("/api/autopilot", "PUT", dict(config, designStyleIds=[style["id"], full["id"]]))
            check(ap_styles["config"]["designStyleIds"] == [style["id"], full["id"]] and any(d["id"] == style["id"] for d in ap_styles["designStyles"]), "Autopilot can be set to use design styles")
            admin.call(f'/api/brands/{b["id"]}/design-styles/{style["id"]}', "DELETE", expected=409)
            check(True, "A style Autopilot uses cannot be deleted")
            count = len(FakeMetricool.edits)
            second = admin.call(f'/api/posts/{edited["id"]}/regenerate', "POST", {"part": "image", "version": edited["version"]})
            check(len(FakeMetricool.edits) == count + 1, "A new image for an Autopilot post uses Autopilot's design style")
            second = admin.call(f'/api/posts/{second["id"]}/regenerate', "POST", {"part": "image", "version": second["version"], "styleId": "none"})
            check(len(FakeMetricool.edits) == count + 1, "A new image can also be made without a style")
            admin.call("/api/autopilot", "PUT", config)
            admin.call(f'/api/brands/{b["id"]}/design-styles/{full["id"]}', "DELETE")
            renamed = admin.call(f'/api/brands/{b["id"]}/design-styles/{style["id"]}', "PUT", dict(style_in, name="Navy 3D v2", prompt="Navy, glossy, calm."))
            check(renamed["name"] == "Navy 3D v2" and [x["name"] for x in admin.call(f'/api/brands/{b["id"]}/design-styles')] == ["Navy 3D v2"], "Design styles can be edited and deleted")
            # Topics already booked for the coming days, those posts archived, then a new topic added: the next run must
            # still rotate (it used to give the new topic to every slot because the others looked "used" later on).
            for p in admin.call("/api/posts"):
                if p["brandId"] == b["id"] and p["autopilot"] and p["id"] not in (auto[0]["id"], auto[1]["id"]) and p["status"] in ("Draft", "InReview", "ChangesRequested"):
                    admin.call(f'/api/posts/{p["id"]}/transition', "POST", {"action": "archive", "version": p["version"]})
            admin.call("/api/autopilot", "PUT", dict(config, aheadDays=4, themes=["Bulk email campaigns"] + config["themes"]))
            before = len(FakeMetricool.autopilot_topics)
            admin.call("/api/autopilot/run", "POST", {"brandId": b["id"]})
            for _ in range(120):
                time.sleep(.5)
                if len(FakeMetricool.autopilot_topics) > before and not admin.call("/api/autopilot")["running"]:
                    break
            rerun = FakeMetricool.autopilot_topics[before:]
            check(len(rerun) >= 2 and len(set(rerun[:4])) == min(4, len(rerun)) and rerun[0] == "Bulk email campaigns", "After archiving and adding a topic, Autopilot still rotates topics: " + ", ".join(rerun))
            arch = next(p for p in admin.call("/api/posts") if p["brandId"] == b["id"] and p["autopilot"] and p["status"] == "Archived" and p["scheduledAt"])
            restored = admin.call(f'/api/posts/{arch["id"]}/transition', "POST", {"action": "draft", "version": arch["version"]})
            held = {p["scheduledAt"][:16] for p in admin.call("/api/posts") if p["brandId"] == b["id"] and p["id"] != arch["id"] and p["status"] != "Archived" and p["scheduledAt"]}
            check(restored["status"] == "Draft" and (restored["scheduledAt"] or "")[:16] not in held, "A post restored from the archive never takes the slot of a post made since")
            admin.call("/api/autopilot", "PUT", config)

            # Analytics from Metricool.
            stats = admin.call(f'/api/brands/{b["id"]}/analytics?days=30')
            check(any(f["network"] == "LinkedIn" and f["label"] == "Followers" and f["value"] == 105 for f in stats["figures"]) and stats["posts"][0]["metrics"]["impressions"] == 1200, "Analytics show Metricool figures and published posts with their metrics")
            check(stats["bestTimes"] and stats["bestTimes"][0]["top"][0] == {"day": "Mon", "hour": 10, "value": 80}, "Analytics show Metricool's best times to post")
            admin.call(f'/api/brands/{a["id"]}/analytics', expected=400)
            editor.call(f'/api/brands/{b["id"]}/analytics', expected=404)
            check(True, "Analytics need a Metricool mapping and access to the brand")
            fail_once = admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Retry me", platform="LinkedIn,Facebook", caption="FAIL-ONCE on Facebook. #Zapim https://example.com/x"))
            site = f"http://127.0.0.1:{metricool.server_port}"
            editor.call("/api/websites", expected=403)
            editor.call(f'/api/brands/{a["id"]}/website', "PUT", {"baseUrl": site, "apiKey": WEBSITE_KEY}, expected=403)
            editor.call(f'/api/brands/{a["id"]}/website/dashboard', expected=403)
            check(True, "Only admins can connect or view a brand's website")
            admin.call(f'/api/brands/{b["id"]}/website/dashboard', expected=409)
            admin.call(f'/api/brands/{b["id"]}/website', "PUT", {"baseUrl": "http://example.com", "apiKey": WEBSITE_KEY}, expected=400)
            admin.call(f'/api/brands/{b["id"]}/website', "PUT", {"baseUrl": site, "apiKey": "short"}, expected=400)
            admin.call(f'/api/brands/{b["id"]}/website', "PUT", {"baseUrl": site, "apiKey": "wrong-website-key-0123456789abcdefghij"}, expected=502)
            check(admin.call(f'/api/brands/{b["id"]}/website')["connected"] is False, "A website is saved only after its address and key pass a live check (https, or http on this computer)")
            web = admin.call(f'/api/brands/{b["id"]}/website', "PUT", {"baseUrl": site + "/", "apiKey": WEBSITE_KEY})
            check(web["connected"] and web["name"] == "Test website" and web["baseUrl"] == site, "Connecting a website stores its address and the name it reports")
            sites = {w["brandId"]: w for w in admin.call("/api/websites")}
            check(sites[b["id"]]["connected"] and not sites[a["id"]]["connected"], "Website connections are per brand")
            account_list = json.dumps(admin.call(f'/api/brands/{b["id"]}/accounts'))
            check(WEBSITE_KEY not in account_list and "protectedToken" not in account_list, "The website key is never returned to the browser")
            check(admin.call(f'/api/brands/{b["id"]}/website/dashboard')["blogs"]["total"] == 3, "The Website dashboard reads the brand's own website with its key")
            admin.call(f'/api/brands/{a["id"]}/website/dashboard', expected=409)
            web_account = next(x for x in admin.call(f'/api/brands/{b["id"]}/accounts') if x["platform"] == "Website")
            admin.call(f'/api/accounts/{web_account["id"]}/verify', "POST", expected=400)
            check(admin.call(f'/api/brands/{b["id"]}/website', "PUT", {"baseUrl": site, "apiKey": ""})["connected"], "Reconnecting with a blank key keeps the saved key")
            blogs = f'/api/brands/{b["id"]}/website/blogs'
            editor.call(f'/api/brands/{a["id"]}/website/blogs', expected=403)
            check(admin.call(blogs + "?q=" + urllib.parse.quote("rcs & sms") + "&status=draft")["total"] == 1, "Blogs are listed from the brand's website")
            listed = [r for r in FakeMetricool.requests if r["path"].startswith("/api/studio/blogs?")][-1]["path"]
            check("q=rcs%20%26%20sms" in listed and "status=draft" in listed, "Blog search terms are passed to the website safely")
            boundary = "----zapimtest"
            def multipart(fields, files=()):
                crlf = "\r\n"
                parts = [f'--{boundary}{crlf}Content-Disposition: form-data; name="{k}"{crlf}{crlf}{v}{crlf}'.encode() for k, v in fields.items()]
                parts += [f'--{boundary}{crlf}Content-Disposition: form-data; name="{k}"; filename="{n}"{crlf}Content-Type: {t}{crlf}{crlf}'.encode() + d + crlf.encode() for k, n, t, d in files]
                return b"".join(parts) + f"--{boundary}--{crlf}".encode()
            def post_form(path, data, expected=200):
                req = urllib.request.Request(BASE + path, data, {"Content-Type": f"multipart/form-data; boundary={boundary}", "X-CSRF-TOKEN": admin.token}, method="POST")
                try:
                    r = admin.opener.open(req, timeout=10)
                except urllib.error.HTTPError as e:
                    r = e
                raw = r.read(); assert r.code == expected, f"POST {path}: expected {expected}, got {r.code}: {raw[:300]}"
                return json.loads(raw)
            fields = {"title": "From test", "date": "2026-11-26", "content": "<p>Hi</p>", "live": "1", "unexpected": "dropped"}
            err = post_form(blogs, multipart(fields), expected=400)
            check(err["error"] == "Add a cover image before publishing.", "The website's own validation message reaches Studio")
            post_form(blogs, multipart(fields, [("image", "x.exe", "application/octet-stream", b"MZ")]), expected=400)
            check(True, "Only image files are passed on as blog covers")
            created = post_form(blogs, multipart(dict(fields, live="0")))
            sent = [r for r in FakeMetricool.requests if r["path"] == "/api/studio/blogs" and r["method"] == "POST"][-1]
            check(created["id"] == 7 and re.search(rb'name="?title"?', sent["body"]) and b"unexpected" not in sent["body"], "A new blog is sent to the website with only the known fields")
            check(admin.call(blogs + "/7/status", "POST", {"live": True})["live"], "A blog can be published from Studio")
            admin.call(blogs + "/99", expected=404)
            admin.call(blogs + "/7", "DELETE")
            check(any("Deleted blog \"From test\"" in x["action"] for x in admin.call("/api/audit")), "Blog changes are recorded in the activity log")
            seo = f'/api/brands/{b["id"]}/website/seo'
            editor.call(f'/api/brands/{a["id"]}/website/seo', expected=403)
            check(admin.call(seo)["pages"][0]["pageId"] == "sms", "Page SEO is read from the brand's website")
            admin.call(seo + "/..%2Fdashboard", "PUT", {"metaTitle": "x", "metaDescription": "y"}, expected=404)
            admin.call(seo + "/Not_A_Page", "PUT", {"metaTitle": "x", "metaDescription": "y"}, expected=404)
            check(True, "Only well-formed page IDs are passed to the website")
            saved = admin.call(seo + "/sms", "PUT", {"metaTitle": "  Bulk SMS & OTP | Zapim  ", "metaDescription": "Send OTPs.", "metaKeywords": "sms"})
            check(saved["custom"] and saved["meta_title"] == "Bulk SMS & OTP | Zapim", "Page SEO is saved on the website, trimmed and safely encoded")
            admin.call(seo + "/sms", "DELETE")
            check(any("Updated SEO for the SMS page" in x["action"] for x in admin.call("/api/audit")), "SEO changes are recorded in the activity log")
            news = f'/api/brands/{b["id"]}/website/news'
            editor.call(f'/api/brands/{a["id"]}/website/news', expected=403)
            check(admin.call(news + "?status=live")["total"] == 1, "News is listed from the brand's website")
            check(admin.call(news + "/preview", "POST", {"url": "https://example.com/story"})["source"] == "Example Times", "Article details are read through the website")
            check(admin.call(news + "/preview", "POST", {"url": "https://example.com/old"})["duplicate"], "An article already in the list is flagged")
            admin.call(news + "/preview", "POST", {"url": "x"}, expected=400)
            item = {"source_url": "https://example.com/story", "title": "In the news", "date": "2026-11-26", "content": "<p>Summary</p>", "live": "1"}
            err = post_form(news, multipart(dict(item, source="")), expected=400)
            check(err["error"] == "Add the name of the publication.", "The website's news rules reach Studio")
            check(post_form(news, multipart(dict(item, source="Example Times")))["id"] == 4, "A news item is added to the website")
            check(admin.call(news + "/4/status", "POST", {"live": False})["live"] is False, "A news item can be hidden from Studio")
            admin.call(news + "/4", "DELETE")
            check(any("Deleted news \"In the news\"" in x["action"] for x in admin.call("/api/audit")), "News changes are recorded in the activity log")
            enquiries = f'/api/brands/{b["id"]}/website/enquiries'
            editor.call(f'/api/brands/{a["id"]}/website/enquiries', expected=403)
            check(admin.call(enquiries + "?form=demo&q=" + urllib.parse.quote("asha rao"))["total"] == 1, "Form enquiries are listed from the brand's website")
            check("q=asha%20rao" in [r for r in FakeMetricool.requests if r["path"].startswith("/api/studio/enquiries?")][-1]["path"], "Enquiry searches are passed to the website safely")
            admin.call(enquiries + "?form=../seo", expected=404)
            req = urllib.request.Request(BASE + enquiries + "/export?form=all", headers={"X-CSRF-TOKEN": admin.token})
            res = admin.opener.open(req, timeout=10); csv_text = res.read().decode("utf-8-sig")
            check(res.headers["Content-Type"].startswith("text/csv") and "enquiries-" in res.headers["Content-Disposition"], "Enquiries download as a CSV file")
            check('"Asha ""A"" Rao"' in csv_text and "\"'=HYPERLINK" in csv_text and "\"'+91980" in csv_text, "CSV cells are quoted and formula-like values are neutralised")
            admin.call(enquiries + "/demo/9", "DELETE")
            admin.call(enquiries + "/Demo/9", "DELETE", expected=404)
            check(any("Deleted a demo form enquiry" in x["action"] for x in admin.call("/api/audit")), "Enquiry deletions are recorded in the activity log")
            team = f'/api/brands/{b["id"]}/website/team'
            editor.call(f'/api/brands/{a["id"]}/website/team', expected=403)
            check(admin.call(team)["items"][0]["name"] == "Riya", "Team members are listed from the brand's website")
            person = {"name": "Riya", "designation": "Head of Growth", "live": "1"}
            check(post_form(team, multipart(person), expected=400)["error"].startswith("Add a photo"), "A new team member needs a photo")
            post_form(team, multipart(person, [("image", "x.svg", "image/svg+xml", b"<svg/>")]), expected=400)
            check(True, "SVG photos are refused before they reach the website")
            check(post_form(team, multipart(person, [("image", "r.png", "image/png", b"\x89PNG")]))["id"] == 3, "A team member is added to the website")
            check(admin.call(team + "/3/status", "POST", {"live": False})["live"] is False, "A team member can be hidden from the About us page")
            admin.call(team + "/3", "DELETE")
            check(any("Removed a team member" in x["action"] for x in admin.call("/api/audit")), "Team changes are recorded in the activity log")
            admin.call(f'/api/brands/{b["id"]}/website', "DELETE")
            admin.call(f'/api/brands/{b["id"]}/website/dashboard', expected=409)
            check(True, "Disconnecting a website stops Studio from reaching it")
            links = admin.call("/api/settings/links")
            check(links["enabled"] and links["medium"] == "social", "Link tracking is on by default")
            editor.call("/api/settings/links", "PUT", {"enabled": False, "medium": ""}, expected=403)
            admin.call("/api/settings/links", "PUT", {"enabled": True, "medium": "bad medium!"}, expected=400)
            check(True, "Only admins change link tracking, and the medium is validated")
            tracked = "Read https://example.com/demo, then https://www.example.com/a?x=1#top and https://other.org/x"
            via_metricool = admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Via Metricool", caption=tracked))
            admin.call(f'/api/brands/{b["id"]}/accounts', "POST", {"platform": "Google", "name": "x", "externalId": "1", "token": "never-used-token", "expiresAt": "2035-01-01T00:00:00Z"}, expected=400)
            admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, platform="Google", caption="x" * 1501), expected=400)
            check(admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Local post", platform="Google"))["platform"] == "Google", "Google Business posts are drafted, through Metricool only, within 1,500 characters")
            pdf = admin.upload(f'/api/brands/{b["id"]}/assets', "carousel.pdf", b"%PDF-1.4\n1 0 obj\n<< >>\nendobj\n%%EOF\n", "application/pdf")
            check(pdf["contentType"] == "application/pdf", "PDF carousels can be uploaded")
            admin.upload(f'/api/brands/{b["id"]}/assets', "fake.pdf", b"not a pdf at all", "application/pdf", expected=400)
            admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, platform="Facebook", assetId=pdf["id"]), expected=400)
            deck = admin.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Deck", assetId=pdf["id"]))
            check(next(x for x in admin.call("/api/posts") if x["id"] == deck["id"])["assetType"] == "application/pdf", "PDF carousels post to LinkedIn only and are labelled in listings")
            anon = Client()
            anon.session()
            anon.call("/api/login", "POST", {}, expected=400)
            anon.call("/api/login", "POST", {"email": None, "password": PASSWORD}, expected=400)
            check(True, "Missing or null JSON fields return 400, not 500")
            # Seed scheduled posts directly; neither path below reaches a social API.
            stale = admin.call(f'/api/brands/{a["id"]}/posts', "POST", dict(payload, title="Stale", platform="Facebook"))
            unverified = admin.call(f'/api/brands/{a["id"]}/posts', "POST", dict(payload, title="Unverified", platform="Facebook"))
            sql(tmp, f"UPDATE Posts SET Status='Scheduled', ScheduledAt={minutes_ago(180)} WHERE Id={stale['id']}")
            sql(tmp, f"UPDATE Posts SET Status='Scheduled', ScheduledAt={minutes_ago(1)} WHERE Id={unverified['id']}")
            sql(tmp, f"UPDATE Posts SET Status='Scheduled', ScheduledAt={minutes_ago(1)} WHERE Id={via_metricool['id']}")
            sql(tmp, f"UPDATE Posts SET Status='Scheduled', ScheduledAt={minutes_ago(1)} WHERE Id IN ({multi['id']}, {fail_once['id']})")
            sql(tmp, "UPDATE Brands SET Description='Business communication through WhatsApp, SMS, RCS, voice and email. Campaigns, support and transactional messaging in one platform.', Color='#087f76' WHERE Name='Zapim'")
            sql(tmp, "UPDATE Brands SET Description='Edited by the team.' WHERE Name='Brand A'")
            process.terminate()
            process.wait(timeout=10)
            env["Publishing__Enabled"] = "true"
            env["PublicBaseUrl"] = "https://studio.example.test"
            process = start()
            persisted = Client()
            persisted.login("admin@example.com")
            check(any(p["caption"] == "Revised copy" for p in persisted.call("/api/posts")), "Drafts survive application restart")
            check(not persisted.session()["setupRequired"], "Setup remains closed after restart")
            upgraded = {x["name"]: x for x in persisted.call("/api/brands")}
            check("CPaaS" in upgraded["Zapim"]["description"] and upgraded["Zapim"]["color"] == "#0038C9", "An unedited starter Zapim brand is upgraded to the full context")
            check(upgraded["Brand A"]["description"] == "Edited by the team.", "Edited brands are never overwritten")
            check("Vesper Telecom" not in upgraded and "Vesper" in upgraded and sum(1 for x in upgraded.values() if "welcoinfotech" in x["website"]) == 1, "Preset brands are created once and never recreated after a rename")
            for _ in range(60):
                posts = {p["id"]: p for p in persisted.call("/api/posts")}
                if all(posts[x["id"]]["status"] not in ("Scheduled", "Publishing") for x in (stale, unverified, via_metricool, multi, fail_once)):
                    break
                time.sleep(.5)
            check(posts[stale["id"]]["status"] == "NeedsAttention" and "Nothing was sent" in posts[stale["id"]]["error"], "Overdue scheduled posts are not published late")
            check(posts[unverified["id"]]["status"] == "NeedsAttention" and "not been verified" in posts[unverified["id"]]["error"], "Unverified account tokens are never used to publish")
            sent = posts[via_metricool["id"]]
            check(sent["status"] == "Published" and sent["deliveries"]["LinkedIn"]["state"] in ("sent", "live") and sent["deliveries"]["LinkedIn"]["id"].startswith("metricool:"), "A due post for a mapped brand is handed to Metricool")
            created = [r for r in FakeMetricool.requests if r["method"] == "POST" and r["path"].startswith("/v2/scheduler/posts")]
            mine = [r for r in created if r["body"]["text"].startswith("Read https://example.com/demo")]
            check(len(mine) == 1 and mine[0]["body"]["providers"] == [{"network": "linkedin"}] and mine[0]["body"]["autoPublish"] is True, "Metricool receives the post's network")
            everywhere = posts[multi["id"]]
            check(everywhere["status"] == "Published" and set(everywhere["deliveries"]) == {"LinkedIn", "Facebook"} and sorted(r["body"]["providers"][0]["network"] for r in created if r["body"]["text"] == payload["caption"]) == ["facebook", "linkedin"], "One approved post goes to each of its networks")
            partial = posts[fail_once["id"]]
            check(partial["status"] == "NeedsAttention" and partial["deliveries"]["LinkedIn"]["state"] in ("sent", "live") and partial["deliveries"]["Facebook"]["state"] == "failed" and "Facebook" in partial["error"], "When one network fails, the others still go out and the failure is shown per network")
            check(all("https://example.com/x?utm_source=" in r["body"]["text"] and "#Zapim" in r["body"]["text"] for r in created if "FAIL-ONCE" in r["body"]["text"]), "LinkedIn and Facebook keep the caption's links (with UTM tags) and hashtags")
            persisted.call(f'/api/posts/{fail_once["id"]}/transition', "POST", {"action": "retry", "version": partial["version"]})
            for _ in range(60):
                partial = next(p for p in persisted.call("/api/posts") if p["id"] == fail_once["id"])
                if partial["status"] not in ("Scheduled", "Publishing"):
                    break
                time.sleep(.5)
            retried = [r["body"]["providers"][0]["network"] for r in FakeMetricool.requests if r["method"] == "POST" and r["path"].startswith("/v2/scheduler/posts") and "FAIL-ONCE" in r["body"]["text"]]
            check(partial["status"] == "Published" and sorted(retried) == ["facebook", "facebook", "linkedin"], "Retrying resends only the network that failed")
            for _ in range(40):
                sent = next(p for p in persisted.call("/api/posts") if p["id"] == via_metricool["id"])
                if sent["deliveries"]["LinkedIn"]["state"] == "live":
                    break
                time.sleep(.5)
            check(sent["deliveries"]["LinkedIn"]["state"] == "live" and sent["deliveries"]["LinkedIn"]["url"].startswith("https://www.linkedin.com/"), "Studio confirms with Metricool that a post went live, with its link")
            for _ in range(40):
                booked = next(p for p in persisted.call("/api/posts") if p["id"] == first["id"])
                if booked["status"] == "Scheduled":
                    break
                time.sleep(.5)
            check(booked["status"] == "Scheduled" and booked["scheduledAt"] == first["scheduledAt"], "Once publishing is on, an approved Autopilot post is booked into its own slot")
            waiting = next(p for p in persisted.call("/api/posts") if p["id"] == auto[1]["id"])
            waiting = persisted.call(f'/api/posts/{waiting["id"]}/transition', "POST", {"action": "approve", "version": waiting["version"]})
            check(waiting["status"] == "Scheduled" and waiting["scheduledAt"] == auto[1]["scheduledAt"], "Approving an Autopilot post schedules it for its slot straight away")
            now_post = persisted.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Right now", platform="LinkedIn", caption="Posted immediately."))
            now_post = persisted.call(f'/api/posts/{now_post["id"]}/transition', "POST", {"action": "publish", "version": now_post["version"]})
            check(now_post["status"] == "Scheduled" and now_post["approvedBy"], "An administrator can post a draft immediately")
            def approved(title):
                p = persisted.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title=title, platform="LinkedIn", caption="Scheduled by hand."))
                p = persisted.call(f'/api/posts/{p["id"]}/transition', "POST", {"action": "review", "version": p["version"]})
                return persisted.call(f'/api/posts/{p["id"]}/transition', "POST", {"action": "approve", "version": p["version"]})
            at = (datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(days=20)).replace(minute=0, second=0, microsecond=0)
            iso = lambda d: d.strftime("%Y-%m-%dT%H:%M:%SZ")
            one, two = approved("By hand one"), approved("By hand two")
            one = persisted.call(f'/api/posts/{one["id"]}/transition', "POST", {"action": "schedule", "version": one["version"], "scheduledAt": iso(at)})
            persisted.call(f'/api/posts/{two["id"]}/transition', "POST", {"action": "schedule", "version": two["version"], "scheduledAt": iso(at)}, expected=409)
            two = persisted.call(f'/api/posts/{two["id"]}/transition', "POST", {"action": "schedule", "version": two["version"], "scheduledAt": iso(at + datetime.timedelta(hours=1))})
            check(one["status"] == "Scheduled" and two["status"] == "Scheduled", "Posts of a brand can be scheduled on the same day, but not at the same time")
            one = persisted.call(f'/api/posts/{one["id"]}/transition', "POST", {"action": "schedule", "version": one["version"], "scheduledAt": iso(at + datetime.timedelta(hours=2))})
            check(one["status"] == "Scheduled" and one["scheduledAt"][:16] == iso(at + datetime.timedelta(hours=2))[:16], "A scheduled post can be rescheduled")
            persisted.call(f'/api/posts/{one["id"]}/transition', "POST", {"action": "schedule", "version": one["version"], "scheduledAt": iso(at + datetime.timedelta(hours=1))}, expected=409)
            check(True, "Rescheduling cannot take another post's time")
            check(mine[0]["body"]["text"] == "Read https://example.com/demo?utm_source=linkedin&utm_medium=social&utm_campaign=via-metricool, then https://www.example.com/a?x=1&utm_source=linkedin&utm_medium=social&utm_campaign=via-metricool#top and https://other.org/x", "Links to the brand's site get UTM tags when sent; other links are untouched")
            check(any(x["caption"] == tracked for x in persisted.call("/api/posts")), "The stored caption stays clean")
            instagram = persisted.call(f'/api/brands/{b["id"]}/posts', "POST", dict(payload, title="Instagram via Metricool", platform="Instagram", caption="Caption"))
            instagram = persisted.call(f'/api/posts/{instagram["id"]}/transition', "POST", {"action": "review", "version": instagram["version"]})
            instagram = persisted.call(f'/api/posts/{instagram["id"]}/transition', "POST", {"action": "approve", "version": instagram["version"]})
            persisted.call(f'/api/posts/{instagram["id"]}/transition', "POST", {"action": "publish", "version": instagram["version"]}, expected=400)
            check(True, "Posts for a network not connected in Metricool cannot be scheduled")
            persisted.call("/api/logout", "POST")
            persisted.call("/api/posts", expected=401)
            check(True, "Sign-out removes access")
        finally:
            process.terminate()
            process.wait(timeout=10)
            log.close()
            metricool.shutdown()
            if SQLSERVER:
                try:
                    sql(tmp, f"ALTER DATABASE [{DATABASE}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DATABASE}]", database="master")
                except subprocess.CalledProcessError as e:
                    print(f"WARNING: could not drop test database {DATABASE}: {e.stdout or e.stderr}", flush=True)
    print(f"\n{checks} integration checks passed on {'SQL Server' if SQLSERVER else 'SQLite'}; no external publishing calls made (Metricool is simulated locally).")


if __name__ == "__main__":
    main()
