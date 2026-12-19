"""Run once on a fresh local 002_seed database ending in _test.
Set PGHOST, PGPORT, PGUSER, PGDATABASE for psql and pass the matching
running app URL, e.g. python tests/pathways.py http://127.0.0.1:5297.
Mutates accounts, listings, permits, reviews and reports.
"""
import os
import re
import sys
import time
import zlib
from html import unescape
from http.cookiejar import CookieJar
from subprocess import run
from urllib.error import HTTPError
from urllib.parse import urlencode, urlsplit
from urllib.request import build_opener, HTTPCookieProcessor, Request

base = sys.argv[1].rstrip("/")
local = ("127.0.0.1", "localhost")
if (urlsplit(base).hostname not in local or os.environ.get("PGHOST") not in local
        or not os.environ.get("PGDATABASE", "").endswith("_test")):
    sys.exit("Use a local disposable _test database and local app.")


def sql(query):
    return run(["psql", "-XwAtq", "-v", "ON_ERROR_STOP=1", "-c", query],
               check=True, stdout=-1, text=True).stdout.strip()


def request(client, path, fields=None, file=None):
    headers = {}
    data = None
    if fields is not None:
        if file:
            name, mime, payload = file
            headers["Content-Type"] = "multipart/form-data; boundary=testboundary"
            data = b"".join(f'--testboundary\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode()
                            for k, v in fields.items())
            data += (f'--testboundary\r\nContent-Disposition: form-data; name="image"; filename="{name}"\r\n'
                     f'Content-Type: {mime}\r\n\r\n').encode() + payload + b"\r\n--testboundary--\r\n"
        else:
            data = urlencode(fields).encode()
    try:
        response = client.open(Request(base + path, data, headers), timeout=20)
    except HTTPError as error:
        response = error
    with response:
        body = unescape(response.read().decode())
        if response.code >= 500:
            raise RuntimeError((path, response.code, body[:450]))
        return response.code, urlsplit(response.url).path, body


def post(client, path, file=None, **fields):
    page = request(client, "/Account" if path != "/Account/Login" else path)[2]
    fields["__RequestVerificationToken"] = re.search(
        r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)[1]
    return request(client, path, fields, file)


def login(name, password="Buyer@12345", refused=False):
    client = build_opener(HTTPCookieProcessor(CookieJar()))
    code, path, body = post(client, "/Account/Login", Email=name+"@pup-tiangge.test", Password=password)
    assert code == 200 and (path == "/Account/Login") == refused, (name, code, path)
    if refused:
        assert "Check your email and password and try again." in body
    return client


failures = []


def check(case, ok, detail):
    print(case, "PASS" if ok else "FAIL", detail, flush=True)
    if not ok:
        failures.append(case)


def missing(path):
    return request(guest, path)[0] == 404


guest = build_opener()
admin = login("admin", "Admin@12345")
seller = login("nilo.santos", "Seller@12345")
buyer = login("marvin.bautista")
pending = login("bea.lim")
rejected = login("rico.mendoza")
expired = login("ria.gomez", "Seller@12345")
login("gino.ramos", refused=True)
check("P-06", True, "generic credentials message")
for case, client, target in [
    ("P-01", buyer, "/Seller"), ("P-01", buyer, "/Seller/Products"),
    ("P-02", buyer, "/Admin"), ("P-03", seller, "/Admin"),
    ("P-04", guest, "/Seller"), ("P-04", guest, "/Admin")]:
    code, path, body = request(client, target)
    ok = path == "/Account/Login" if client is guest else (
        code == 403 or (path == "/Seller/Application" and "My application" in body))
    check(case, ok, (target, code, path, "My application" in body))

schedule = dict(StartTime="08:00", EndTime="10:00", SellDate=sql("select current_date+2"))
product = dict(Name="Test listing", CategoryId=1, Price=30, Description="Test", Availability="available")
search = "/Home/BrowseResults?tab=products&q=Denim"
assert "Vintage Denim Jacket" in request(guest, search)[2]
assert not missing("/Home/Product/6")
sql("update permits set valid_until=current_date-1 where application_id=4;"
    "update permits set valid_from=current_date-1 where application_id=3")
check("A-17", "Vintage Denim Jacket" not in request(guest, search)[2], "repeat public search")
check("A-17", missing("/Home/Product/6") and missing("/Home/Seller/7")
      and sql("select count(*) from public_schedules where seller_id=7") == "0", "expired with pending renewal")
