#!/usr/bin/env python3
"""Validate RelicTracker's bundled data files."""

from __future__ import annotations

import argparse
import csv
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Iterable

sys.path.insert(0, str(Path(__file__).resolve().parent))
from item_lookup import alias_targets, expand_name_variants
from obtain_lookup import KINDS as OBTAIN_KINDS, _load as obtain_sheet


ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / "data" / "extracted"
PROJECT = ROOT / "RelicTracker" / "RelicTracker.csproj"


def load_json(path: Path):
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def fail(errors: list[str], message: str) -> None:
    errors.append(message)


def bundled_data_files() -> list[Path]:
    project = ET.parse(PROJECT)
    files: list[Path] = []
    for node in project.findall(".//None"):
        include = node.attrib.get("Include")
        if not include or "*" in include or not include.startswith("..\\data\\") or not include.endswith(".json"):
            continue
        # csproj paths use Windows separators; normalize so this also runs on Linux.
        files.append((PROJECT.parent / include.replace("\\", "/")).resolve())
    return files


MATERIAL_ROLES = {"craft", "precraft", "scrip", "quest", "covers"}

QUOTED = re.compile(r"(?<![A-Za-z])'([^'\n]{3,80}?)'(?![A-Za-z])|\"([^\"\n]{3,80})\"")
NAME_SHEETS = ["Quest", "Fate", "ContentFinderCondition", "WKSMissionUnit"]
GLYPH = re.compile(r"^[-]\s*")


def check_quoted_names(texts: list[tuple[str, str]], item_names: set[str], known: set[str], warnings: list[str]) -> list[str]:
    """A quoted name in player text must be a real quest, FATE, duty, mission or item."""
    names = {name.casefold() for name in known} | item_names
    try:
        for sheet in NAME_SHEETS:
            header, rows = obtain_sheet(DATA / "_sheets", sheet)
            col = header.index("Name")
            # Some names start with a private-use icon glyph, e.g. " A Tool for the Ages".
            names |= {GLYPH.sub("", row[col]).casefold() for row in rows if len(row) > col and row[col]}
    except OSError as error:
        warnings.append(f"Skipped quoted-name check: {error}")
        return []

    errors: list[str] = []
    for where, text in texts:
        for match in QUOTED.finditer(text):
            name = match.group(1) or match.group(2)
            # A family like 'Oddly Specific' passes when it is part of a real name.
            if not any(name.casefold() in known_name for known_name in names):
                fail(errors, f"{where} quotes '{name}', which is not a quest, FATE, duty, mission or item name")
    return errors


def iter_material_rows(extra: dict[str, list[dict]]) -> Iterable[tuple[str, int, dict]]:
    for expansion, rows in extra.items():
        for index, row in enumerate(rows):
            yield expansion, index, row


def load_item_names(path: Path | None) -> tuple[set[str], str | None]:
    if path is None or not path.exists():
        return set(), f"Skipped item resolution: {path} not found."

    first = path.read_text(encoding="utf-8", errors="replace")[:128]
    if first.startswith("404:") or "," not in first:
        return set(), f"Skipped item resolution: {path} is not a valid CSV export."

    names: set[str] = set()
    with path.open("r", encoding="utf-8", newline="") as handle:
        reader = csv.DictReader(handle)
        field = "Name" if "Name" in (reader.fieldnames or []) else None
        if field is None:
            field = "name" if "name" in (reader.fieldnames or []) else None
        if field is None:
            return set(), f"Skipped item resolution: {path} has no Name column."

        for row in reader:
            name = (row.get(field) or "").strip()
            if name:
                names.add(name.casefold())

    return names, None


MARKERS = re.compile(r"\[\[[A-Za-z]+\]\]|^Tip:|^\{[A-Za-z]+\} ", re.M)


