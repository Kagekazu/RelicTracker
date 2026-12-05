#!/usr/bin/env python3
"""Build the canonical relic catalog (relic_lines.json) from the FFXIV Collect API.

FFXIV Collect groups relics into *types* (e.g. "Anima Weapons"). Within a type,
relics are ordered by `order` (1-based, contiguous) and sliced into tiers of size
`jobs`. So tier count = len(relics) / jobs, and a relic at rank r (0-based) sits at
tier = r // jobs, job slot = r % jobs.

This script derives the structure (tier counts, job counts, category, expansion)
straight from the API, and layers human-readable step names from the authored
tables below. The plugin's Overview reads the result to show, per relic line, how
many jobs sit at each step.
"""

from __future__ import annotations

import csv
import json
import shutil
import sys
import urllib.request
from pathlib import Path

from item_lookup import ItemIndex, load_item_index
from obtain_lookup import _load as load_sheet

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "extracted" / "relic_lines.json"
RAW_CACHE = ROOT / "extracted" / "_relics_index_raw.json"
ITEM_CSV = ROOT / "extracted" / "_item.csv"
SHEETS = ROOT / "extracted" / "_sheets"
API_URL = "https://ffxivcollect.com/api/relics?limit=3000"

# Map each FFXIV Collect relic type to the plugin's expansion tab.
# Tools all live under the DoHDoL tab regardless of release expansion.
TYPE_TO_EXPANSION = {
    "A Relic Reborn": "ARR",
    "Anima Weapons": "HW",
    "Eureka Weapons": "SB",
    "Resistance Weapons": "ShB",
    "Manderville Weapons": "EW",
    "Phantom Weapons": "DT",
    "Lucis Tools": "DoHDoL",
    "Skysteel Tools": "DoHDoL",
    "Resplendent Tools": "DoHDoL",
    "Splendorous Tools": "DoHDoL",
    "Cosmic Tools": "DoHDoL",
}

# Authored step names per tier, validated against the API tier counts.
STEP_NAMES = {
    "A Relic Reborn": ["Relic", "Zenith", "Atma", "Animus", "Novus", "Nexus", "Zodiac", "Zeta"],
    "Anima Weapons": ["Animated", "Awoken", "Anima", "Hyperconductive", "Reconditioned", "Sharpened", "Complete", "Lux"],
    "Eureka Weapons": [
        "Base", "Base +1", "Base +2", "Anemos", "Pagos", "Pagos +1",
        "Elemental", "Elemental +1", "Elemental +2", "Pyros", "Hydatos", "Hydatos +1",
        "Base (Physeos)", "Eureka", "Physeos",
    ],
    "Resistance Weapons": ["Resistance", "Augmented", "Recollection", "Law's Order", "Augmented Law's Order", "Blade's"],
    "Manderville Weapons": ["Manderville", "Amazing", "Majestic", "Mandervillous"],
    "Phantom Weapons": ["Penumbrae", "Umbrae", "Obscurum", "Eclipticum", "Occultum"],
    "Lucis Tools": ["Mastercraft", "Supra", "Lucis"],
    "Skysteel Tools": ["Skysteel", "Skysteel +1", "Dragonsung", "Augmented Dragonsung", "Skysung", "Skybuilders'"],
    "Resplendent Tools": ["Resplendent"],
    "Splendorous Tools": ["Splendorous", "Augmented", "Crystalline", "Chora-Zoi's", "Brilliant", "Vrandtic", "Lodestar"],
    "Cosmic Tools": ["Cosmic", "Stellar", "Hyper", "Stellar (final)"],
}

# Field-operation relic armor, curated by expansion. Each line groups DISTINCT armor
# SETS (these are separate sets, not one upgrade chain); within a set, "Augmented" /
# "+1" / "+2" are augment tiers of the same set. Pieces come from the API. Excludes
# GARO event armor and the unrelated "Idealized" Bozja gear. "Antiquated Artifact" /
# "Occult Accessories" aren't tracked as collectibles on FFXIV Collect, so they're omitted.
ARMOR_LINES = [
    # Main progression (Antiquated AF -> Base -> +1 -> +2 -> Anemos; Antiquated isn't a
    # FFXIV Collect collectible so tracked tiers start at Base), plus the separate
    # 35-piece Elemental set.
    ("SB", "Eurekan Armor", [
        ("Eurekan", [
            ("Eureka Job Armor", "Base"),
            ("Eureka Job Armor +1", "+1"),
            ("Eureka Job Armor +2", "+2"),
            ("Eureka Anemos Armor", "Anemos"),
        ]),
        ("Elemental", [
            ("Elemental Armor", "Base"),
            ("Elemental Armor +1", "+1"),
            ("Elemental Armor +2", "+2"),
        ]),
    ]),
    ("ShB", "Resistance Armor", [
        ("Bozjan", [("Bozjan Armor", "Base"), ("Augmented Bozjan Armor", "Augmented")]),
        ("Law's Order", [("Law's Order", "Base"), ("Augmented Law's Order", "Augmented")]),
        ("Blade's", [("Blade's Armor", "Base")]),
    ]),
    ("DT", "Phantom Armor", [
        ("Arcanaut's", [
            ("Arcanaut's Armor", "Base"),
            ("Arcanaut's Armor +1", "+1"),
            ("Arcanaut's Armor +2", "+2"),
        ]),
        ("Phantom Vision", [
            ("Phantom Vision", "Base"),
            ("Phantom Vision +1", "+1"),
            ("Phantom Vision +2", "+2"),
            ("Phantom Vision +3", "+3"),
        ]),
    ]),
]