for client in (pending, rejected, expired):
    for target, fields in (("/Seller/Product", product), ("/Seller/Schedule", schedule)):
        code, path, body = post(client, target, **fields)
        ok = "An approved and currently valid permit is required." in body if client is expired else code == 403
        check("A-17", ok, (target, code, path, "permit is required" in body))
assert sql("select count(*) from products where name='Test listing'") == "0"
assert sql("select count(*) from schedules where seller_id=7 and sell_date=current_date+2 and start_time='08:00'") == "0"
post(admin, "/Admin/Application/3", decision="verified")
check("A-17", sql("select status from seller_applications where id=3") == "verified"
      and request(guest, "/Home/Product/6")[0] == 200
      and "Vintage Denim Jacket" in request(guest, search)[2], "approved renewal")


def chunk(kind, data):
    return len(data).to_bytes(4, "big") + kind + data + zlib.crc32(kind+data).to_bytes(4, "big")


# Valid 1024x1024 RGB PNG with uncompressed scanlines.
png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", b"\0\0\4\0"*2 + b"\10\2\0\0\0")
       + chunk(b"IDAT", zlib.compress(bytes(3073*1024), 0)) + chunk(b"IEND", b""))
small = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", b"\0\0\0\1"*2 + b"\10\2\0\0\0")
         + chunk(b"IDAT", zlib.compress(bytes(4))) + chunk(b"IEND", b""))
assert "Payment QR saved." in post(seller, "/Seller/Qr", ("good.png", "image/png", small), confirmed="true")[2]
qr = "select image_url from qr_codes where seller_id=3"
original = sql(qr)
files = [("bad.pdf", "application/pdf", b"%PDF-1.4\n%%EOF"), ("big.png", "image/png", png)]
for size in (9, 13):
    files.append((f"{size}MB.png", "image/png", png[:-12] + chunk(b"paDd", bytes((size-3)*1024**2)) + png[-12:]))
files.append(("boundary.png", "image/png", small[:-12] + chunk(b"paDd", bytes(2*1024**2-len(small)-12)) + small[-12:]))
for file in files:
    code, path, body = post(seller, "/Seller/Qr", file, confirmed="true")
    check("D-07", code == 200 and '<p class="toast-message">Please upload a JPG or PNG image under 2 MB.</p>' in body
          and sql(qr) == original, (file[0], code, path))

save = "/Home/SaveProductReview/"
fragment = "/Home/ProductReviews/"
assert sql("select count(*) from confirmed_transactions where buyer_id=9") == "0"
summary = "select average_rating,review_count from seller_rating_summary where seller_id=3"
assert sql(summary) == "5.0|2"
body = post(pending, save+"1", Rating=2, Comment="Pathways feedback")[2]
review = "select id from product_reviews where user_id=9 and product_id=1"
rid = sql(review)
check("E-05", rid and "Review published." in body and "Pathways feedback" in request(guest, fragment+"1")[2], rid)
profile = request(guest, "/Home/Seller/3")[2]
check("E-04", sql(summary) == "4.0|3" and "4.0 (3 reviews)" in profile, sql(summary))
assert "Bea L." in profile and "Pathways feedback" in profile
assert "Bea L." in request(guest, fragment+"1")[2]
public = profile + request(guest, fragment+"1")[2] + request(guest, "/Home/Product/1")[2]
private = sql("select email from users union select password_hash from users union select permit_number from permits union select file_url from permits")
assert request(guest, "/Media/Permit/1")[1] == "/Account/Login"
check("P-05", "Bea L." in public and "Bea Lim" not in public and not any(v in public for v in private.splitlines() if v)
      and "/Media/Permit" not in public, re.findall("Bea L[^<]*", public)[:3])
body = post(pending, save+"1", Rating=5)[2]
check("E-06", "You already reviewed this product" in body and sql(review) == rid
      and sql("select rating from product_reviews where id="+rid) == "2", "duplicate")
post(pending, save+"2", Rating=1, IsAnonymous="true")
anon = request(guest, fragment+"2")[2]
check("E-06", sql("select count(*) from product_reviews where user_id=9") == "2", "another product")
assert "Anonymous</strong>" in request(guest, "/Home/Seller/3")[2]
check("E-09", "<strong>Anonymous</strong>" in anon and "Bea" not in anon and "Bea Lim" not in request(guest, "/Home/Seller/3")[2], "guest fragment")
for stars in (3, 4, 5):
    post(pending, save+"1", Rating=stars, ReviewId=rid)
    check("E-04", sql("select rating from product_reviews where id="+rid) == str(stars)
          and sql(summary) == {3: "3.5|4", 4: "3.8|4", 5: "4.0|4"}[stars], (stars, sql(summary)))