def check_translation(english, translated, where: str, path: str = "", same_lines: bool = False) -> list[str]:
    if not isinstance(translated, dict):
        return [f"{where}{path} should be an object like the English file"]
    errors = []
    for key, value in translated.items():
        here = f"{path}/{key}"
        if key not in english:
            errors.append(f"{where}{here} is not in the English file")
        elif isinstance(english[key], dict):
            errors.extend(check_translation(english[key], value, where, here, same_lines))
        elif not isinstance(value, str):
            errors.append(f"{where}{here} should be text")
        elif sorted(MARKERS.findall(value)) != sorted(MARKERS.findall(english[key])):
            errors.append(f"{where}{here} must keep the markers {sorted(MARKERS.findall(english[key]))} as written")
        elif same_lines and len([l for l in value.splitlines() if l.strip()]) != len([l for l in english[key].splitlines() if l.strip()]):
            errors.append(f"{where}{here} must have the same lines as the English checklist")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--item-csv",
        type=Path,
        default=DATA / "_item.csv",
        help="Optional item-name CSV used to validate material and alias resolution.",
    )
    args = parser.parse_args()

    errors: list[str] = []
    warnings: list[str] = []

    shipped = {path.name for path in bundled_data_files()}
    for source in (ROOT / "RelicTracker").rglob("*.cs"):
        for name in re.findall(r'ReadJson<.*?>\(\s*"([^"]+\.json)"', source.read_text(encoding="utf-8"), re.S):
            if name not in shipped:
                fail(errors, f"{source.name} reads {name}, which RelicTracker.csproj doesn't copy to the plugin")

    for path in bundled_data_files():
        if not path.exists():
            fail(errors, f"Bundled data file is missing: {path.relative_to(ROOT)}")
            continue
        try:
            load_json(path)
        except json.JSONDecodeError as ex:
            fail(errors, f"Bundled data file is invalid JSON: {path.relative_to(ROOT)} ({ex})")

    manifest = load_json(DATA / "manifest.json")
    relic_lines = load_json(DATA / "relic_lines.json")
    relic_armor = load_json(DATA / "relic_armor.json")
    ultimates = load_json(DATA / "ultimate_weapons.json")
    extra = load_json(DATA / "tool_extra_materials.json")
    sources = load_json(DATA / "material_sources.json")
    aliases = load_json(DATA / "material_aliases.json")
    armor_notes = load_json(DATA / "armor_notes.json")

    expansions = set(manifest.get("expansions") or [])
    jobs_by_expansion = {line.get("expansion"): int(line.get("jobs") or 0) for line in relic_lines}

    steps_by_line = {line.get("collectType"): set(line.get("steps") or []) for line in relic_lines}
    lines_by_type = {line.get("collectType"): line for line in relic_lines}
    for collect_type, steps in load_json(DATA / "relic_actions.json").items():
        for step, quests in steps.items():
            if step not in steps_by_line.get(collect_type, set()):
                fail(errors, f"relic_actions: {collect_type} / {step} is not a step in relic_lines")
            slots = quests.get("slots") or []
            if slots and len(slots) != len(lines_by_type.get(collect_type, {}).get("jobList") or []):
                fail(errors, f"relic_actions: {collect_type} / {step} needs one slot per job")
            for entry in slots or [quests]:
                ids = (entry.get("oneTime") or []) + (entry.get("repeatable") or []) + (entry.get("prerequisites") or [])
                if not ids or any(not isinstance(quest, int) or quest <= 0 for quest in ids):
                    fail(errors, f"relic_actions: {collect_type} / {step} needs positive quest IDs")
            for entry in quests.get("itemQuests") or []:
                if not isinstance(entry.get("quest"), int) or not isinstance(entry.get("item"), int) or entry["quest"] <= 0 or entry["item"] <= 0:
                    fail(errors, f"relic_actions: {collect_type} / {step} itemQuests need a quest and an item")
            for key in ("prerequisites", "mainScenario"):
                listed = quests.get(key) or []
                if any(not isinstance(quest, int) or quest <= 0 for quest in listed) or len(set(listed)) != len(listed):
                    fail(errors, f"relic_actions: {collect_type} / {step} {key} needs unique positive quest IDs")

    for collect_type, steps in load_json(DATA / "relic_trades.json").items():
        line = lines_by_type.get(collect_type)
        for step, trade in steps.items():
            if not line or step not in (line.get("steps") or []):
                fail(errors, f"relic_trades: {collect_type} / {step} is not a step in relic_lines")
                continue
            tier = line["steps"].index(step)
            jobs = int(line.get("jobs") or 0)
            slots = trade.get("slots") or []
            if not trade.get("npc") or not trade.get("territory") or len(slots) != jobs:
                fail(errors, f"relic_trades: {collect_type} / {step} needs npc, territory and one slot per job")
            for slot, entry in enumerate(slots):
                if entry.get("item") != line["relicIds"][tier * jobs + slot] or not (entry.get("shop") or trade.get("talks")):
                    fail(errors, f"relic_trades: {collect_type} / {step} slot {slot} doesn't give that job's relic")

    farming = load_json(DATA / "fate_farming.json")
    for collect_type, steps in farming.get("steps", {}).items():
        for step in steps:
            if step not in steps_by_line.get(collect_type, set()):
                fail(errors, f"fate_farming: {collect_type} / {step} is not a step in relic_lines")
    for item, entry in farming.get("items", {}).items():
        if not item.isdigit() or not entry.get("zones") or any(not isinstance(zone, int) or zone <= 0 for zone in entry["zones"]):
            fail(errors, f"fate_farming: item {item} needs an id and at least one zone")
    for item, duties in farming.get("duties", {}).items():
        if not item.isdigit() or not duties or any(not duty.get("content") or not duty.get("territory") or duty.get("mode") not in ("Support", "Variant") for duty in duties):
            fail(errors, f"fate_farming: item {item} needs duties with content, territory and an AutoDuty mode")
    for item, entry in farming.get("occult", {}).items():
        if (not item.isdigit() or entry.get("territory") not in (1252, 1346) or not entry.get("content") or not entry.get("quest")
                or not (entry.get("fates") or entry.get("criticalEncounters"))):
            fail(errors, f"fate_farming: occult item {item} needs a Horn, its content, the quest and at least one FATE or CE")

    books = load_json(DATA / "zodiac_books.json")
    if len(books) != 9:
        fail(errors, f"zodiac_books: expected 9 books, found {len(books)}")
    for note, book in books.items():
        counts = tuple(len(book.get(part, [])) for part in ("kills", "dungeons", "fates", "leves"))
        if counts != (10, 3, 3, 3) or not book.get("eventItem"):
            fail(errors, f"zodiac_books: book {note} needs its key item, 10 kills and 3 each of dungeons, FATEs and leves")
        if any(not kill.get("territories") for kill in book.get("kills", [])):
            fail(errors, f"zodiac_books: book {note} has a kill target without a zone")

    for collect_type, exchange in load_json(DATA / "collectable_exchanges.json").items():
        jobs = next((int(line.get("jobs") or 0) for line in relic_lines if line.get("collectType") == collect_type), 0)
        for step, entry in exchange.get("steps", {}).items():
            if not entry.get("npc") or not entry.get("territory") or not entry.get("shop"):
                fail(errors, f"collectable_exchanges: {collect_type} / {step} needs npc, territory and shop")
            slots = entry.get("slots", [])
            if step not in steps_by_line.get(collect_type, set()) or len(slots) != jobs:
                fail(errors, f"collectable_exchanges: {collect_type} / {step} needs one slot per job of a real step")
            for slot in slots:
                for component in slot.get("components", []):
                    if component.get("need", 0) <= 0 or not component.get("sources") or any(
                            source.get("perCollectable", 0) <= 0 or source.get("minCollectability", 0) <= 0
                            or any(low["count"] <= 0 or not 0 < low["minCollectability"] < source["minCollectability"] for low in source.get("lower", []))
                            for source in component["sources"]):
                        fail(errors, f"collectable_exchanges: {collect_type} / {step} has a component without a usable collectable")
                for trade in slot.get("itemExchanges", []):
                    if trade.get("need", 0) <= 0 or trade.get("costCount", 0) <= 0 or not trade.get("costItem") or not trade.get("npc"):
                        fail(errors, f"collectable_exchanges: {collect_type} / {step} has an item exchange without cost or NPC")

    tomestones = load_json(DATA / "tomestone_farming.json")
    sold = {str(item) for rows in load_json(DATA / "tool_extra_materials.json").values() for row in rows
            if row.get("obtainVia") == "Tomestones" for item in row.get("materialIds", [])}
    if sold != set(tomestones.get("prices", {})):
        fail(errors, f"tomestone_farming: prices don't match the materials bought with tomestones: {sorted(sold ^ set(tomestones.get('prices', {})))}")
    for item, price in tomestones.get("prices", {}).items():
        tomestone = str(price.get("tomestone"))
        if not 0 < price.get("cost", 0) <= 2000 or not tomestones["duties"].get(tomestone) or not tomestones["items"].get(tomestone):
            fail(errors, f"tomestone_farming: item {item} needs a cost up to the 2,000 cap, its tomestone's item and a duty that pays it")
    for tomestone, duties in tomestones.get("duties", {}).items():
        contents = [duty.get("content") for duty in duties]
        if len(contents) != len(set(contents)) or any(not duty.get("territory") or duty.get("reward", 0) <= 0 for duty in duties):
            fail(errors, f"tomestone_farming: tomestone {tomestone} has a repeated duty or one without territory or reward")

    chain = load_json(DATA / "resplendent_chain.json")
    if not chain.get("npc") or not chain.get("territory") or not chain.get("shop") or not chain.get("toolShop") or len(chain.get("slots", [])) != 8:
        fail(errors, "resplendent_chain: needs npc, territory, both shops and one slot per crafter")
    for slot, entry in enumerate(chain.get("slots", [])):
        if len(entry.get("tiers", [])) != 3 or not entry.get("final") or entry.get("need", 0) <= 0 or entry.get("bestReward", 0) <= 0 or any(
                not tier.get("material") or not tier.get("component") or tier.get("perCraft", 0) <= 0 or tier.get("minCollectability", 0) <= 0
                for tier in entry["tiers"]):
            fail(errors, f"resplendent_chain: slot {slot} needs three complete tiers, the final material and its amount")

    grind = load_json(DATA / "zodiac_grind.json")
    if not grind.get("duties") or any(not duty.get("content") or not duty.get("territory") for duty in grind["duties"]):
        fail(errors, "zodiac_grind: needs duties with content and territory")
    shop = grind.get("mahatma", {})
    if not shop.get("npc") or not shop.get("territory") or not shop.get("customTalk") or not str(shop.get("script", "")).startswith("custom/"):
        fail(errors, "zodiac_grind: the Mahatma shop needs npc, territory, customTalk and script")

    line_files = (("relic_lines", relic_lines), ("ultimate_weapons", ultimates))
    for label, index, line in [(name, i, item) for name, lines in line_files for i, item in enumerate(lines)]:
        expansion = line.get("expansion")
        jobs = int(line.get("jobs") or 0)
        tier_count = int(line.get("tierCount") or 0)
        relic_count = int(line.get("relicCount") or 0)
        steps = line.get("steps") or []

        if label == "ultimate_weapons":
            if tier_count != 1 or not line.get("shortName") or not line.get("duty"):
                fail(errors, f"{label}[{index}] needs tierCount 1, a shortName and a duty")
        elif expansion not in expansions:
            fail(errors, f"{label}[{index}] uses expansion not in manifest: {expansion}")
        if jobs <= 0 or tier_count <= 0:
            fail(errors, f"{label}[{index}] has invalid jobs/tierCount")
        if len(steps) != tier_count:
            fail(errors, f"{label}[{index}] step count does not match tierCount")
        if relic_count != jobs * tier_count:
            fail(errors, f"{label}[{index}] relicCount does not equal jobs * tierCount")
        job_list = line.get("jobList") or []
        if len(job_list) != jobs:
            fail(errors, f"{label}[{index}] jobList length does not match jobs")
        if not all(job_list):
            fail(errors, f"{label}[{index}] has a relic without a job")

        relic_ids = line.get("relicIds") or []
        relic_replica_ids = line.get("relicReplicaIds") or []
        if len(relic_ids) != relic_count:
            fail(errors, f"{label}[{index}] relicIds count does not match relicCount")
        if len(line.get("achievementIds") or relic_ids) != relic_count:
            fail(errors, f"{label}[{index}] achievementIds count does not match relicCount")
        if len(relic_replica_ids) != relic_count:
            fail(errors, f"{label}[{index}] relicReplicaIds count does not match relicCount")
        if any(not isinstance(item_id, int) or item_id <= 0 for item_id in relic_ids):
            fail(errors, f"{label}[{index}] has invalid relicIds entries")
        for replica_index, replicas in enumerate(relic_replica_ids):
            if not isinstance(replicas, list):
                fail(errors, f"{label}[{index}] relicReplicaIds[{replica_index}] is not a list")
                continue
            if any(not isinstance(item_id, int) or item_id <= 0 for item_id in replicas):
                fail(errors, f"{label}[{index}] relicReplicaIds[{replica_index}] has invalid ids")

    for index, line in enumerate(relic_armor):
        expansion = line.get("expansion")
        if expansion not in expansions:
            fail(errors, f"relic_armor[{index}] uses expansion not in manifest: {expansion}")
        for set_index, armor_set in enumerate(line.get("sets") or []):
            for tier_index, tier in enumerate(armor_set.get("tiers") or []):
                pieces = int(tier.get("pieces") or 0)
                if pieces <= 0:
                    fail(errors, f"relic_armor[{index}] set[{set_index}] tier[{tier_index}] has invalid pieces")

                piece_ids = tier.get("pieceIds") or []
                if len(piece_ids) != pieces:
                    fail(
                        errors,
                        f"relic_armor[{index}] set[{set_index}] tier[{tier_index}] pieceIds count does not match pieces",
                    )
                if any(not isinstance(item_id, int) or item_id <= 0 for item_id in piece_ids):
                    fail(
                        errors,
                        f"relic_armor[{index}] set[{set_index}] tier[{tier_index}] has invalid pieceIds entries",
                    )
                if "pieceNames" in tier:
                    fail(
                        errors,
                        f"relic_armor[{index}] set[{set_index}] tier[{tier_index}] still has pieceNames (IDs only)",
                    )

    products = {
        (expansion, (row.get("step") or "").strip().casefold(), (row.get("material") or "").strip().casefold())
        for expansion, _, row in iter_material_rows(extra)
    }
    product_ids: dict[str, int] = {row.get("material"): (row.get("materialIds") or [0])[0] for _, _, row in iter_material_rows(extra)}
    item_ids: set[str] = set()
    material_names: set[str] = set()
    for expansion, index, row in iter_material_rows(extra):
        if expansion not in expansions:
            fail(errors, f"Material row uses expansion not in manifest: {expansion}")

        step = (row.get("step") or "").strip()
        material = (row.get("material") or "").strip()
        per_unit = row.get("perUnit")
        jobs = row.get("jobs")
        role = (row.get("role") or "").strip().lower()

        if not step:
            fail(errors, f"{expansion}[{index}] has no step")
        if not material:
            fail(errors, f"{expansion}[{index}] has no material")
        elif role != "covers":
            material_names.add(material)
            item_ids.update(str(item_id) for item_id in row.get("materialIds") or [])
        if role == "quest":
            if not isinstance(per_unit, (int, float)) or per_unit < 0:
                fail(errors, f"{expansion}[{index}] has invalid perUnit: {per_unit!r}")
        elif not isinstance(per_unit, (int, float)) or per_unit <= 0:
            fail(errors, f"{expansion}[{index}] has invalid perUnit: {per_unit!r}")
        if not isinstance(jobs, list) or not jobs or not all(isinstance(flag, bool) for flag in jobs):
            fail(errors, f"{expansion}[{index}] has invalid jobs flags")
        if role not in ("quest", "covers") and row.get("obtain") not in OBTAIN_KINDS:
            fail(errors, f"{expansion}[{index}] {material} has invalid obtain: {row.get('obtain')!r}")
        if role and role not in MATERIAL_ROLES:
            fail(errors, f"{expansion}[{index}] has unknown role: {role!r}")
        if isinstance(per_unit, float) and not per_unit.is_integer():
            fail(errors, f"{expansion}[{index}] perUnit {per_unit} is not a whole number (the plugin rounds it)")
        if isinstance(jobs, list) and jobs_by_expansion.get(expansion) and len(jobs) != jobs_by_expansion[expansion]:
            fail(errors, f"{expansion}[{index}] has {len(jobs)} job flags, its relic line has {jobs_by_expansion[expansion]} jobs")
        craft_of = (row.get("craftOf") or "").strip()
        if craft_of and role != "covers" and (expansion, step.casefold(), craft_of.casefold()) not in products:
            fail(errors, f"{expansion}[{index}] craftOf {craft_of!r} is not a material in step {step!r}")
        if craft_of and row.get("craftOfId") != product_ids.get(craft_of):
            fail(errors, f"{expansion}[{index}] craftOfId {row.get('craftOfId')!r} is not the item {craft_of!r}")
        if row.get("oneTime") and not row.get("unlockQuest"):
            fail(errors, f"{expansion}[{index}] is oneTime but names no unlockQuest")

        material_ids = row.get("materialIds") or []
        if not isinstance(material_ids, list) or not material_ids:
            fail(errors, f"{expansion}[{index}] has no materialIds")
        elif any(not isinstance(item_id, int) or item_id <= 0 for item_id in material_ids):
            fail(errors, f"{expansion}[{index}] has invalid materialIds entries")

    # The plugin silently skips rows, checklists and notes whose step or series name has no match.
    steps_by_expansion: dict[str, set[str]] = {}
    steps_by_series: dict[str, set[str]] = {}
    for line in relic_lines:
        steps = {step.strip().casefold() for step in line.get("steps") or []}
        steps_by_expansion.setdefault(line.get("expansion"), set()).update(steps)
        steps_by_series[line.get("collectType")] = {step.strip() for step in line.get("steps") or []}
    for line in relic_armor:
        steps_by_series[line.get("lineName")] = {
            tier.get("collectType") for armor_set in line.get("sets") or [] for tier in armor_set.get("tiers") or []
        }

    for expansion, index, row in iter_material_rows(extra):
        step = (row.get("step") or "").strip()
        if step and step.casefold() not in steps_by_expansion.get(expansion, set()):
            fail(errors, f"{expansion}[{index}] step {step!r} is not a relic step in that expansion")

    player_texts: list[tuple[str, str]] = []
    for file_name, entries, allowed_extra in (
        ("relic_checklists.json", load_json(ROOT / "data" / "relic_checklists.json"), set()),
        ("relic_step_notes.json", load_json(DATA / "relic_step_notes.json"), {"_line"}),
    ):
        for series, by_step in entries.items():
            if series.startswith("_"):
                continue
            if series not in steps_by_series:
                fail(errors, f"{file_name} series is not a relic or armor line: {series}")
                continue
            for step, text in by_step.items():
                if step not in steps_by_series[series] and step not in allowed_extra:
                    fail(errors, f"{file_name} {series} has unknown step: {step}")
                if not isinstance(text, str):
                    fail(errors, f"{file_name} {series}/{step} is not text")
                else:
                    player_texts.append((f"{file_name} {series}/{step}", text))

    player_texts += [(f"material_sources.json {key}", text) for key, text in sources.items()
                     if isinstance(text, str)]
    stale_sources = sorted(sources.keys() - item_ids)
    for key in stale_sources:
        fail(errors, f"material_sources.json key is not a tracked material: {key}")

    for alias, value in aliases.items():
        targets = alias_targets(value)
        if not targets:
            fail(errors, f"material_aliases.json has invalid target for {alias!r}")
        if alias not in material_names:
            warnings.append(f"Alias key is not currently used by tracked materials: {alias}")

    armor_tiers = {tier.get("collectType") for line in relic_armor for armor_set in line.get("sets") or [] for tier in armor_set.get("tiers") or []}
    for tier in armor_notes.keys() - armor_tiers:
        fail(errors, f"armor_notes.json key is not an armor tier: {tier}")

    item_names, item_warning = load_item_names(args.item_csv)
    if item_warning:
        warnings.append(item_warning)
    if item_names:
        for material in sorted(material_names):
            targets = alias_targets(aliases.get(material, material))
            candidates = [candidate for target in targets for candidate in expand_name_variants(target)]
            if not any(candidate.casefold() in item_names for candidate in candidates):
                fail(errors, f"Material does not resolve against item CSV: {material}")
        # Series names and the Select button are quoted in the text but are not game names.
        known = {line.get("collectType") or "" for line in relic_lines} | {"Select"}
        errors.extend(check_quoted_names(player_texts, item_names, known, warnings))

    # GameText.Name looks names up by their letters and digits; a name without an entry shows in English.
    names_resx = ROOT / "RelicTracker" / "Resources" / "Names" / "NamesStrings.resx"
    name_keys = {data.get("name") for data in ET.parse(names_resx).getroot().findall("data")}
    shown_names = {line.get("collectType") or "" for line in relic_lines}
    shown_names |= {step for line in relic_lines for step in line.get("steps", [])}
    for armor in relic_armor:
        shown_names.add(armor.get("lineName") or "")
        for armor_set in armor.get("sets", []):
            shown_names.add(armor_set.get("name") or "")
            shown_names |= {tier.get("label") or "" for tier in armor_set.get("tiers", [])}
    tool_rows = [row for rows in load_json(DATA / "tool_extra_materials.json").values() for row in rows]
    shown_names |= {row.get(field) or "" for row in tool_rows for field in ("obtainVia", "buyAlternative")}
    for name in sorted(shown_names):
        key = re.sub(r"[^A-Za-z0-9]", "", name)
        if key and key[0].isalpha() and key not in name_keys:
            fail(errors, f"NamesStrings.resx has no entry {key} for '{name}'")

    # Translated notes: <file>.<culture>.json, same keys as the English file, markers kept as written.
    for english_path in (DATA / "relic_step_notes.json", DATA / "armor_notes.json",
                         DATA / "material_sources.json", ROOT / "data" / "relic_checklists.json"):
        english = load_json(english_path)
        for translated_path in sorted(english_path.parent.glob(english_path.stem + ".*.json")):
            errors.extend(check_translation(english, load_json(translated_path), translated_path.name,
                                            same_lines=english_path.name == "relic_checklists.json"))

    for warning in warnings:
        print(f"warning: {warning}")

    if errors:
        for error in errors:
            print(f"error: {error}", file=sys.stderr)
        return 1

    print("Data validation passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