# Column labels for the Ultimates page; every FFXIV Collect ultimate type needs one.
ULTIMATE_SHORT_NAMES = {
    "The Unending Coil of Bahamut": "UCoB",
    "The Weapon's Refrain": "UwU",
    "The Epic of Alexander": "TEA",
    "Dragonsong's Reprise": "DSR",
    "The Omega Protocol": "TOP",
    "Futures Rewritten": "FRU",
    "Dancing Mad": "DMU",
}

# Display order of expansions in the catalog.
EXPANSION_ORDER = ["ARR", "HW", "SB", "ShB", "EW", "DT", "DoHDoL"]


def load_index() -> list[dict]:
    # Pass --refresh after a patch adds relic tiers; the cache is otherwise reused as-is.
    if RAW_CACHE.exists() and "--refresh" not in sys.argv:
        payload = json.loads(RAW_CACHE.read_text(encoding="utf-8"))
    else:
        request = urllib.request.Request(API_URL, headers={"User-Agent": "RelicTracker"})
        payload = json.loads(urllib.request.urlopen(request, timeout=30).read())
        RAW_CACHE.write_text(json.dumps(payload), encoding="utf-8")
        ITEM_CSV.unlink(missing_ok=True)
        shutil.rmtree(SHEETS, ignore_errors=True)
    return payload.get("results", payload) if isinstance(payload, dict) else payload


def build_lines(relics: list[dict]) -> list[dict]:
    grouped: dict[str, dict] = {}
    for relic in relics:
        type_info = relic.get("type") or {}
        name = type_info.get("name")
        if name not in TYPE_TO_EXPANSION:
            continue
        entry = grouped.setdefault(
            name,
            {
                "collectType": name,
                "category": type_info.get("category"),
                "jobs": type_info.get("jobs") or 0,
                "expansion": TYPE_TO_EXPANSION[name],
                "typeOrder": type_info.get("order") or 0,
                "relics": [],
            },
        )
        entry["relics"].append(relic)

    lines: list[dict] = []
    for name, entry in grouped.items():
        jobs = entry["jobs"]
        ordered = sorted(entry["relics"], key=lambda relic: relic["order"])
        total = len(ordered)
        tier_count = total // jobs if jobs else 0
        authored = STEP_NAMES.get(name, [])
        if authored and len(authored) != tier_count:
            raise ValueError(f"{name}: {len(authored)} step names, but FFXIV Collect has {tier_count} tiers")
        steps = authored or [f"Step {i + 1}" for i in range(tier_count)]
        lines.append(
            {
                "collectType": name,
                "category": entry["category"],
                "expansion": entry["expansion"],
                "jobs": jobs,
                "tierCount": tier_count,
                "relicCount": total,
                "steps": steps,
                "typeOrder": entry["typeOrder"],
                "relics": ordered,
            }
        )

    lines.sort(key=lambda line: (EXPANSION_ORDER.index(line["expansion"]), line["typeOrder"]))
    return lines


def relic_jobs() -> dict[int, str]:
    """Item ID -> job abbreviation; a weapon its base class can also use belongs to that class's job."""
    header, rows = load_sheet(SHEETS, "ClassJob")
    table = [dict(zip(header, row)) for row in rows]
    jobs = {row["#"]: row["Abbreviation"] for row in table}
    for row in reversed(table):
        if row["ClassJobParent"] != row["#"]:
            jobs[row["ClassJobParent"]] = row["Abbreviation"]
    with ITEM_CSV.open(encoding="utf-8-sig", newline="") as handle:
        return {int(row["#"]): jobs.get(row["ClassJobUse"], "") for row in csv.DictReader(handle) if row["#"].isdigit()}


