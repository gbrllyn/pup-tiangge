"""Run only against a disposable local app (QA_PORT defaults to 5010). Changes schedules and QR images."""
import datetime as dt
import html
import http.cookiejar
import os
import re
import urllib.error
import urllib.parse
import urllib.request
import uuid

base = "http://127.0.0.1:" + str(int(os.getenv("QA_PORT", "5010")))

class Browser:
    def __init__(self):
        self.open = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    def get(self, path, status=200, contains=None):
        return self.request(path, status=status, contains=contains)[0]
    def request(self, path, data=None, headers=None, status=200, contains=None):
        request = urllib.request.Request(base + path, data=data, headers=headers or {})
        try:
            response = self.open.open(request, timeout=10)
        except urllib.error.HTTPError as error:
            response = error
        body = response.read()
        text = body.decode("utf-8", errors="replace")
        assert response.code == status, (path, response.code, status, text[:2500])
        assert contains is None or contains in text, (path, contains, re.sub(r"<[^>]+>", "", text)[-2300:])
        return text, response.url, body
    def post(self, path, fields, page=None, upload=None, status=200, contains=None):
        source = self.get(page or path)
        token = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', source)
        assert token, ("Missing anti-forgery field", page or path)
        fields = {"__RequestVerificationToken": html.unescape(token[1]), **fields}
        if upload is None:
            return self.request(path, urllib.parse.urlencode(fields, doseq=True).encode(), status=status, contains=contains)
        boundary = uuid.uuid4().hex
        bits = [f'--{boundary}\r\nContent-Disposition: form-data; name="{key}"\r\n\r\n{value}\r\n'.encode()
                for key, value in fields.items()]
        name, filename, mime, content = upload
        bits.extend([f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"; filename="{filename}"\r\nContent-Type: {mime}\r\n\r\n'.encode(),
                     content, f'\r\n--{boundary}--\r\n'.encode()])
        return self.request(path, b"".join(bits), {"Content-Type": "multipart/form-data; boundary=" + boundary},
                            status=status, contains=contains)
    def login(self, email, password, contains=None):
        self.post("/Account/Login", {"Email": email, "Password": password}, contains=contains)

seller, buyer, other, guest = (Browser() for _ in range(4))
seller.login("nilo.santos@pup-tiangge.test", "Seller@12345")
buyer.login("marvin.bautista@pup-tiangge.test", "Buyer@12345")
other.login("paolo.cruz@pup-tiangge.test", "Seller@12345")
seller.post("/Seller/Apply", {}, upload=("Permit", "permit.pdf", "application/pdf", b"%PDF-" + bytes(6*1024**2)),
            contains="Maximum size is 5 MB.")
webp = b"RIFF" + bytes(4) + b"WEBPVP8 "
for filename in ("permit.webp", "renamed.jpg"):
    seller.post("/Seller/Apply", {}, upload=("Permit", filename, "image/webp", webp),
                contains="Choose a PDF, JPG, or PNG file.")
print("A-10 and permit format checks passed")
already_available = "Selling today" in guest.get("/Home/Seller/3")
note = uuid.uuid4().hex
schedule = dict(StartTime="00:01", EndTime="22:00", Announcement=note)
path = "/Seller/Schedule"
form = seller.get(path)
assert 'name="AreaId"' not in form and 'name="Location"' not in form
manila = dt.timezone(dt.timedelta(hours=8))
today = dt.datetime.now(manila).date()
tomorrow = today + dt.timedelta(days=1)
result = seller.post(path, dict(schedule, SellDate=tomorrow.isoformat()), contains="Schedule published")[0]
edit = max(re.findall(r'href="(/Seller/Schedule/\d+)">Lagoon', result), key=lambda url: int(url.split("/")[-1]))
home = "/Home/BrowseResults"
future = guest.get(home)
assert note in future and "Upcoming" in future.split(note, 1)[1].split("</a>", 1)[0]
assert note in guest.get("/marketplace?full=true")
schedule["SellDate"] = today.isoformat()
assert note in guest.get("/marketplace?full=true&tab=schedules")
for status in ("available", "scheduled", "finished", "cancelled"):
    seller.post(edit, dict(schedule, AreaId=2, Status=status), contains="Schedule updated")
    html_body = guest.get(home)
    assert (note in html_body) == (status in ("available", "scheduled"))
    if note in html_body:
        card = html_body.split(note)[0].rsplit('<a class="product-card card schedule-card"', 1)
        assert len(card) == 2 and 'class="product-picture"' in card[1]
        assert '/Home/Seller/3#schedule' in card[1] and 'class="price"' in card[1]
        badge = html_body.split(note, 1)[1].split("</a>", 1)[0]
        assert ("Selling today!" if status == "scheduled" else "Available") in badge
    assert ("Selling today" in guest.get("/Home/Seller/3").split('<section id="schedule">')[0]) == (already_available or status == "available")
    assert ("Selling today" in guest.get("/marketplace?full=true&tab=sellers&q=Nilo")) == (already_available or status == "available")
print("Automatic Lagoon location and Home schedules passed")

def qr(fields, message, payload=None):
    upload = ("image", "qr.png", "image/png", payload) if payload else None
    seller.post("/Seller/Qr", fields, page="/Seller/Store", upload=upload, contains=message)

png = b"\x89PNG\r\n\x1a\n" + bytes(32)
confirmed = {"confirmed": "true"}
qr({"remove":"true"}, "Payment QR removed")
buyer.get("/Home/Qr/3", contains="No QR available")
qr({}, "Please confirm that this QR code is yours.", png)
qr(confirmed, "Please upload a JPG or PNG image under 2 MB.", png + bytes(2*1024**2))
for content in (png, png + b"new"):
    qr(confirmed, "Payment QR saved", content)
    page = buyer.get("/Home/Qr/3")
    assert page.index("Payments happen outside") < page.index("qr-image")
    assert "Confirm the recipient" in page and "Report a problem" in page
    assert buyer.request("/Media/Qr/3")[2] == content
buyer.get("/Home/Report/3")
guest.get("/Media/Qr/3", contains="Log in")
other.post("/Seller/Qr/3", {"remove":"true"}, page="/Seller/Store")
buyer.post("/Seller/Qr/3", {"remove":"true"}, page="/Home/Report/3", status=403)
assert buyer.request("/Media/Qr/3")[2] == content
print("D-01 D-02 D-06 D-07 D-08 and QR ownership passed")
