"""Generate DeckUtil's Japanese card reading dictionary from a local game pack."""

import argparse
import json
import struct
import unicodedata
from pathlib import Path

from sudachipy import Dictionary, SplitMode


READING_OVERRIDES = {
    "DEFILE": "ぼうとく",
    "EXPERTISE": "しょくにんわざ",
}


def normalize(text):
    return "".join(
        chr(ord(char) - 0x60) if "ァ" <= char <= "ヶ" or char in "ヽヾ" else char
        for char in unicodedata.normalize("NFKC", text).strip()
    )


def read_titles(pack_path):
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
            if path.removeprefix("res://") == "localization/jpn/cards.json":
                if flags != 0:
                    raise ValueError("The Japanese card table is not a plain PCK entry.")
                pack.seek(file_base + offset)
                table = json.loads(pack.read(size))
                return {key.removesuffix(".title"): value for key, value in table.items() if key.endswith(".title")}

    raise ValueError("The Japanese card table was not found in the game pack.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game_pack", type=Path)
    parser.add_argument("--output", type=Path,
                        default=Path(__file__).resolve().parent.parent / "assets/japanese-card-readings.json")
    args = parser.parse_args()

    titles = read_titles(args.game_pack)
    tokenizer = Dictionary().tokenizer()
    readings = {}
    for card_id, title in titles.items():
        reading = READING_OVERRIDES.get(card_id)
        if reading is None:
            reading = "".join(morpheme.reading_form() for morpheme in tokenizer.tokenize(title, SplitMode.C))
        reading = normalize(reading)
        if reading and reading.casefold() != normalize(title).casefold():
            readings[card_id] = reading

    args.output.write_text(json.dumps(readings, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"Wrote {len(readings)} readings for {len(titles)} Japanese card titles.")


if __name__ == "__main__":
    main()
