"""Run only against a disposable local app (QA_PORT defaults to 5010). Changes schedules and QR images."""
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
other.login("bea.lim@pup-tiangge.test", "Seller@12345")
seller.post("/Seller/Apply", {}, upload=("Permit", "permit.pdf", "application/pdf", b"%PDF-" + bytes(6*1024**2)),
            contains="Maximum size is 5 MB.")
webp = b"RIFF" + bytes(4) + b"WEBPVP8 "
for filename in ("permit.webp", "renamed.jpg"):
    seller.post("/Seller/Apply", {}, upload=("Permit", filename, "image/webp", webp),
                contains="Choose a PDF, JPG, or PNG file.")
print("A-10 and permit format checks passed")
note = uuid.uuid4().hex
schedule = dict(StartTime="00:01", EndTime="22:00", Status="available", Location=note)
path = "/Seller/Schedule"
seller.get(path, contains='<option value="" hidden></option>')
seller.post(path, schedule, contains="Selling area is required.")
seller.post(path, dict(schedule, AreaId=999999), contains="This selling area is unavailable.")
result = seller.post(path, dict(schedule, AreaId=2), contains="Schedule published")[0]
edit = re.findall(r'href="(/Seller/Schedule/\d+)">Main gate', result)[-1]
assert note in guest.get("/marketplace?full=true&tab=schedules&area=2")
assert note not in guest.get("/marketplace?full=true&tab=schedules&area=1")
for status in ("available", "scheduled"):
    seller.post(edit, dict(schedule, AreaId=2, Status=status), contains="Schedule updated")
    available = status == "available"
    assert ("Main gate" in guest.get("/marketplace?full=true").split("Selling today on campus")[1].split("</section>")[0]) == available
    assert ("Selling today" in guest.get("/Home/Seller/3")) == available
    assert ("Selling today" in guest.get("/marketplace?full=true&tab=sellers&q=Nilo")) == available
seller.post(edit, dict(schedule, AreaId=1, Status="cancelled"), contains="Schedule updated")
print("B-07 C-05 C-06 passed")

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
