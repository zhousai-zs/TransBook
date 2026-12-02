#!/usr/bin/env python3
"""把 ECDICT 的 ecdict.csv 编译成 TransBook 内置的紧凑二进制词典。

用法：
    python tools/build-dict.py <ecdict.csv> <out.bin>

只保留常用英文单词（含 CET/GRE/中考/高考标签，或 BNC/COCA 词频排名靠前），
过滤掉短语、专有名词和没有中文释义的条目，产物约 6-10MB。

二进制格式（小端）：
    magic   4 字节  "TBD1"
    version uint32  = 1
    count   uint32  词条数
    index   uint32  索引偏移，固定 16
    index   (count+1) * uint32，每个词条相对 dataStart 的偏移
    data    逐条记录：
            wordLen  uint8  | word   ASCII 小写
            phonLen  uint16 | phon   UTF-8
            tranLen  uint16 | tran   UTF-8（换行分隔多个义项）

ECDICT 数据来自 https://github.com/skywind3000/ECDICT（MIT License）。
"""

import csv
import re
import struct
import sys

WORD_RE = re.compile(r"^[a-z][a-z'\-]*$")
MAX_WORD = 255

# 词条优先级：常见考试标签优先收录
TAG_PRIORITY = ("zk", "gk", "cet4", "cet6", "ky", "toefl", "ielts", "gre")

# 词频排名上限：frq/bnc 小于该值视为常用词
FREQ_LIMIT = 60000


def clean_translation(text):
    if not text:
        return ""
    # ECDICT 的 CSV 用字面量 \n（反斜杠 + n）分隔义项，不是真的换行，先统一成换行。
    text = text.replace("\\r\\n", "\n").replace("\\n", "\n").replace("\\r", "\n")
    lines = []
    for raw in text.split("\n"):
        line = raw.strip()
        if not line or line.startswith("[网络]"):
            continue
        lines.append(line)
    # 去掉纯英文解释行（离线场景只需要中文）
    lines = [line for line in lines if re.search(r"[\u4e00-\u9fff]", line)]
    return "\n".join(lines)


def main():
    if len(sys.argv) != 3:
        print(__doc__)
        return 1

    source, target = sys.argv[1], sys.argv[2]
    entries = {}

    with open(source, encoding="utf-8", newline="") as handle:
        reader = csv.DictReader(handle)
        for row in reader:
            word = (row.get("word") or "").strip().lower()
            if not word or len(word) > MAX_WORD or not WORD_RE.match(word):
                continue

            translation = clean_translation(row.get("translation") or "")
            if not translation:
                continue

            tags = (row.get("tag") or "").strip()
            try:
                frq = int(row.get("frq") or 0)
            except ValueError:
                frq = 0
            try:
                bnc = int(row.get("bnc") or 0)
            except ValueError:
                bnc = 0

            ranked = bool(tags) or (0 < frq <= FREQ_LIMIT) or (0 < bnc <= FREQ_LIMIT)
            if not ranked:
                continue

            phonetic = (row.get("phonetic") or "").strip()
            entries[word] = (phonetic, translation)

    # 同一单词大小写变体只保留一条；按 ASCII 序排序以支持二分查找
    ordered = sorted(entries.items(), key=lambda item: item[0])

    chunks = []
    offsets = []
    cursor = 0
    for word, (phonetic, translation) in ordered:
        word_bytes = word.encode("ascii")
        phon_bytes = phonetic.encode("utf-8")
        tran_bytes = translation.encode("utf-8")
        if len(phon_bytes) > 0xFFFF or len(tran_bytes) > 0xFFFF:
            continue
        record = (
            struct.pack("<B", len(word_bytes))
            + word_bytes
            + struct.pack("<H", len(phon_bytes))
            + phon_bytes
            + struct.pack("<H", len(tran_bytes))
            + tran_bytes
        )
        offsets.append(cursor)
        chunks.append(record)
        cursor += len(record)

    offsets.append(cursor)  # 哨兵，便于计算最后一条长度

    header = struct.pack("<4sIII", b"TBD1", 1, len(chunks), 16)
    index = b"".join(struct.pack("<I", value) for value in offsets)
    payload = header + index + b"".join(chunks)

    with open(target, "wb") as handle:
        handle.write(payload)

    size_mb = len(payload) / 1024 / 1024
    print(f"词条 {len(chunks)} 条，输出 {target}（{size_mb:.2f} MB）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
