"""005E 大檔匯出的合成 Log 與核對。

large.py write <筆數> <log 路徑>    寫出單一 Log，時間遞增，每 1,000 筆有一筆缺少耗時
large.py check <筆數> <匯出檔>...  以標準函式庫讀回 Clio 匯出的預設欄位，核對筆數、順序與內容
"""
import csv
import json
import re
import sys
import zipfile
from datetime import datetime, timedelta

START = datetime(2026, 8, 1)
AGENT = "Mozilla/5.0+(Windows+NT+10.0;+Win64;+x64)+AppleWebKit/537.36+(KHTML,+like+Gecko)+Chrome/143.0.0.0+Safari/537.36"


def values(n):
    """第 n 筆的時間、路徑、狀態、耗時與送出位元組。"""
    return START + timedelta(seconds=n // 20), f"/api/orders/{n % 20000}", 500 if n % 50 == 0 else 200, None if n % 1000 == 0 else n % 900, n * 1000003


def write(total, path):
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write("#Fields: date time cs-method cs-uri-stem cs-uri-query c-ip cs(User-Agent) sc-status time-taken sc-bytes\n")
        for n in range(total):
            time, uri, status, taken, sent = values(n)
            file.write(f"{time:%Y-%m-%d %H:%M:%S} GET {uri} id={n} 192.0.2.{n % 250} {AGENT} {status} {'-' if taken is None else taken} {sent}\n")


def rows(path):
    """行號、時間、路徑、狀態、耗時、送出位元組，皆為文字，缺值為空字串。"""
    names = ["line_number", "time_utc", "uri_stem", "status", "time_taken_ms", "bytes_sent"]
    if path.endswith(".csv"):
        with open(path, encoding="utf-8-sig", newline="") as file:
            for row in csv.DictReader(file):
                yield [row[name] for name in names]
    elif path.endswith(".json"):
        with open(path, encoding="utf-8") as file:
            for line in file:
                if line[0] == "{":
                    row = json.loads(line.rstrip("\n,"))
                    yield ["" if row[name] is None else str(row[name]) for name in names]
    else:
        cell = re.compile(rb'<c r="([A-Z]+)\d+"[^>]*>(?:<is><t[^>]*>(.*?)</t></is>|<v>(.*?)</v>)</c>')
        with zipfile.ZipFile(path) as package:
            for sheet in sorted((n for n in package.namelist() if "/worksheets/" in n), key=lambda n: int(re.search(r"(\d+)\.xml", n)[1])):
                columns, rest = None, b""
                with package.open(sheet) as file:
                    while block := file.read(1 << 20):
                        *parts, rest = (rest + block).split(b"</row>")
                        for part in parts:
                            found = {m[1]: (m[2] if m[2] is not None else m[3]).decode() for m in cell.finditer(part)}
                            if columns is None:
                                columns = {name: letters for letters, name in found.items()}
                            else:
                                yield [found.get(columns[name], "") for name in names]


def check(total, path):
    count = 0
    for n, row in zip(range(total), rows(path), strict=True):
        time, uri, status, taken, sent = values(n)
        want = [str(n + 2), f"{time:%Y-%m-%dT%H:%M:%S}.0000000Z", uri, str(status), "" if taken is None else str(taken), str(sent)]
        assert row == want, (n, row, want)
        count += 1
    print(f"{path}：{count:,} 列全部相符")


if sys.argv[1] == "write":
    write(int(sys.argv[2]), sys.argv[3])
else:
    for name in sys.argv[3:]:
        check(int(sys.argv[2]), name)
