"""Generate DeckUtil's Japanese card reading dictionary from a local game pack."""

import argparse
import json
import re
import struct
import unicodedata
from collections import Counter, defaultdict
from pathlib import Path

from sudachipy import Dictionary, SplitMode


READING_OVERRIDES = {
    "DEFILE": "ぼうとく",
    "EXPERTISE": "しょくにんわざ",
}

TEXT_READING_OVERRIDES = {
    "得る": "える",
    "手札": "てふだ",
    "山札": "やまふだ",
    "山札の上": "やまふだのうえ",
    "階": "かい",
}

KANJI = re.compile(r"[㐀-鿿々]")
MARKUP = re.compile(r"\[[^\[\]\n]+\]")


def normalize(text):
    return "".join(
        chr(ord(char) - 0x60) if "ァ" <= char <= "ヶ" or char in "ヽヾ" else char
        for char in unicodedata.normalize("NFKC", text).strip()
    )


def read_tables(pack_path):
    wanted = {
        "localization/jpn/cards.json": "cards",
        "localization/jpn/card_keywords.json": "keywords",
    }
    tables = {}
    with pack_path.open("rb") as pack:
        if pack.read(8) != struct.pack("<4sI", b"GDPC", 3):
            raise ValueError("Expected a Godot format 3 PCK file.")
        pack.seek(24)
        file_base, directory = struct.unpack("<QQ", pack.read(16))
        pack.seek(directory)
        (entry_count,) = struct.unpack("<I", pack.read(4))
        for _ in range(entry_count):
            (length,) = struct.unpack("<I", pack.read(4))
            path = pack.read(length).rstrip(b"\0").decode("utf-8")
            offset, size, _, flags = struct.unpack("<QQ16sI", pack.read(36))
            name = wanted.get(path.removeprefix("res://"))
            if name:
                if flags != 0:
                    raise ValueError(f"The Japanese {name} table is not a plain PCK entry.")
                next_entry = pack.tell()
                pack.seek(file_base + offset)
                tables[name] = json.loads(pack.read(size))
                if len(tables) == len(wanted):
                    return tables
                pack.seek(next_entry)

    raise ValueError("The Japanese card and keyword tables were not both found in the game pack.")


def text_readings(tokenizer, texts):
    candidates = defaultdict(Counter)
    for text in texts:
        # SmartFormat branches contribute vocabulary. Runtime search only uses the rendered branch.
        for block in re.split(r"[{}|:]", MARKUP.sub("", text)):
            for token in tokenizer.tokenize(block, SplitMode.C):
                surface = normalize(token.surface())
                reading = normalize(token.reading_form())
                if KANJI.search(surface) and reading and not KANJI.search(reading):
                    candidates[surface][reading] += 1

    readings = {surface: terms.most_common(1)[0][0] for surface, terms in candidates.items()}
    readings.update(TEXT_READING_OVERRIDES)
    return readings


def write_readings(path, readings):
    path.write_text(json.dumps(readings, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game_pack", type=Path)
    assets = Path(__file__).resolve().parent.parent / "assets"
    parser.add_argument("--output", type=Path, default=assets / "japanese-card-readings.json")
    parser.add_argument("--text-output", type=Path, default=assets / "japanese-card-text-readings.json")
    args = parser.parse_args()

    tables = read_tables(args.game_pack)
    titles = {key.removesuffix(".title"): value for key, value in tables["cards"].items() if key.endswith(".title")}
    tokenizer = Dictionary().tokenizer()
    readings = {}
    for card_id, title in titles.items():
        reading = READING_OVERRIDES.get(card_id)
        if reading is None:
            reading = "".join(morpheme.reading_form() for morpheme in tokenizer.tokenize(title, SplitMode.C))
        reading = normalize(reading)
        if reading and reading.casefold() != normalize(title).casefold():
            readings[card_id] = reading

    write_readings(args.output, readings)
    print(f"Wrote {len(readings)} readings for {len(titles)} Japanese card titles.")
    texts = [value for key, value in tables["cards"].items() if key.endswith(".description")]
    texts.extend(value for key, value in tables["keywords"].items() if key.endswith(".title"))
    words = text_readings(tokenizer, texts)
    write_readings(args.text_output, words)
    print(f"Wrote {len(words)} Japanese text readings.")


if __name__ == "__main__":
    main()
