"""以 Python 標準函式庫讀回 measure.cs 的輸出，逐列核對位置、型別與全部欄位。用法：verify.py <筆數> <檔案>"""
import csv
import json
import re
import sys
import xml.etree.ElementTree as ET
import zipfile
from datetime import datetime, timedelta

total, path = int(sys.argv[1]), sys.argv[2]
start = datetime(2026, 8, 1)
NAMES = ("source_id environment host site file_name line_number time_utc method uri_stem status sub_status win32_status "
         "time_taken_ms bytes_sent bytes_received peer_ip source_ip origin_evidence origin_unknown_reason device_state "
         "browser operating_system device_kind referer_state referer_site").split()


def expected(n):
    source, k = n % 8, n // 8
    time = None if n % 100 == 7 else (start + timedelta(milliseconds=n // 3)).strftime("%Y-%m-%dT%H:%M:%S.%f") + "0Z"
    ip = f"192.0.2.{n % 250}"
    return [source + 1, "P", f"WEB{source % 4}", f"S{source}", f"{source}.log", k + 2, time, "GET", f"/api/orders/{n % 20000}" + ("/中文😀" if n % 7 == 0 else ""),
            500 if n % 50 == 0 else 200, 0, 0, None if n % 20 == 0 else n % 1000, n * 1000003, n % 700, ip, ip,
            "direct_peer", None, "known", "Chrome", "Windows", "desktop", "not_derived", None]


MAIN = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"


def xlsx_rows():
    """逐張工作表串流讀取。數值儲存格轉為 int，文字維持 str，沒有儲存格為 None。"""
    escaped = re.compile("_x([0-9A-Fa-f]{4})_")
    with zipfile.ZipFile(path) as package:
        assert package.testzip() is None
        sheets = sorted((n for n in package.namelist() if "/worksheets/" in n), key=lambda n: int(re.search(r"(\d+)\.xml", n)[1]))
        assert len(sheets) == max(1, -(-total // 1048575)), sheets
        for sheet in sheets:
            header = True
            with package.open(sheet) as file:
                events = ET.iterparse(file, events=("start", "end"))
                data = None
                for event, element in events:
                    if event == "start":
                        data = element if element.tag == MAIN + "sheetData" else data
                        continue
                    if element.tag != MAIN + "row":
                        continue
                    row = [None] * len(NAMES)
                    for cell in element:
                        reference = cell.get("r")
                        letters = reference.rstrip("0123456789")
                        assert reference[len(letters):] == element.get("r")
                        column = 0
                        for letter in letters:
                            column = column * 26 + ord(letter) - 64
                        if cell.get("t") == "inlineStr":
                            row[column - 1] = escaped.sub(lambda m: chr(int(m[1], 16)), cell[0][0].text or "")
                        else:
                            row[column - 1] = int(cell[0].text)
                    data.clear()
                    if header:
                        assert row == NAMES
                        header = False
                    else:
                        yield row


def rows():
    if path.endswith(".xlsx"):
        yield from xlsx_rows()
    elif path.endswith(".csv"):
        with open(path, encoding="utf-8-sig", newline="") as file:
            reader = csv.reader(file)
            assert next(reader) == NAMES
            yield from reader
    else:
        # 每列各占一行，逐行讀取即可避免載入整個檔案。
        with open(path, encoding="utf-8", newline="") as file:
            assert next(file) == "[\n"
            for line in file:
                if line == "]\n":
                    assert next(file, None) is None
                    return
                row = json.loads(line.rstrip("\n").rstrip(","))
                assert list(row) == NAMES
                yield list(row.values())


# 有時間的依時間、來源、行號，缺時的最後依來源、行號。
timed = sorted((n for n in range(total) if n % 100 != 7), key=lambda n: (n // 3, n % 8, n // 8))
untimed = sorted((n for n in range(total) if n % 100 == 7), key=lambda n: (n % 8, n // 8))
count = 0
for n, row in zip(timed + untimed, rows(), strict=True):
    want = expected(n)
    if path.endswith(".csv"):
        want = ["" if value is None else str(value) for value in want]
    assert row == want, (count, row, want)
    count += 1
print(f"{path}：{count:,} 列全部相符")
