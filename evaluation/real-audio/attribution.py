"""Writes ATTRIBUTION.md from catalogue.json. Usage: python attribution.py <folder of catalogue.json>"""
import json
import os
import sys


def cell(text):
    return " ".join(str(text).split()).replace("|", "\\|")


def main(folder):
    with open(os.path.join(folder, "catalogue.json"), encoding="utf-8") as f:
        recordings = json.load(f)["recordings"]
    lines = [
        "# Credits for the recordings",
        "",
        "Made from `catalogue.json` by `attribution.py`; do not edit by hand. The recordings are not part of the repository",
        "or of any release. For the evaluation they are only mixed down to one channel and, in hybrid cases, looped, faded,",
        "filtered or played at another speed.",
        "",
        "| Recording | Title | Author | Licence | Source |",
        "|---|---|---|---|---|",
    ]
    for r in sorted(recordings, key=lambda r: (r["category"], r["id"])):
        lines.append(f"| {r['id']} | {cell(r['title'])} | {cell(r['author'])} | [{r['licence']}]({r['licenceUrl']}) | <{r['sourcePage']}> |")
    lines += [
        "",
        "Recordings marked as FSD50K copies in the catalogue were taken from the FSD50K data set (E. Fonseca, X. Favory,",
        "J. Pons, F. Font, X. Serra), <https://zenodo.org/records/4060432>, CC BY 4.0; each clip keeps the licence of its author.",
        "Data sets that ask to be cited: MIMII (H. Purohit et al., DCASE Workshop 2019), DEMAND (J. Thiemann, N. Ito, E. Vincent,",
        "ICA 2013), RealDESED <https://zenodo.org/records/20056072>, charging sounds (J. Meng, Z. Yang, X. Zhang, H. Zhu, IEEE SMC",
        "2025, doi:10.1109/SMC58881.2025.11342983).",
        "",
    ]
    with open(os.path.join(folder, "ATTRIBUTION.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))


if __name__ == "__main__":
    main(sys.argv[1])