def attach_relic_ids(lines: list[dict], index: ItemIndex, jobs: dict[int, str]) -> None:
    """FFXIV Collect relic IDs are item IDs, in tier * jobs + slot order."""
    for line in lines:
        relics = line.pop("relics")
        line["jobList"] = [jobs[relic["id"]] for relic in relics[:line["jobs"]]]
        line["relicIds"] = [relic["id"] for relic in relics]
        line["relicReplicaIds"] = [index.replicas_for(relic["name"]) for relic in relics]
        if any(relic.get("achievement_id") for relic in relics):
            line["achievementIds"] = [relic.get("achievement_id") or 0 for relic in relics]


def build_ultimates(relics: list[dict]) -> list[dict]:
    grouped: dict[str, dict] = {}
    for relic in relics:
        type_info = relic.get("type") or {}
        if type_info.get("category") != "ultimate":
            continue
        name = type_info.get("name") or ""
        entry = grouped.setdefault(name, {"order": type_info.get("order") or 0, "jobs": type_info.get("jobs") or 0, "relics": []})
        entry["relics"].append(relic)

    lines: list[dict] = []
    for name, entry in sorted(grouped.items(), key=lambda item: item[1]["order"]):
        if name not in ULTIMATE_SHORT_NAMES:
            raise ValueError(f"Ultimate type without a short name: {name}")
        jobs = entry["jobs"]
        ordered = sorted(entry["relics"], key=lambda relic: relic["order"])
        if len(ordered) != jobs:
            raise ValueError(f"{name}: {len(ordered)} weapons, expected {jobs}")
        lines.append(
            {
                "collectType": name,
                "shortName": ULTIMATE_SHORT_NAMES[name],
                "category": "ultimate",
                "expansion": "Ultimate",
                "jobs": jobs,
                "tierCount": 1,
                "relicCount": jobs,
                "steps": ["Ultimate"],
                "typeOrder": entry["order"],
                "relics": ordered,
            }
        )
    return lines


def piece_ids_for_type(relics: list[dict], collect_type: str) -> list[int]:
    ordered = sorted(
        (relic.get("order") or 0, relic["id"])
        for relic in relics
        if (relic.get("type") or {}).get("name") == collect_type
    )
    if not ordered:
        raise ValueError(f"Armor type not found in index: {collect_type}")
    return [item_id for _, item_id in ordered]


def build_armor(relics: list[dict]) -> list[dict]:
    lines: list[dict] = []
    for expansion, line_name, sets in ARMOR_LINES:
        resolved_sets = []
        for set_name, tiers in sets:
            resolved_tiers = []
            for collect_type, label in tiers:
                piece_ids = piece_ids_for_type(relics, collect_type)
                resolved_tiers.append(
                    {
                        "collectType": collect_type,
                        "label": label,
                        "pieces": len(piece_ids),
                        "pieceIds": piece_ids,
                    }
                )
            resolved_sets.append({"name": set_name, "tiers": resolved_tiers})
        lines.append({"expansion": expansion, "lineName": line_name, "sets": resolved_sets})
    return lines


def main() -> None:
    relics = load_index()
    item_index = load_item_index(ITEM_CSV)
    jobs = relic_jobs()
    lines = build_lines(relics)
    attach_relic_ids(lines, item_index, jobs)
    OUT.write_text(json.dumps(lines, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote {len(lines)} relic lines to {OUT}")
    for line in lines:
        print(f"  {line['expansion']:7} {line['collectType']:20} jobs={line['jobs']:2} tiers={line['tierCount']}")

    ultimates = build_ultimates(relics)
    attach_relic_ids(ultimates, item_index, jobs)
    ultimate_out = OUT.parent / "ultimate_weapons.json"
    ultimate_out.write_text(json.dumps(ultimates, indent=2) + "\n", encoding="utf-8")
    print(f"\nWrote {len(ultimates)} ultimate lines to {ultimate_out}")
    for line in ultimates:
        print(f"  {line['shortName']:5} {line['collectType']:30} jobs={line['jobs']:2}")

    armor = build_armor(relics)
    armor_out = OUT.parent / "relic_armor.json"
    armor_out.write_text(json.dumps(armor, indent=2) + "\n", encoding="utf-8")
    print(f"\nWrote {len(armor)} armor lines to {armor_out}")
    for line in armor:
        total = sum(t["pieces"] for s in line["sets"] for t in s["tiers"])
        set_names = ", ".join(s["name"] for s in line["sets"])
        print(f"  {line['expansion']:5} {line['lineName']:18} sets={len(line['sets'])} pieces={total}  [{set_names}]")


if __name__ == "__main__":
    main()
