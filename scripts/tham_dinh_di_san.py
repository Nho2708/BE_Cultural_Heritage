"""Đưa di sản qua đủ quy trình thẩm định bằng API, dùng cho dữ liệu demo và các script smoke trên CSDL tạm.

Một quản trị nộp, quản trị thứ hai ghi kết quả từng sự kiện và duyệt chuyên môn, quản trị thứ ba duyệt bản quyền, rồi cấp phép dạy cả ba cấp. Đây là dữ liệu thử:
người thẩm định và đơn vị ghi rõ là demo, không phải kết quả thẩm định thật của chuyên gia. Không chạy trên máy chủ thật.

Chạy riêng: BASE=... ADMIN_PASSWORD=... python scripts/tham_dinh_di_san.py <mã di sản> [...]
Biến môi trường: ADMIN_LOGIN (người nộp, mặc định admin.nho), REVIEWER_LOGIN (thẩm định chuyên môn, mặc định admin.thamdinh),
COPYRIGHT_LOGIN (thẩm định bản quyền, mặc định admin.banquyen). Ba tài khoản phải khác nhau và dùng chung mật khẩu seed.
Mã thoát 0 khi mọi di sản đã đạt thẩm định.
"""
import json
import os
import sys
import urllib.error
import urllib.request

REVIEWER_NAME = "Người thẩm định demo"
REVIEWER_UNIT = "Dữ liệu demo, chưa phải thẩm định thật"


def request(method, path, body=None, token=None):
    base = os.environ.get("BASE", "http://localhost:5080").rstrip("/")
    headers = {"Accept": "application/json", "Content-Type": "application/json; charset=utf-8"}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None if body is None else json.dumps(body, ensure_ascii=False).encode("utf-8")
    try:
        with urllib.request.urlopen(urllib.request.Request(base + "/api/v1" + path, data=data, headers=headers, method=method), timeout=60) as r:
            status, raw = r.status, r.read()
    except urllib.error.HTTPError as e:
        status, raw = e.code, e.read()
    payload = json.loads(raw.decode("utf-8")) if raw else {}
    if status >= 400:
        raise RuntimeError(f"{method} {path}: {status} {payload.get('message')}")
    return payload.get("data")


def login(name):
    return request("POST", "/auth/login", {"emailOrUsername": name, "password": os.environ["ADMIN_PASSWORD"]})["accessToken"]


def approve(heritage_id, author, reviewer, copyright_reviewer):
    root = f"/admin/heritages/{heritage_id}"
    request("POST", root + "/review/submit", token=author)
    detail = request("GET", root, token=reviewer)
    sources = [r["id"] for r in detail["references"]][:1]
    for phase in detail["timelines"]:
        for event in phase["events"]:
            request("POST", f"/admin/events/{event['id']}/verifications",
                    {"reviewerName": REVIEWER_NAME, "result": "CONFIRMED", "note": REVIEWER_UNIT, "referenceIds": sources}, reviewer)
    for kind, token in (("EXPERT", reviewer), ("COPYRIGHT", copyright_reviewer)):
        request("POST", root + "/review/decisions", {"kind": kind, "decision": "APPROVED", "reviewerUnit": REVIEWER_UNIT}, token)
    request("PUT", root + "/teaching-levels", {"levels": [1, 2, 3]}, author)


def main():
    author = login(os.environ.get("ADMIN_LOGIN", "admin.nho"))
    reviewer = login(os.environ.get("REVIEWER_LOGIN", "admin.thamdinh"))
    copyright_reviewer = login(os.environ.get("COPYRIGHT_LOGIN", "admin.banquyen"))
    for heritage_id in sys.argv[1:]:
        try:
            approve(int(heritage_id), author, reviewer, copyright_reviewer)
        except RuntimeError as error:
            sys.exit(str(error))


if __name__ == "__main__":
    main()
