"""
End-to-end smoke test for the No.plate API. Run the API first, then:
    python backend/tools/smoke_test.py [base_url]
Uses only the Python standard library. Creates a few test records (plates TN 99 ZZ xxxx).
"""
import json, sys, uuid, zlib, struct, urllib.request, urllib.error

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5080").rstrip("/")
INGEST_KEY = "dev-ingest-key-123"
fails = 0
import random
R = str(random.randint(100, 999))      # new plates every run, so the test can be repeated
P = lambda n: f"TN 99 ZZ {R}{n}"
Q = lambda n: f"TN 99 ZZ {R[:2]}?{n}"


def call(method, path, body=None, token=None, headers=None, raw=False):
    h = dict(headers or {})
    data = None
    if body is not None and not isinstance(body, bytes):
        data = json.dumps(body).encode(); h["Content-Type"] = "application/json"
    elif isinstance(body, bytes):
        data = body
    if token: h["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            payload = r.read()
            return r.status, (payload if raw else (json.loads(payload) if payload else None))
    except urllib.error.HTTPError as e:
        payload = e.read()
        try: return e.code, json.loads(payload)
        except Exception: return e.code, payload.decode(errors="ignore")


def png(w=320, h=200):
    def chunk(t, d): c = struct.pack(">I", len(d)) + t + d; return c + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    raw = b"".join(b"\x00" + bytes([(x * 255 // w), (y * 255 // h), 150]) * 1 * 1 for y in range(h) for x in range(w) for _ in [0]) if False else b"".join(b"\x00" + b"".join(bytes([x * 255 // w, y * 255 // h, 150]) for x in range(w)) for y in range(h))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")


def ingest(fields, key=INGEST_KEY):
    b = uuid.uuid4().hex
    parts = []
    for k, v in fields.items():
        parts.append(f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode())
    parts.append(f'--{b}\r\nContent-Disposition: form-data; name="image"; filename="car.png"\r\nContent-Type: image/png\r\n\r\n'.encode() + png() + b"\r\n")
    parts.append(f"--{b}--\r\n".encode())
    hdr = {"Content-Type": f"multipart/form-data; boundary={b}"}
    if key: hdr["X-Api-Key"] = key
    return call("POST", "/api/v1/ingest/vehicle", b"".join(parts), headers=hdr)


def check(name, cond, extra=""):
    global fails
    print(("PASS " if cond else "FAIL ") + name + (f"  -> {extra}" if not cond else ""))
    if not cond: fails += 1


# ---------------------------------------------------------------- auth
s, r = call("POST", "/api/v1/auth/login", {"username": "admin", "password": "wrong"})
check("login with wrong password is rejected (401)", s == 401, (s, r))
s, r = call("POST", "/api/v1/auth/login", {"username": "admin", "password": "admin123"})
check("admin login", s == 200 and r["user"]["role"] == "admin", (s, r)); A = r["accessToken"]
s, r = call("POST", "/api/v1/auth/login", {"username": "security", "password": "security123"})
check("security login", s == 200 and r["user"]["role"] == "security", (s, r)); S = r["accessToken"]
s, _ = call("GET", "/api/v1/gates"); check("no token -> 401", s == 401, s)
s, _ = call("GET", "/api/v1/gates", token="garbage"); check("bad token -> 401", s == 401, s)
s, r = call("GET", "/api/v1/auth/me", token=S); check("me", s == 200 and r["username"] == "security", (s, r))

# ---------------------------------------------------------------- roles
s, _ = call("POST", "/api/v1/gates", {"name": "X"}, token=S); check("security cannot create gate (403)", s == 403, s)
s, _ = call("GET", "/api/v1/dashboard/summary", token=S); check("security cannot open dashboard (403)", s == 403, s)
s, _ = call("GET", "/api/v1/users", token=S); check("security cannot list users (403)", s == 403, s)
s, r = call("GET", "/api/v1/gates", token=S); check("security can read gates", s == 200 and len(r) >= 2, (s, r))

# ---------------------------------------------------------------- gates / cameras
s, r = call("POST", "/api/v1/gates", {"name": "Test Gate", "location": "x"}, token=A); check("admin creates gate", s == 201, (s, r)); gid = r["id"]
s, _ = call("POST", "/api/v1/gates", {"name": "Test Gate"}, token=A); check("duplicate gate name -> 409", s == 409, s)
s, r = call("POST", "/api/v1/cameras", {"name": "T entry", "gateId": gid, "direction": "Entry", "ip": "10.0.0.9", "connType": "ONVIF", "confidence": 80}, token=A)
check("admin creates camera", s == 201, (s, r)); cid = r["id"]
s, _ = call("POST", "/api/v1/cameras", {"name": "dup", "gateId": gid, "direction": "Entry", "ip": "10.0.0.10"}, token=A); check("2nd entry camera on a gate -> 409", s == 409, s)
s, _ = call("DELETE", f"/api/v1/gates/{gid}", token=A); check("cannot delete gate with camera (409)", s == 409, s)
s, r = call("POST", f"/api/v1/cameras/{cid}/ping", token=A); check("camera ping answers", s == 200 and r["connected"] is False, (s, r))
s, _ = call("DELETE", f"/api/v1/cameras/{cid}", token=A); check("delete camera", s == 204, s)
s, _ = call("DELETE", f"/api/v1/gates/{gid}", token=A); check("delete gate", s == 204, s)

# ---------------------------------------------------------------- ingest (python service)
s, _ = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": P(1), "confidence": 95}, key=None); check("ingest without api key -> 401", s == 401, s)
s, _ = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": P(1), "confidence": 95}, key="wrong"); check("ingest wrong api key -> 401", s == 401, s)
s, r = ingest({"cameraId": "NOPE", "plateNumber": P(1), "confidence": 95}); check("unknown camera -> 404", s == 404, (s, r))
s, r = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": P(1), "confidence": 95, "vehicleType": "bike"})
check("ingest entry recorded", s == 200 and r["outcome"] == "EntryRecorded", (s, r)); sess = r.get("sessionId")
s, r = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": P(1).lower().replace(" ", ""), "confidence": 0.97})
check("same plate again within window -> duplicate ignored", s == 200 and r["outcome"] == "DuplicateIgnored", (s, r))
s, r = call("GET", f"/api/v1/vehicles/inside?search=99ZZ{R}1", token=S); check("vehicle is listed inside (search)", s == 200 and r["total"] == 1 and r["items"][0]["vehicleStyle"] == "bike", (s, r)); inside_id = r["items"][0]["id"]
s, r = ingest({"cameraId": "CAM-G1-EXT-01", "plateNumber": P(1), "confidence": 91})
check("exit camera closes the visit", s == 200 and r["outcome"] == "ExitRecorded", (s, r))
s, r = call("GET", f"/api/v1/vehicles/inside?search=99ZZ{R}1", token=S); check("no longer inside", s == 200 and r["total"] == 0, (s, r))
s, r = ingest({"cameraId": "CAM-G1-EXT-01", "plateNumber": P(2), "confidence": 92})
check("exit with no entry -> UnmatchedExit (needs review)", s == 200 and r["outcome"] == "UnmatchedExit", (s, r))
s, r = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": Q(3), "confidence": 90})
check("plate with '?' -> needs identification", s == 200 and r["outcome"] == "NeedsIdentification" and not r["recognized"], (s, r)); ev1 = r["eventId"]
s, r = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": P(4), "confidence": 40})
check("low confidence -> needs identification", s == 200 and r["outcome"] == "NeedsIdentification", (s, r)); ev2 = r["eventId"]
s, r = ingest({"cameraId": "CAM-G1-ENT-01", "plateNumber": "", "confidence": 0, "reason": "Glare"})
check("no plate -> needs identification", s == 200 and r["outcome"] == "NeedsIdentification", (s, r)); ev3 = r["eventId"]
b = uuid.uuid4().hex
s, r = call("POST", "/api/v1/ingest/vehicle", f'--{b}\r\nContent-Disposition: form-data; name="cameraId"\r\n\r\nCAM-G1-ENT-01\r\n--{b}\r\nContent-Disposition: form-data; name="image"; filename="x.png"\r\nContent-Type: image/png\r\n\r\nnot an image\r\n--{b}--\r\n'.encode(), headers={"X-Api-Key": INGEST_KEY, "Content-Type": f"multipart/form-data; boundary={b}"})
check("corrupt image -> 400", s == 400, (s, r))

# ---------------------------------------------------------------- unclear plates
s, r = call("GET", "/api/v1/unrecognized?status=Pending", token=S); check("pending list", s == 200 and r["counts"]["pending"] >= 3, (s, r))
uid1, uid2, uid3 = f"UNR-{ev1:04d}", f"UNR-{ev2:04d}", f"UNR-{ev3:04d}"
img = next((i["imageUrl"] for i in r["items"] if i["id"] == uid1), None) or ""

check("capture has an image url", bool(img), r)
s, data = call("GET", img, token=S, raw=True); check("image downloads (webp)", s == 200 and data[:4] == b"RIFF", (s, data[:20] if s == 200 else data))
s, _ = call("GET", img); check("image needs a token (401)", s == 401, s)
s, r = call("POST", f"/api/v1/unrecognized/{uid1}/identify", {"plate": "bad"}, token=S); check("identify with invalid plate -> 400", s == 400, (s, r))
s, r = call("POST", f"/api/v1/unrecognized/{uid1}/identify", {"plate": P(3)}, token=S); check("identify entry capture", s == 200 and r["movement"] == "Entry", (s, r))
s, r = call("POST", f"/api/v1/unrecognized/{uid1}/identify", {"plate": P(3)}, token=S); check("identify twice -> 409", s == 409, (s, r))
s, r = call("POST", f"/api/v1/unrecognized/{uid2}/identify", {"plate": P(3)}, token=S); check("identify entry for plate already inside -> 409", s == 409, (s, r))
s, _ = call("POST", f"/api/v1/unrecognized/{uid2}/dismiss", token=S); check("dismiss capture", s == 204, s)
s, r = call("GET", "/api/v1/unrecognized?status=Dismissed", token=S); check("dismissed list has it", s == 200 and any(i["id"] == uid2 for i in r["items"]), r)

# ---------------------------------------------------------------- manual entry / exit + exit from inside list
s, r = call("GET", f"/api/v1/movements/manual/preview?plate=TN%2099%20ZZ%20{R}3", token=S); check("preview says Exit for a vehicle inside", s == 200 and r["movement"] == "Exit", (s, r))
s, r = call("POST", "/api/v1/movements/manual", {"vehicleNumber": P(5), "vehicleStyle": "auto", "gateId": "GATE-01"}, token=S); check("manual entry", s == 200 and r["movement"] == "Entry", (s, r))
s, r = call("POST", "/api/v1/movements/manual", {"vehicleNumber": P(5).lower().replace(" ", ""), "gateId": "GATE-01"}, token=S); check("manual again -> Exit", s == 200 and r["movement"] == "Exit", (s, r))
s, r = call("POST", "/api/v1/movements/manual", {"vehicleNumber": "12", "gateId": "GATE-01"}, token=S); check("manual invalid plate -> 400", s == 400, (s, r))
s, r = call("GET", f"/api/v1/vehicles/inside?search=99ZZ{R}3", token=S); iid = r["items"][0]["id"]
s, r = call("POST", f"/api/v1/vehicles/inside/{iid}/exit", token=S); check("exit from Vehicles Inside card", s == 200 and r["movement"] == "Exit", (s, r))
s, _ = call("POST", f"/api/v1/vehicles/inside/{iid}/exit", token=S); check("exit twice -> 404", s == 404, s)

# ---------------------------------------------------------------- server-side filtering / paging
s, r = call("GET", "/api/v1/vehicles/inside?band=over4h", token=S); check("inside band filter", s == 200 and all(i["minutesInside"] >= 240 for i in r["items"]) and r["summary"]["total"] >= 10, (s, r["summary"]))
s, r = call("GET", "/api/v1/history?page=1&pageSize=10", token=S); check("history paged (10 of many)", s == 200 and len(r["items"]) == 10 and r["total"] > 100, (s, r["total"] if s == 200 else r))
s, r = call("GET", "/api/v1/history?search=99ZZ&sortBy=enteredAt&sortDir=desc", token=S); check("history search by plate", s == 200 and r["total"] >= 4 and all("99 ZZ" in i["vehicleNumber"] for i in r["items"]), (s, r))
s, r = call("GET", "/api/v1/history?status=Still%20inside&pageSize=5", token=S); check("history status filter", s == 200 and all(i["status"] == "Still inside" for i in r["items"]), (s, r))
s, r = call("GET", "/api/v1/history?sortBy=totalTimeMinutes&sortDir=desc&pageSize=5", token=S); check("history sort by duration", s == 200 and r["items"][0]["totalTimeMinutes"] >= r["items"][-1]["totalTimeMinutes"], (s, r))
s, r = call("GET", "/api/v1/history?vehicleType=car&gateId=GATE-02&pageSize=5", token=S); check("history type + gate filter", s == 200, (s, r))
s, r = call("GET", "/api/v1/history/analytics?vehicleType=All", token=A); check("analytics", s == 200 and r["total"] > 100 and len(r["hoursHistogram"]) == 24, (s, r))
s, _ = call("GET", "/api/v1/history/analytics", token=S); check("analytics is admin only (403)", s == 403, s)
import datetime
today = datetime.date.today()
s, r = call("GET", f"/api/v1/history/calendar?year={today.year}&month={today.month}", token=S); check("calendar", s == 200 and len(r) >= 1, (s, r))
s, r = call("GET", f"/api/v1/history/day?date={today.isoformat()}", token=S); check("day events", s == 200 and "events" in r, (s, r))
s, data = call("GET", "/api/v1/history/export?search=99ZZ", token=A, raw=True); check("csv export", s == 200 and data.decode("utf-8-sig").startswith("Record ID,Vehicle number"), (s, data[:80]))
s, r = call("POST", "/api/v1/history/import", {"records": [{"vehicleNumber": f"TN 98 YY {R}", "enteredAt": "01 Dec 2026, 09:00 AM", "leftAt": "01 Dec 2026, 03:30 PM", "entryGate": "Main Gate", "exitGate": "Main Gate"}, {"vehicleNumber": "xx", "enteredAt": "bad"}]}, token=A)
check("csv import (1 ok, 1 rejected)", s == 200 and r["imported"] == 1 and r["skipped"] == 1, (s, r))

# ---------------------------------------------------------------- live / dashboard / settings / log
s, r = call("GET", "/api/v1/live/events?limit=5", token=S); check("live events", s == 200 and 0 < len(r) <= 5, (s, r))
s, r = call("GET", "/api/v1/dashboard/summary?range=7d", token=A); check("dashboard 7d", s == 200 and len(r["chart"]["labels"]) == 7 and r["insideCount"] >= 1, (s, r))
s, r = call("GET", "/api/v1/dashboard/summary?range=today", token=A); check("dashboard today", s == 200 and r["totalEntries"] >= 1, (s, r))
s, r = call("GET", "/api/v1/settings", token=S); check("settings readable by security", s == 200 and "longStayHours" not in r and r["photoRetentionDays"] == 90, (s, r))
s, _ = call("PUT", "/api/v1/settings", r, token=S); check("settings update is admin only (403)", s == 403, s)
s, r2 = call("PUT", "/api/v1/settings", {**r, "repeatWindowSeconds": 31}, token=A); check("admin updates settings", s == 200 and r2["repeatWindowSeconds"] == 31, (s, r2))
call("PUT", "/api/v1/settings", r, token=A)
s, r = call("GET", "/api/v1/activity-log?pageSize=5", token=A); check("audit log", s == 200 and r["total"] > 5, (s, r))
# ---- backup / restore
s, _ = call("POST", "/api/v1/backup/ticket", {}, token=S); check("backup ticket is admin only (403)", s == 403, s)
s, r = call("POST", "/api/v1/backup/ticket", {}, token=A); check("backup ticket", s == 200 and "ticket=" in r["url"], (s, r))
s, csv = call("GET", r["url"], raw=True); check("backup download", s == 200 and csv.startswith(b"table,data") and b"\r\nend," in csv, s)
s, _ = call("GET", r["url"]); check("backup ticket is single use (401)", s == 401, s)
s, res = call("POST", "/api/v1/backup/import", csv, token=A); check("backup re-import skips existing", s == 200 and res["totalSkipped"] > 0 and all(t["imported"] == 0 for t in res["tables"] if t["table"] not in ("system_settings", "activity_logs")), (s, res))
s, res = call("POST", "/api/v1/backup/import", csv[:len(csv) // 2], token=A); check("truncated backup rejected (400)", s == 400, (s, res))
s, res = call("POST", "/api/v1/backup/import", b"hello,world", token=A); check("non-backup file rejected (400)", s == 400, (s, res))
s, res = call("POST", "/api/v1/backup/import", csv, token=S); check("backup import is admin only (403)", s == 403, s)

s, _ = call("GET", "/health"); check("health", s == 200, s)

print("\nALL PASSED" if fails == 0 else f"\n{fails} CHECK(S) FAILED")
sys.exit(1 if fails else 0)
