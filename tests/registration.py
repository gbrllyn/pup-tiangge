"""Run with the app connected to a disposable PostgreSQL database.

Pass the app URL as the first argument. Set PGHOST, PGPORT, PGDATABASE,
PGUSER, and the usual PostgreSQL authentication settings for the test owner.
"""
from concurrent.futures import ThreadPoolExecutor
from html.parser import HTMLParser
from http.cookiejar import CookieJar
from subprocess import run
from sys import argv
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import build_opener, HTTPCookieProcessor, HTTPRedirectHandler, Request
from uuid import uuid4
import os

BASE = argv[1].rstrip("/")
PASSWORD = "An example password 52"
PREFIX = "registration-smoke-" + uuid4().hex[:12]
if not os.environ.get("PGDATABASE", "").endswith("_test"):
    raise SystemExit("Use a disposable database whose name ends in _test.")


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class RegistrationInputs(HTMLParser):
    def __init__(self):
        super().__init__()
        self.hidden = {}

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == "input" and attrs.get("type") == "hidden" and attrs.get("name"):
            self.hidden[attrs["name"]] = attrs.get("value", "")


def sql(query):
    return run(["psql", "-X", "-w", "-Atq", "-v", "ON_ERROR_STOP=1", "-c", query],
               check=True, capture_output=True, text=True).stdout.strip()


def client():
    cookies = CookieJar()
    opener = build_opener(HTTPCookieProcessor(cookies), NoRedirect())
    page = RegistrationInputs()
    with opener.open(BASE + "/Account/Register?seller=true", timeout=15) as response:
        page.feed(response.read().decode())
    return page.hidden, next(cookie for cookie in cookies if "Antiforgery" in cookie.name)


def register(email, submission):
    fields, antiforgery_cookie = submission
    form = dict(fields, FirstName="Sample", LastName="Seller", Email=email,
                CategoryId=category, Password=PASSWORD, ConfirmPassword=PASSWORD, AcceptTerms="true")
    request = Request(BASE + "/Account/Register", data=urlencode(form).encode(),
                      headers={"Cookie": f"{antiforgery_cookie.name}={antiforgery_cookie.value}"})
    try:
        response = build_opener(NoRedirect()).open(request, timeout=15)
    except HTTPError as error:
        response = error
    with response:
        return response.status, response.headers, response.read().decode()


def counts(email):
    return sql(f"""
        SELECT count(u.id) || ':' || count(s.id) FROM users u
        LEFT JOIN seller_profiles s ON s.user_id=u.id
        WHERE normalized_email=normalize_account_email('{email}')
    """)


def assert_success(result):
    status, headers, body = result
    assert status == 302 and "/Seller/Apply" in headers.get("Location", ""), (status, body[:500])
    assert any(value.startswith("Tiangge.Session=") for value in headers.get_all("Set-Cookie", []))


category = sql("SELECT min(id) FROM categories")
assert category
email = PREFIX + "@example.test"
assert_success(register(email, client()))
assert counts(email) == "1:1"

status, _, body = register("  " + email.upper() + "  ", client())
assert status == 200 and "An account already uses this email address." in body
assert counts(email) == "1:1"

concurrent_email = PREFIX + "-double@example.test"
submission = client()
with ThreadPoolExecutor(max_workers=2) as pool:
    for result in pool.map(lambda _: register(concurrent_email, submission), range(2)):
        assert_success(result)
assert counts(concurrent_email) == "1:1"

rollback_email = PREFIX + "-rollback@example.test"
trigger = "reject_" + uuid4().hex
sql(f"""
    CREATE FUNCTION {trigger}() RETURNS trigger LANGUAGE plpgsql AS $$
    BEGIN
        IF EXISTS(SELECT 1 FROM users WHERE id=NEW.user_id AND email='{rollback_email}') THEN
            RAISE unique_violation USING MESSAGE='Test seller profile write failure',
                CONSTRAINT='test_seller_profile_constraint';
        END IF;
        RETURN NEW;
    END $$;
    CREATE TRIGGER {trigger} BEFORE INSERT ON seller_profiles
    FOR EACH ROW EXECUTE FUNCTION {trigger}();
""")
try:
    status, _, body = register(rollback_email, client())
    assert status == 500 and "We could not create your account. Please try again." in body
    assert "An account already uses this email address." not in body
    assert counts(rollback_email) == "0:0"
finally:
    sql(f"DROP TRIGGER {trigger} ON seller_profiles; DROP FUNCTION {trigger}();")

assert_success(register(rollback_email, client()))
assert counts(rollback_email) == "1:1"
print("Passed: seller registration, normalized duplicate, concurrent replay, and transaction rollback/retry.")