for invalid in (0, 6):
    body = post(pending, save+"3", Rating=invalid)[2]
    check("E-04", "Choose a rating from 1 to 5 stars." in body and not sql(review.replace("product_id=1", "product_id=3")), invalid)
body = post(pending, save+"3", Comment="No stars")[2]
check("E-07", "Choose a star rating." in body and not sql(review.replace("product_id=1", "product_id=3")), "missing rating")
body = post(seller, save+"3", Rating=5)[2]
check("E-08", not sql("select id from product_reviews where user_id=2 and product_id=3")
      and "You can review other sellers' products." in body, "own product")

for action, status, extra in [("resolve", "resolved", {}), ("dismiss", "dismissed", {"ProductId": 1})]:
    fields = dict(SellerId=3, Category="other", **extra)
    before = sql("select count(*) from reports")
    body = post(buyer, "/Home/Report", Reason="", **fields)[2]
    check("E-10", "The Reason field is required." in body and sql("select count(*) from reports") == before, "blank")
    reason = "QA "+action
    body = post(buyer, "/Home/Report", Reason=reason, **fields)[2]
    report = sql(f"select id from reports where reason='{reason}' and reporter_id=5 and seller_id=3")
    check("E-10", report and "Report submitted for review." in body, report)
    post(admin, "/Admin/Report/"+report, decision=action, note="QA decision")
    result = sql(f"select status,action from reports r join admin_logs l on l.target_id=r.id "
                 f"where r.id={report} and target_type='report' and admin_id=1")
    check("E-11", result == status+"|"+action+"_report", result)

search = "/Home/BrowseResults?tab=products&q=Siopao"
assert "Siopao Asado" in request(guest, search)[2]
assert not missing("/Home/Product/4")
post(admin, "/Admin/Moderate/4", section="products", hide="true")
check("E-12", "Siopao Asado" not in request(guest, search)[2], "repeat public search")
check("E-12", missing("/Home/Product/4") and sql("select is_hidden from products where id=4") == "t"
      and "Siopao Asado" not in request(guest, "/Home/Seller/3")[2], "hidden product")
assert "Pathways feedback" not in request(guest, fragment+"1")[2]  # edits omitted feedback
post(admin, "/Home/ModerateProductReview/2", reviewId=sql(review.replace("product_id=1", "product_id=2")))
assert sql(summary) == "5.0|3"
check("E-12", "Anonymous</strong>" not in request(guest, fragment+"2")[2]
      and not sql(review.replace("product_id=1", "product_id=2")), "product review removed")

assert "Check my page for cheap deals!" in request(guest, "/Home/Seller/7")[2]
post(admin, "/Admin/Report/1", decision="hide_review", note="QA hide spam")
check("E-12", sql("select status from reviews where id=4") == "hidden"
      and "Check my page for cheap deals!" not in request(guest, "/Home/Seller/7")[2], "historical review hidden")

post(buyer, "/Home/Follow/8", follow="true")
assert sql("select count(*) from follows where user_id=5 and seller_id=8") == "1"
other = login("paolo.cruz", "Seller@12345")
post(other, "/Seller/Schedule", **schedule, Announcement="QA booth")
sid = sql("select id from schedules where seller_id=8 and announcement_text='QA booth'")
assert sid
notices = "select count(*) from notifications where user_id=5 and type='schedule_changed'"
before = int(sql(notices))
post(other, "/Seller/Schedule/"+sid, **schedule, Announcement="QA changed")
for _ in range(20):
    if int(sql(notices)) > before:
        break
    time.sleep(1)
check("E-14", int(sql(notices)) > before and "A seller you follow updated a selling schedule." in request(buyer, "/Account")[2]
      and sql("select announcement_text from schedules where id="+sid) == "QA changed", sid)

post(admin, "/Admin/UserStatus/6", suspend="true")
login("lea.garcia", refused=True)
check("E-13", sql("select status from users where id=6") == "suspended" and
      sql("select count(*) from admin_logs where action='suspend_user' and admin_id=1 and target_id=6") == "1", "suspended")
assert request(buyer, "/Account")[1] == "/Account"
assert request(buyer, "/Seller/Application")[0] == 200
post(admin, "/Admin/EditUser/5", FirstName="Marvin", LastName="Bautista",
     Email="marvin.bautista@pup-tiangge.test", NewPassword="Changed-test-528!")
path = request(buyer, "/Account")[1]
check("P-07", path == "/Account/Login", path)
login("marvin.bautista", refused=True)
login("marvin.bautista", "Changed-test-528!")
if failures:
    sys.exit("Failed: "+str(failures))

