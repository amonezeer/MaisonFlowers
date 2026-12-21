"""Integration smoke test against a local Production server using token test-token.

Run with: python tests/api_smoke.py (server on localhost:5009).
Uses isolated synthetic Telegram identities and deletes the records it creates.
"""
import hashlib
import hmac
import json
import time
import urllib.error
import urllib.parse
import urllib.request

BASE = "http://localhost:5009"
TOKEN = "test-token"


def auth(user_id, age=0):
    values = {"auth_date": str(int(time.time()) - age), "user": json.dumps({"id": user_id, "first_name": "Test"}, separators=(",", ":"))}
    check = "\n".join(f"{k}={v}" for k, v in sorted(values.items()))
    secret = hmac.new(b"WebAppData", TOKEN.encode(), hashlib.sha256).digest()
    values["hash"] = hmac.new(secret, check.encode(), hashlib.sha256).hexdigest()
    return urllib.parse.urlencode(values)


def call(path, method="GET", body=None, identity=None):
    headers = {"Content-Type": "application/json"}
    if identity is not None:
        headers["X-Telegram-Init-Data"] = identity
    request = urllib.request.Request(BASE + path, method=method, headers=headers, data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(request) as response:
            content = response.read()
            return response.status, json.loads(content) if content else None
    except urllib.error.HTTPError as error:
        return error.code, None


owner, other = auth(987654321), auth(987654322)
assert call("/api/data")[0] == 401, "Production must reject missing Telegram authentication even with ALLOW_DEV_AUTH"
assert call("/api/data", identity=auth(987654321, 90000))[0] == 401, "Expired authentication must be rejected"
assert call("/api/data", identity=owner + "x")[0] == 401, "Modified authentication must be rejected"
status, order = call("/api/orders", "POST", {"title": "Smoke test", "date": "2026-12-10", "time": "15:30", "price": 5000, "cost": 2400, "status": "done"}, owner)
assert status == 200
order_id = order["id"]
expense_id = None
bouquet_id = None
sold_order_id = None
try:
    assert call("/api/orders", "POST", {"title": "Invalid", "date": "2026-12-10", "price": -1, "cost": 0, "status": "done"}, owner)[0] == 400
    assert call("/api/payments", "POST", {"orderId": order_id, "amount": 2000, "date": "2026-12-10"}, other)[0] == 404
    assert call("/api/payments", "POST", {"orderId": order_id, "amount": 2000, "date": "2026-12-10"}, owner)[0] == 200
    status, expense = call("/api/expenses", "POST", {"title": "Test", "category": "Аренда", "amount": 300, "date": "2026-12-10", "kind": "overhead"}, owner)
    assert status == 200
    expense_id = expense["id"]
    status, data = call("/api/data", identity=owner)
    assert status == 200 and any(o["id"] == order_id for o in data["orders"])
    saved_order = next(o for o in data["orders"] if o["id"] == order_id)
    assert saved_order["time"] == "15:30", "Delivery time should survive saving"
    assert saved_order["price"] == saved_order["basePrice"] == 5000
    assert not saved_order["packaging"] and saved_order["deliveryMethod"] is None
    assert any(p["orderId"] == order_id and p["amount"] == 2000 for p in data["payments"])
    assert any(e["id"] == expense_id for e in data["expenses"])
    assert all(o["id"] != order_id for o in call("/api/data", identity=other)[1]["orders"])
    assert call(f"/api/orders/{order_id}", "DELETE", identity=other)[0] == 404

    taxi_order = {**saved_order, "packaging": True, "deliveryMethod": "taxi"}
    for invalid_fee in (None, -1, 125.555):
        assert call("/api/orders", "POST", {**taxi_order, "taxiFee": invalid_fee}, owner)[0] == 400
    assert call("/api/orders", "POST", {**taxi_order, "taxiFee": 125.50}, owner)[0] == 200
    saved_order = next(o for o in call("/api/data", identity=owner)[1]["orders"] if o["id"] == order_id)
    assert saved_order["basePrice"] == 5000 and saved_order["price"] == 5275.50
    assert saved_order["packaging"] and saved_order["packagingFee"] == 150
    assert saved_order["deliveryMethod"] == "taxi" and saved_order["taxiFee"] == 125.50
    assert call("/api/orders", "POST", saved_order, owner)[0] == 200
    updated = call("/api/data", identity=owner)[1]
    assert next(o for o in updated["orders"] if o["id"] == order_id)["price"] == 5275.50
    assert sum(p["amount"] for p in updated["payments"] if p["orderId"] == order_id) == 2000
    assert call("/api/orders", "POST", {**saved_order, "deliveryMethod": "pickup"}, owner)[0] == 200
    saved_order = next(o for o in call("/api/data", identity=owner)[1]["orders"] if o["id"] == order_id)
    assert saved_order["price"] == 5150 and saved_order["taxiFee"] == 0
    assert call("/api/orders", "POST", {**saved_order, "packaging": False}, owner)[0] == 200
    saved_order = next(o for o in call("/api/data", identity=owner)[1]["orders"] if o["id"] == order_id)
    assert saved_order["price"] == 5000 and saved_order["packagingFee"] == 0

    bouquet = {"title": "Showcase smoke test", "price": 5000, "cost": 2400, "photo": "data:image/jpeg;base64,/9j/2Q=="}
    assert call("/api/showcase", "POST", {**bouquet, "photo": "bad"}, owner)[0] == 400
    assert call("/api/showcase", "POST", {**bouquet, "price": 0.001}, owner)[0] == 400
    status, created = call("/api/showcase", "POST", bouquet, owner)
    assert status == 200
    bouquet_id = created["id"]
    assert any(b["id"] == bouquet_id for b in call("/api/data", identity=owner)[1]["showcase"])
    assert all(b["id"] != bouquet_id for b in call("/api/data", identity=other)[1]["showcase"])
    assert call("/api/showcase", "POST", {**bouquet, "id": bouquet_id}, other)[0] == 404
    assert call(f"/api/showcase/{bouquet_id}/sell", "POST", {"date": "2026-12-10"}, other)[0] == 404
    assert call(f"/api/showcase/{bouquet_id}/sell", "POST", {"date": "2026-12-10"}, owner)[0] == 204
    assert call(f"/api/showcase/{bouquet_id}/sell", "POST", {"date": "2026-12-10"}, owner)[0] == 404
    result = call("/api/data", identity=owner)[1]
    assert all(b["id"] != bouquet_id for b in result["showcase"])
    sold = [o for o in result["orders"] if o["title"] == bouquet["title"]]
    assert len(sold) == 1
    sold_order_id = sold[0]["id"]
    assert sold[0]["status"] == "done" and sold[0]["date"] == "2026-12-10"
    assert sold[0]["price"] == 5000 and sold[0]["cost"] == 2400
    assert sum(p["amount"] for p in result["payments"] if p["orderId"] == sold_order_id) == 5000
    print("API smoke test passed: authentication, isolation, validation, orders, payments, expenses")
finally:
    call(f"/api/orders/{order_id}", "DELETE", identity=owner)
    if bouquet_id:
        call(f"/api/showcase/{bouquet_id}", "DELETE", identity=owner)
    if sold_order_id:
        call(f"/api/orders/{sold_order_id}", "DELETE", identity=owner)
    if expense_id:
        call(f"/api/expenses/{expense_id}", "DELETE", identity=owner)
