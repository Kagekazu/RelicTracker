#!/usr/bin/env python3
"""Build relic_actions.json: the quests that perform each weapon upgrade step.

Each step also lists its prerequisite side quests in the order they must be done, and the
main scenario quests that gate them (those are left to the player).

A quest belongs to a step when its script arguments or rewards hold that step's relic
item IDs. An upgrade quest names both the weapon it takes and the one it gives, so the
quests that make step N are the ones step N and step N-1 share; the first step's are
those it doesn't share with the next. One-time and repeatable come from IsRepeatable.

Usage: py data/gen_relic_actions.py
"""

from __future__ import annotations

import csv
import json
import re
from pathlib import Path

from obtain_lookup import _load as load_sheet

ROOT = Path(__file__).resolve().parent
LINES = ROOT / "extracted" / "relic_lines.json"
SHEETS = ROOT / "extracted" / "_sheets"
QUESTS = SHEETS / "Quest.csv"
OUT = ROOT / "extracted" / "relic_actions.json"
TRADES_OUT = ROOT / "extracted" / "relic_trades.json"
FATES_OUT = ROOT / "extracted" / "fate_farming.json"
BOOKS_OUT = ROOT / "extracted" / "zodiac_books.json"
GRIND_OUT = ROOT / "extracted" / "zodiac_grind.json"
TOMESTONES_OUT = ROOT / "extracted" / "tomestone_farming.json"
RESPLENDENT_OUT = ROOT / "extracted" / "resplendent_chain.json"
EXCHANGES_OUT = ROOT / "extracted" / "collectable_exchanges.json"
QUEST_ROW_BASE = 65536
MAIN_SCENARIO_SECTIONS = {0, 1}
# Lines whose quest matches were checked by hand; Zodiac also matches unrelated quests that show a relic.
CHECKED_LINES = {"Manderville Weapons", "Resistance Weapons", "Anima Weapons", "Phantom Weapons", "A Relic Reborn", "Splendorous Tools", "Skysteel Tools", "Lucis Tools", "Resplendent Tools"}
# Each job has its own quest for these steps; the quest whose reward is that job's relic.
PER_JOB_STEPS = {("A Relic Reborn", "Relic"), ("Lucis Tools", "Mastercraft")}
# NPC upgrades with no quest (Zodiac Zenith to Zeta); unrelated quests that show these weapons are ignored.
QUESTLESS_STEPS = {("A Relic Reborn", step) for step in ("Zenith", "Atma", "Animus", "Novus", "Nexus", "Zeta")} | {
    ("Skysteel Tools", "Skysteel +1"), ("Skysteel Tools", "Dragonsung"),  # traded at Denys
    ("Lucis Tools", "Supra"), ("Lucis Tools", "Lucis"),  # traded at Talan
    ("Resplendent Tools", "Resplendent")}  # traded at Limbeth
# One-time quests that open an NPC upgrade step (from the step notes); they run before the trade.
STEP_UNLOCKS = {
    ("A Relic Reborn", "Atma"): [1435],  # Up in Arms
    ("A Relic Reborn", "Animus"): [1436],  # Trials of the Braves
    ("A Relic Reborn", "Novus"): [1462, 1464],  # Celestial Radiance, Star Light, Star Bright
    ("A Relic Reborn", "Nexus"): [206],  # Mmmmmm, Soulglazed Relics
    ("A Relic Reborn", "Zeta"): [560],  # Rise and Shine
    ("Lucis Tools", "Supra"): [1423],  # Just Tooling Around
    ("Resplendent Tools", "Resplendent"): [3603],  # The Boutique Always Wins
}
# Quests whose PreviousQuest columns don't list what they need: His Dark Materia follows Wherefore Art Thou, Zodiac.
EXTRA_PREVIOUS = {361: [356]}
# Repeatable quests run for an item the step's quest takes; the item comes from the quest's Reward column.
ITEM_QUESTS = {("A Relic Reborn", "Zodiac"): [357, 358, 359, 360],
               ("Anima Weapons", "Complete"): [2397]}  # Some Assembly Required, for the Newborn Soulstone
# The step's own quest must first reach this sequence (2396 asks for the soulstone at 4, from its script and path).
ITEM_QUEST_SEQUENCES = {2397: 4}
TRADE_NPCS = {
    ("Lucis Tools", "Supra"): 1006972,  # Talan
    ("Lucis Tools", "Lucis"): 1006972,  # Talan
    ("Phantom Weapons", "Penumbrae"): 1053905,  # Dodokkuli
    ("Phantom Weapons", "Umbrae"): 1053905,
    ("Phantom Weapons", "Obscurum"): 1053905,
    ("Phantom Weapons", "Eclipticum"): 1053905,
    ("Phantom Weapons", "Occultum"): 1053905,
    ("Skysteel Tools", "Skysteel +1"): 1032900,  # Denys
    ("Skysteel Tools", "Dragonsung"): 1032900,
    ("A Relic Reborn", "Zenith"): 2002555,  # furnace object, not an NPC
    ("Eureka Weapons", "Base"): 1025047,  # Gerolt in Anemos
    ("Eureka Weapons", "Base +1"): 1025047,
    ("Eureka Weapons", "Base +2"): 1025047,
}
# Zodiac upgrades at Jalzahn are CustomTalk scripts (menu, relic choice, yes/no), not shops.
JALZAHN = 1008948
# Talk steps: (NPC, [(CustomTalk, menu option key or None, yes/no key or None)]). Option and yes/no keys are
# suffixes of the script's TEXT_<NAME>_ lines; with no option the NPC's menu entry is CustomTalk.MainOption.
TALK_STEPS = {
    ("A Relic Reborn", "Atma"): (JALZAHN, [(721061, None, "YESNO_MESSAGE")]),
    ("A Relic Reborn", "Animus"): (JALZAHN, [(721062, None, "YESNO_MESSAGE")]),
    ("A Relic Reborn", "Novus"): (JALZAHN, [(721069, None, "YESNO_MESSAGE")]),
    # Soulglaze the Novus, then trade it once full of light.
    ("A Relic Reborn", "Nexus"): (JALZAHN, [(721103, None, "YESNO_MESSAGE"), (721104, None, "YESNO_MESSAGE")]),
    # Later Zodiac weapons; the first comes from His Dark Materia. The 1.4% warning is only a scene: every answer succeeds.
    ("A Relic Reborn", "Zodiac"): (JALZAHN, [(721117, None, "YESNO_MESSAGE")]),
    ("A Relic Reborn", "Zeta"): (JALZAHN, [(721146, None, "YESNO_MESSAGE")]),
    # Eureka (Gerolt in each zone, from the zones' Lua scripts): the zone Gerolts have one event, so no NPC menu.
    ("Eureka Weapons", "Anemos"): (1025047, [(721346, "A1_000_002", None)]),
    ("Eureka Weapons", "Pagos"): (1025945, [(721388, "MENU_000_001", None)]),
    ("Eureka Weapons", "Pagos +1"): (1025945, [(721388, "MENU_000_001", None)]),
    ("Eureka Weapons", "Elemental"): (1025945, [(721388, "MENU_000_001", None)]),
    ("Eureka Weapons", "Elemental +1"): (1026494, [(721410, "A1_000_001", "Q4_000_000")]),
    ("Eureka Weapons", "Elemental +2"): (1026494, [(721410, "A1_000_001", "Q4_000_000")]),
    ("Eureka Weapons", "Pyros"): (1026494, [(721410, "A1_000_001", "Q4_000_000")]),
    ("Eureka Weapons", "Hydatos"): (1027119, [(721455, "A1_000_001", None)]),
    ("Eureka Weapons", "Hydatos +1"): (1027119, [(721455, "A1_000_001", None)]),
    ("Eureka Weapons", "Base (Physeos)"): (1027119, [(721455, "A1_000_001", None)]),
    ("Eureka Weapons", "Eureka"): (1027119, [(721455, "A1_000_001", None)]),
    ("Eureka Weapons", "Physeos"): (1027119, [(721455, "A1_000_002", None)]),
}
# Menu line that names both weapons, and questions asked in the scene after the hand-in.
TALK_EXTRAS = {721117: {"choice": "MENU_CHOICES", "scene": ["Q1_000_000", "Q2_000_000"]}}
# The Paladin's shield is a row of its own in this shop; it is only traded while the old one is held.
SHIELD_TRADES = {("A Relic Reborn", "Zenith"): (6266, 2306)}
# Shops opened from an NPC's talk script rather than listed in ENpcData: the Anemos Gerolt's script registers the
# job shops 1769820-1769834 as nested handlers; its "(<job>)" entry opens the current job's shop.
EUREKA_GEROLT = 1025047
SCRIPT_SHOPS = {EUREKA_GEROLT: ({*range(1769820, 1769835)}, 721346, "A1_000_001", ["A1_000_003", "A1_100_003"])}
JOB_BOUND_STEPS = {("Eureka Weapons", step) for step in ("Base", "Base +1", "Base +2", "Anemos")}
# NPCs the Level sheet doesn't place. Denys: quest 3849's path puts him 26 y from its issuer's Level row in 418.
# The Zenith furnace has no Level row either; it stands beside Gerolt, whose Level row is in 154.
NPC_TERRITORY_OVERRIDES = {1032900: 418, 2002555: 154}
EOBJ_FIRST_ID = 2000000
# These quests give the weapon from their script, so it isn't in their Reward or ScriptArg columns.
STEP_QUEST_OVERRIDES = {
    ("Anima Weapons", "Complete"): {2396},  # Born Again Anima
    ("Anima Weapons", "Lux"): {2404},  # Best Friends Forever
    ("A Relic Reborn", "Zodiac"): {361},  # His Dark Materia: the first Zodiac weapon; later ones are recreated at Jalzahn
    # Splendorous upgrades take and give tools through QuestClassJobReward, not the Quest sheet's item columns.
    ("Splendorous Tools", "Splendorous"): {4730},  # An Original Improvement
    ("Splendorous Tools", "Augmented"): {4731},  # A Dedicated Tool
    ("Splendorous Tools", "Crystalline"): {4732},  # An Adaptive Tool
    ("Splendorous Tools", "Chora-Zoi's"): {4768},  # A Tool of Her Own
    ("Splendorous Tools", "Brilliant"): {4769},  # A Tool without Compare
    ("Splendorous Tools", "Vrandtic"): {4803},  # A Tool for the Ages
    ("Splendorous Tools", "Lodestar"): {4804},  # Stand Tool, My Friend
    ("Skysteel Tools", "Skysteel"): {3848},  # Mislaid Plans: a coffer with the first class's tool
    ("Skysteel Tools", "Augmented Dragonsung"): {3893},  # Ever Skyward
    ("Skysteel Tools", "Skysung"): {3894},  # The Tools of Tomorrow
    ("Skysteel Tools", "Skybuilders'"): {3983},  # The Pinnacle of Possibility
}


def load_quests():
    with QUESTS.open(encoding="utf-8") as handle:
        reader = csv.reader(handle)
        header = next(reader)
        columns = {name: index for index, name in enumerate(header)}
        items = [index for name, index in columns.items()
                 if re.fullmatch(r"(Reward|OptionalItemReward)\[\d+\]|QuestParams\[\d+\]\.ScriptArg", name)]
        repeatable = columns["IsRepeatable"]
        name = columns["Name"]
        genre = columns["JournalGenre"]
        previous = [columns[f"PreviousQuest[{index}]"] for index in range(3)]
        quests = []
        links = {}
        for row in reader:
            if not row[0].isdigit() or not row[name].strip():
                continue
            quest_id = int(row[0]) - QUEST_ROW_BASE
            ids = {int(row[index]) for index in items if row[index].isdigit()}
            quests.append((quest_id, row[repeatable] == "True", ids))
            links[quest_id] = (
                [int(row[index]) - QUEST_ROW_BASE for index in previous if row[index] not in ("", "0")],
                int(row[genre] or 0),
                row[repeatable] == "True",
            )
        return quests, links


def main_scenario_genres():
    _, genres = load_sheet(SHEETS, "JournalGenre")
    _, categories = load_sheet(SHEETS, "JournalCategory")
    section = {int(row[0]): int(row[4]) for row in categories if row[0].isdigit() and row[4].isdigit()}
    return {int(row[0]) for row in genres
            if row[0].isdigit() and row[3].isdigit() and section.get(int(row[3])) in MAIN_SCENARIO_SECTIONS}


def prerequisites(step_ids, links, msq_genres):
    order, gates, seen = [], set(), set(step_ids)

    def walk(quest_id):
        for before in links.get(quest_id, ([], 0, False))[0]:
            if before in seen or before not in links:
                continue
            seen.add(before)
            _, genre, repeats = links[before]
            if genre in msq_genres:
                gates.add(before)
                continue
            walk(before)
            # A repeatable quest would upgrade another weapon; once done ever, it counts.
            if not repeats:
                order.append(before)

    for quest_id in sorted(step_ids):
        walk(quest_id)

    placed = set()
    for quest_id in order:
        missing = [before for before in links[quest_id][0]
                   if before in order and before not in placed]
        if missing:
            raise SystemExit(f"quest {quest_id} is listed before its prerequisites {missing}")
        placed.add(quest_id)
    return order, sorted(gates)


def quest_rewards():
    with QUESTS.open(encoding="utf-8") as handle:
        reader = csv.reader(handle)
        header = next(reader)
        rewards = [index for index, name in enumerate(header) if re.fullmatch(r"Reward\[\d+\]", name)]
        return {int(row[0]) - QUEST_ROW_BASE: {int(row[index]) for index in rewards if row[index].isdigit()}
                for row in reader if row[0].isdigit()}


def step_quests(line, quests):
    jobs = line["jobs"]
    ids = line["relicIds"]
    per_step = []
    for tier in range(len(line["steps"])):
        tier_ids = set(ids[tier * jobs:(tier + 1) * jobs])
        per_step.append({quest_id for quest_id, _, items in quests if items & tier_ids})
    return per_step


def build():
    lines = json.loads(LINES.read_text(encoding="utf-8"))
    quests, links = load_quests()
    for quest, extra in EXTRA_PREVIOUS.items():
        links[quest] = (links[quest][0] + extra, links[quest][1], links[quest][2])
    msq_genres = main_scenario_genres()
    repeatable = {quest_id: flag for quest_id, flag, _ in quests}
    rewards = quest_rewards()
    result = {}
    for line in lines:
        if line["collectType"] not in CHECKED_LINES:
            continue
        per_step = step_quests(line, quests)
        steps = {}
        for tier, name in enumerate(line["steps"]):
            if (line["collectType"], name) in QUESTLESS_STEPS:
                if unlocks := STEP_UNLOCKS.get((line["collectType"], name)):
                    order, gates = prerequisites(set(unlocks), links, msq_genres)
                    steps[name] = {"oneTime": [], "repeatable": [], "prerequisites": order + unlocks, "mainScenario": gates}
                continue
            if tier == 0:
                making = per_step[0] - (per_step[1] if len(per_step) > 1 else set())
            else:
                # Most upgrade quests name the weapon taken and the one given; Anima's name only the one given.
                making = (per_step[tier] & per_step[tier - 1]) or (per_step[tier] - per_step[tier - 1])
            making = STEP_QUEST_OVERRIDES.get((line["collectType"], name), making)
            if not making:
                raise SystemExit(f"{line['collectType']} / {name} matched no upgrade quest")
            chain = sorted(quest for quest in making if repeatable[quest])
            if len(chain) > 1:
                raise SystemExit(f"{line['collectType']} / {name}: more than one repeatable quest {chain}")
            order, gates = prerequisites(making, links, msq_genres)
            if (line["collectType"], name) in PER_JOB_STEPS:
                slots = []
                for slot in range(line["jobs"]):
                    relic = line["relicIds"][tier * line["jobs"] + slot]
                    own = [quest for quest in making if relic in rewards.get(quest, set())]
                    if len(own) != 1 or repeatable[own[0]]:
                        raise SystemExit(f"{line['collectType']} / {name} slot {slot}: {len(own)} one-time quests reward it")
                    slot_order, slot_gates = prerequisites(set(own), links, msq_genres)
                    slots.append({"oneTime": own, "repeatable": [], "prerequisites": slot_order, "mainScenario": slot_gates})
                steps[name] = {"oneTime": [], "repeatable": [], "prerequisites": [], "mainScenario": [], "slots": slots}
                continue
            item_quests = []
            for quest in ITEM_QUESTS.get((line["collectType"], name), []):
                given = sorted(rewards.get(quest, set()) - {0})
                if len(given) != 1 or not repeatable[quest]:
                    raise SystemExit(f"{line['collectType']} / {name}: item quest {quest} must be repeatable with one reward")
                item_quests.append({"quest": quest, "item": given[0]})
                if sequence := ITEM_QUEST_SEQUENCES.get(quest):
                    item_quests[-1]["fromSequence"] = sequence
            steps[name] = {
                "itemQuests": item_quests,
                "oneTime": sorted(quest for quest in making if not repeatable[quest]),
                "repeatable": chain,
                "prerequisites": order,
                "mainScenario": gates,
            }
        if steps:
            result[line["collectType"]] = steps
    return result


# The game opens ShopExchangeItem when Unknown3 is off or UseCurrencyType is 2 or 3 (IDA 0x141768DC0).
def opens_item_exchange(row, columns):
    return row[columns["Unknown3"]] != "True" or int(row[columns["UseCurrencyType"]] or 0) & 0xFE == 2


def shop_offers():
    header, rows = load_sheet(SHEETS, "SpecialShop")
    columns = {name: index for index, name in enumerate(header)}
    offers = {}
    for row in rows:
        if not row[0].isdigit() or not opens_item_exchange(row, columns):
            continue
        for slot in range(60):
            if f"Item[{slot}].Item[0]" not in columns:
                break
            receive = int(row[columns[f"Item[{slot}].Item[0]"]] or 0)
            if receive:
                costs = {int(row[columns[f"Item[{slot}].ItemCost[{index}]"]] or 0) for index in range(3)} - {0}
                offers.setdefault(receive, []).append((int(row[0]), sorted(costs)))
    return offers


def npc_territory(npc):
    if npc in NPC_TERRITORY_OVERRIDES:
        return NPC_TERRITORY_OVERRIDES[npc]
    header, rows = load_sheet(SHEETS, "Level")
    columns = {name: index for index, name in enumerate(header)}
    territories = {int(row[columns["Territory"]]) for row in rows if row[columns["Object"]] == str(npc)}
    if len(territories) != 1:
        raise SystemExit(f"NPC {npc} has {len(territories)} territories in Level")
    return territories.pop()


def npc_events(npc):
    if npc >= EOBJ_FIRST_ID:
        header, rows = load_sheet(SHEETS, "EObj")
        data = header.index("Data")
        return {int(row[data]) for row in rows if row[0] == str(npc)}
    header, rows = load_sheet(SHEETS, "ENpcBase")
    columns = [index for index, name in enumerate(header) if re.fullmatch(r"ENpcData\[\d+\]", name)]
    row = next(row for row in rows if row[0] == str(npc))
    return {int(row[index]) for index in columns if row[index] not in ("", "0")}


# From the journal text of the quest Up in Arms (66971), which names the zone of each Atma.
ATMA_ZONES = {
    "Lion": "Outer La Noscea", "Water-bearer": "Upper La Noscea", "Ram": "Middle La Noscea", "Crab": "Western La Noscea",
    "Fish": "Lower La Noscea", "Bull": "Eastern Thanalan", "Scales": "Central Thanalan", "Twins": "Western Thanalan",
    "Scorpion": "Southern Thanalan", "Archer": "North Shroud", "Goat": "East Shroud", "Maiden": "Central Shroud",
}
LUMINOUS_ZONES = {
    "Wind": "The Sea of Clouds", "Fire": "Azys Lla", "Lightning": "The Churning Mists",
    "Ice": "Coerthas Western Highlands", "Earth": "The Dravanian Forelands", "Water": "The Dravanian Hinterlands",
}
# Server-side drops, from consolegameswiki (2026-12-20). Only the first three are certain, on a gold rating.
FATE_DROPS = {
    "Tortured Memory of the Dying": ["The Sea of Clouds", "Coerthas Western Highlands"],
    "Sorrowful Memory of the Dying": ["The Dravanian Forelands", "The Churning Mists"],
    "Harrowing Memory of the Dying": ["Azys Lla", "The Dravanian Hinterlands"],
    "Verdigris Demiatma": ["Kozama'uka"],
}
REGION_DROPS = {"Haunting Memory of the Dying": "Gyr Abania", "Vexatious Memory of the Dying": "Othard"}
# Best first. The memories and Raw Emotion only drop in synced runs; whether Duty Support counts is unknown.
DUTY_DROPS = {
    "Bitter Memory of the Dying": [(141, "Support"), (38, "Support")],
    "Raw Emotion": [(247, "Support"), (611, "Support")],
    "Crystal Paste": [(1066, "Variant")],
}
OVERWORLD = "1"
ESCORT_RULE = "3"

# Occult Crescent drops are server-side. Demiatma: BOCCHI's table, matched against the wiki (2026-12-10);
# Dispellers and Crystal Paste: wiki tables. Fate ids are Fate rows, CE ids DynamicEvent rows.
SOUTH_HORN = {"territory": 1252, "content": 1018}
NORTH_HORN = {"territory": 1346, "content": 1093}
OCCULT_DROPS = {
    "Azurite Demiatma": (SOUTH_HORN, [1962, 1963, 1970], [33, 35, 36]),
    "Verdigris Demiatma": (SOUTH_HORN, [1968, 1969, 1977], [37]),
    "Malachite Demiatma": (SOUTH_HORN, [1966], [38, 39, 47]),
    "Realgar Demiatma": (SOUTH_HORN, [1965, 1967], [41, 43, 45]),
    "Caput Mortuum Demiatma": (SOUTH_HORN, [1972], [40, 42, 46]),
    "Orpiment Demiatma": (SOUTH_HORN, [1964, 1971, 1976], [34, 44]),
    "Crystal Paste": (SOUTH_HORN, [], list(range(33, 48))),
    "Phantom Dispeller α": (NORTH_HORN, [2074, 2077, 2081, 2082], [49, 52, 55, 59, 62]),
    "Phantom Dispeller β": (NORTH_HORN, [2073, 2075, 2078, 2080, 2084], [51, 53, 54, 57, 60]),
    "Phantom Dispeller γ": (NORTH_HORN, [2072, 2076, 2079, 2083], [50, 56, 58, 61, 63]),
}


def overworld_zones():
    header, rows = load_sheet(SHEETS, "TerritoryType")
    columns = {name: index for index, name in enumerate(header)}
    _, places = load_sheet(SHEETS, "PlaceName")
    names = {row[0]: row[1] for row in places}
    zones = {}
    for row in rows:
        if row[columns["TerritoryIntendedUse"]] == OVERWORLD:
            zones[int(row[0])] = (names.get(row[columns["PlaceNameRegion"]], ""), names.get(row[columns["PlaceName"]], ""))
    return zones


def build_fates(lines):
    zones = overworld_zones()
    extra = json.loads((ROOT / "extracted" / "tool_extra_materials.json").read_text(encoding="utf-8"))
    ids = {row["material"]: row["materialIds"][0] for rows in extra.values() for row in rows if row.get("materialIds")}
    by_name = {name: zone for zone, (_, name) in zones.items()}
    items = {}
    for sign, zone_name in ATMA_ZONES.items():
        items[ids[f"Atma of the {sign}"]] = {"zones": [by_name[zone_name]]}
    for element, zone_name in LUMINOUS_ZONES.items():
        items[ids[f"Luminous {element} Crystal"]] = {"zones": [by_name[zone_name]]}
    for material, zone_names in FATE_DROPS.items():
        items[ids[material]] = {"zones": [by_name[name] for name in zone_names]}
    for material, region in REGION_DROPS.items():
        items[ids[material]] = {"zones": [zone for zone, (zone_region, _) in zones.items() if zone_region == region]}
    cfc_header, cfcs = load_sheet(SHEETS, "ContentFinderCondition")
    cfcs = {row[0]: dict(zip(cfc_header, row)) for row in cfcs}
    duties = {}
    for material, contents in DUTY_DROPS.items():
        rows = [(cfcs[str(content)], mode) for content, mode in contents]
        duties[str(ids[material])] = [
            {"content": int(cfc["#"]), "territory": int(cfc["TerritoryType"]), "level": int(cfc["ClassJobLevelRequired"]),
             "itemLevel": int(cfc["ItemLevelRequired"]), "mode": mode} for cfc, mode in rows]
    quests = {row["material"]: row.get("unlockQuest") for rows in extra.values() for row in rows}
    _, fates = load_sheet(SHEETS, "Fate")
    fate_ids = {int(row[0]) for row in fates if row[0].isdigit()}
    occult = {}
    for material, (horn, fate_list, ce_list) in OCCULT_DROPS.items():
        if material not in ids or not quests.get(material):
            raise SystemExit(f"Occult drop {material}: not a one-time material with an unlock quest")
        if missing := [fate for fate in fate_list if fate not in fate_ids]:
            raise SystemExit(f"Occult drop {material}: no Fate rows {missing}")
        occult[str(ids[material])] = {**horn, "quest": quests[material], "fates": fate_list, "criticalEncounters": ce_list}
    return {
        "occult": occult,
        "duties": duties,
        # acceptFirst: the drops only appear while the stage's own quest is active.
        "steps": {
            "A Relic Reborn": {"Atma": {"equipPrevious": True, "acceptFirst": False}},
            "Anima Weapons": {"Animated": {"equipPrevious": False, "acceptFirst": True}},
            "Resistance Weapons": {
                "Augmented": {"equipPrevious": False, "acceptFirst": True},
                "Recollection": {"equipPrevious": False, "acceptFirst": True},
                "Augmented Law's Order": {"equipPrevious": False, "acceptFirst": False},
                "Blade's": {"equipPrevious": False, "acceptFirst": True},
            },
            "Phantom Weapons": {
                "Penumbrae": {"equipPrevious": False, "acceptFirst": False},
                "Obscurum": {"equipPrevious": False, "acceptFirst": False},
            },
        },
        "items": {str(item): entry for item, entry in items.items()},
        # The Fate sheet's Rule 3 rows are escorts ("Run Like a Flame", "Absolutely, Positively"); skipped when farming.
        "escortRule": int(ESCORT_RULE),
    }


DUNGEON_CONTENT = "2"


def column(header, rows, name):
    index = header.index(name)
    return {row[0]: row[index] for row in rows}


# Trials of the Braves books (RelicNote rows): slots match UIState.RelicNote's MonsterProgress / ObjectiveProgress bits.
def build_books():
    note_header, notes = load_sheet(SHEETS, "RelicNote")
    target_header, targets = load_sheet(SHEETS, "MonsterNoteTarget")
    targets = {row[0]: dict(zip(target_header, row)) for row in targets}
    territory_header, territories = load_sheet(SHEETS, "TerritoryType")
    territories = [dict(zip(territory_header, row)) for row in territories]
    cfc_header, cfcs = load_sheet(SHEETS, "ContentFinderCondition")
    cfcs = {row[0]: dict(zip(cfc_header, row)) for row in cfcs}
    leve_header, leves = load_sheet(SHEETS, "Leve")
    leves = {row[0]: dict(zip(leve_header, row)) for row in leves}
    level_header, levels = load_sheet(SHEETS, "Level")
    levels = {row[0]: dict(zip(level_header, row)) for row in levels}
    _, places = load_sheet(SHEETS, "PlaceName")
    # The book names its dungeon by a place name; reworked and Hard dungeons only match it by the duty's own name.
    def key(name):
        name = name.replace("\u2013", "-").casefold()
        return name[4:] if name.startswith("the ") else name

    place_names = {row[0]: key(row[1]) for row in places}
    overworld = {}
    for territory in territories:
        if territory["TerritoryIntendedUse"] == OVERWORLD:
            overworld.setdefault(territory["PlaceName"], []).append(int(territory["#"]))
    dungeons = {key(cfc["Name"]): (int(cfc["#"]), int(cfc["TerritoryType"]), int(cfc["ClassJobLevelRequired"]))
                for cfc in cfcs.values() if cfc["ContentType"] == DUNGEON_CONTENT and cfc["Name"]}
    books = {}
    for row in notes:
        note = dict(zip(note_header, row))
        if note["EventItem"] in ("", "0"):
            continue
        book = {"eventItem": int(note["EventItem"]), "kills": [], "dungeons": [], "fates": [], "leves": []}
        for slot in range(10):
            target = targets[note[f"MonsterNoteTargetCommon[{slot}]"]]
            zones = sorted({zone for i in range(3) for zone in overworld.get(target[f"PlaceNameZone[{i}]"], [])})
            if not zones:
                raise SystemExit(f"RelicNote {row[0]}: kill target {target['#']} has no overworld zone")
            book["kills"].append({"bnpcName": int(target["BNpcName"]), "count": int(note[f"MonsterCount[{slot}]"]), "territories": zones})
        for slot in range(3):
            target = targets[note[f"MonsterNoteTargetNM[{slot}]"]]
            place = place_names.get(target["PlaceNameLocation[0]"], "")
            if place not in dungeons:
                raise SystemExit(f"RelicNote {row[0]}: dungeon target {target['#']} has no dungeon")
            content, territory, level = dungeons[place]
            book["dungeons"].append({"bnpcName": int(target["BNpcName"]), "content": content, "territory": territory, "level": level})
        for slot in range(3):
            book["fates"].append({"fate": int(note[f"Fate[{slot}]"]), "territory": int(note[f"PlaceNameFate[{slot}]"])})
        for slot in range(3):
            leve = leves[note[f"Leve[{slot}]"]]
            levemete = levels[leve["LevelLevemete"]]
            book["leves"].append({"leve": int(leve["#"]), "type": int(leve["LeveAssignmentType"]),
                                  "levemete": int(levemete["Object"]), "territory": int(levemete["Territory"])})
        books[row[0]] = book
    if len(books) != 9:
        raise SystemExit(f"Expected 9 Trials of the Braves books, found {len(books)}")
    return books


GRIND_CONTENT = [5, 1, 2, 110, 63, 67]
REMON = 1011791
MAHATMA_TALK = 721147


def build_grind():
    cfc_header, cfcs = load_sheet(SHEETS, "ContentFinderCondition")
    cfcs = {row[0]: dict(zip(cfc_header, row)) for row in cfcs}
    duties = []
    for content in GRIND_CONTENT:
        cfc = cfcs[str(content)]
        duties.append({"content": content, "territory": int(cfc["TerritoryType"]), "level": int(cfc["ClassJobLevelRequired"]),
                       "contentType": int(cfc["ContentType"])})
    talks = custom_talks()
    if MAHATMA_TALK not in npc_events(REMON):
        raise SystemExit(f"Remon {REMON} has no CustomTalk {MAHATMA_TALK}")
    return {"duties": duties,
            "mahatma": {"npc": REMON, "territory": npc_territory(REMON), "customTalk": MAHATMA_TALK, "script": script_path(talks[MAHATMA_TALK])}}


# InstanceContent's reward columns A, B and C are tomestones 1, 2 and 3 (Duty Support window, IDA 0x140D7EC70).
TOMESTONE_REWARDS = {1: "A", 2: "B", 3: "C"}


def build_tomestones():
    """What each relic material bought with tomestones costs, and the Duty Support duties that pay each tomestone, best first."""
    material_rows = json.loads((ROOT / "extracted" / "tool_extra_materials.json").read_text(encoding="utf-8"))
    wanted = {item for rows in material_rows.values() for row in rows if row.get("obtainVia") == "Tomestones" for item in row["materialIds"]}
    header, rows = load_sheet(SHEETS, "SpecialShop")
    columns = {name: index for index, name in enumerate(header)}
    offers = {}
    for row in rows:
        for slot in range(60):
            if f"Item[{slot}].Item[0]" not in columns:
                break
            item = int(row[columns[f"Item[{slot}].Item[0]"]] or 0)
            if item not in wanted or row[columns[f"Item[{slot}].CostType[0]"]] != "2" or int(row[columns[f"Item[{slot}].ItemCost[1]"]] or 0):
                continue
            if int(row[columns[f"Item[{slot}].ReceiveCount[0]"]]) != 1:
                raise SystemExit(f"SpecialShop {row[0]} sells item {item} in bundles")
            offers.setdefault(item, set()).add(
                (int(row[columns[f"Item[{slot}].ItemCost[0]"]]), int(row[columns[f"Item[{slot}].CurrencyCost[0]"]])))
    for item in sorted(wanted):
        if len(offers.get(item, ())) != 1:
            raise SystemExit(f"Item {item} has {len(offers.get(item, ()))} tomestone prices")
    prices = {item: next(iter(offers[item])) for item in sorted(wanted)}

    header, rows = load_sheet(SHEETS, "TomestonesItem")
    items = {}
    for row in rows:
        items.setdefault(int(row[header.index("Tomestones")] or 0), []).append(int(row[header.index("Item")]))
    used = sorted({tomestone for tomestone, _ in prices.values()})
    if any(len(items.get(tomestone, [])) != 1 for tomestone in used):
        raise SystemExit(f"Tomestones {used} don't each have one item")

    header, rows = load_sheet(SHEETS, "DawnContent")
    support = {row[header.index("Content")] for row in rows} - {"0"}
    header, rows = load_sheet(SHEETS, "ContentFinderCondition")
    cfcs = {row[0]: dict(zip(header, row)) for row in rows}
    header, rows = load_sheet(SHEETS, "InstanceContent")
    instances = {row[0]: dict(zip(header, row)) for row in rows}
    duties = {tomestone: [] for tomestone in used}
    for content in sorted(support, key=int):
        cfc = cfcs[content]
        # Old copies of a duty point at the same ContentFinderCondition with other rewards, so follow its own link.
        instance = instances[cfc["Content"]]
        if cfc["ContentLinkType"] != "1" or instance["ContentFinderCondition"] != content:
            raise SystemExit(f"Duty Support content {content} has no InstanceContent of its own")
        for tomestone, found in duties.items():
            column = TOMESTONE_REWARDS[tomestone]
            reward = int(instance[f"FinalBossCurrency{column}"]) + sum(int(instance[f"BossCurrency{column}[{boss}]"]) for boss in range(5))
            if reward:
                found.append({"content": int(content), "territory": int(cfc["TerritoryType"]), "level": int(cfc["ClassJobLevelRequired"]),
                              "itemLevel": int(cfc["ItemLevelRequired"]), "reward": reward})
    for found in duties.values():
        found.sort(key=lambda duty: (-duty["reward"], -duty["level"], -duty["itemLevel"]))
    return {"items": {tomestone: items[tomestone][0] for tomestone in used},
            "prices": {item: {"tomestone": tomestone, "cost": cost} for item, (tomestone, cost) in prices.items()}, "duties": duties}


# Collectables traded for upgrade components at a CollectablesShop (Splendorous: Quinnana's Trade Goods Exchange).
COLLECTABLE_EXCHANGES = {
    "Splendorous Tools": {None: (1045069, 3866631)},  # Quinnana
    "Skysteel Tools": {"Augmented Dragonsung": (1032900, 3866625), "Skysung": (1032900, 3866625),  # Denys
                       "Skybuilders'": (1035014, 3866628)},  # Spanner
}
ITEM_EXCHANGE_NPCS = {1770303: 1032900, 1770332: 1035014}  # Denys gobbiegoo; Spanner (PreHandler 3539057) parts


def item_exchange_offers():
    header, rows = load_sheet(SHEETS, "SpecialShop")
    columns = {name: index for index, name in enumerate(header)}
    offers = {}
    for row in rows:
        if not row[0].isdigit() or int(row[0]) not in ITEM_EXCHANGE_NPCS:
            continue
        if not opens_item_exchange(row, columns):
            raise SystemExit(f"SpecialShop {row[0]} doesn't open the item exchange window the runner drives")
        for slot in range(60):
            if f"Item[{slot}].Item[0]" not in columns:
                break
            receive = int(row[columns[f"Item[{slot}].Item[0]"]] or 0)
            cost = int(row[columns[f"Item[{slot}].ItemCost[0]"]] or 0)
            if receive and cost:
                offers.setdefault(receive, []).append({
                    "shop": int(row[0]), "costItem": cost, "costCount": int(row[columns[f"Item[{slot}].CurrencyCost[0]"]] or 0),
                    "receiveCount": int(row[columns[f"Item[{slot}].ReceiveCount[0]"]] or 1)})
    return offers
CRAFTER_GATHERER_CATEGORY = 9  # QuestClassJobReward subrow i is ClassJobCategory 9 + i = CRP ... FSH


# Limbeth has no Level row; Eulmore's planevent.lgb places her (2026-12-12).
LIMBETH, EULMORE = 1027566, 820
RESPLENDENT_SHOP, RESPLENDENT_TOOL_SHOP = 3866630, 1770333


def build_resplendent(line):
    """Crafters only: material A to C, the component each makes, what it trades for, and the final material the tool costs."""
    def rows_of(name):
        header, rows = load_sheet(SHEETS, name)
        return [dict(zip(header, row)) for row in rows]

    if not {RESPLENDENT_SHOP, RESPLENDENT_TOOL_SHOP} <= npc_events(LIMBETH):
        raise SystemExit("Limbeth doesn't offer both Resplendent shops")
    header, shops = load_sheet(SHEETS, "SpecialShop")
    columns = {name: index for index, name in enumerate(header)}
    tool_shop = next(row for row in shops if row[0] == str(RESPLENDENT_TOOL_SHOP))
    if not opens_item_exchange(tool_shop, columns):
        raise SystemExit("Limbeth's tool shop doesn't open the item exchange window the runner drives")
    tool_costs = {int(tool_shop[columns[f"Item[{slot}].Item[0]"]] or 0):
                  (int(tool_shop[columns[f"Item[{slot}].ItemCost[0]"]] or 0), int(tool_shop[columns[f"Item[{slot}].CurrencyCost[0]"]] or 0))
                  for slot in range(60) if f"Item[{slot}].Item[0]" in columns}
    shop = next(row for row in rows_of("CollectablesShop") if row["#"] == str(RESPLENDENT_SHOP))
    refines = {row["#"]: row for row in rows_of("CollectablesShopRefine")}
    rewards = {row["#"]: row for row in rows_of("CollectablesShopRewardItem")}
    shop_items, recipes = rows_of("CollectablesShopItem"), rows_of("Recipe")
    slots = []
    for slot in range(8):
        final, need = tool_costs[line["relicIds"][slot]]
        made_from = {}
        for entry in shop_items:
            if entry["#"].split(".")[0] != shop[f"ShopItems[{slot}]"] or entry["Item"] in ("", "0"):
                continue
            recipe = next(row for row in recipes if row["ItemResult"] == entry["Item"] and row["CraftType"] == str(slot))
            # Items 2-19 are crystals.
            parts = [(int(recipe[f"Ingredient[{index}]"]), int(recipe[f"AmountIngredient[{index}]"])) for index in range(8)
                     if int(recipe[f"Ingredient[{index}]"] or 0) > 19]
            reward, refine = rewards[entry["CollectablesShopRewardScrip"]], refines[entry["CollectablesShopRefine"]]
            if len(parts) != 1:
                raise SystemExit(f"Resplendent component {entry['Item']} takes {len(parts)} materials")
            made_from[int(reward["Item"])] = {
                "material": parts[0][0], "perCraft": parts[0][1], "component": int(entry["Item"]),
                "minCollectability": int(refine["LowCollectability"]), "best": max(int(reward[f"Reward{tier}"]) for tier in ("Low", "Mid", "High"))}
        tiers, gives = [], final
        while gives in made_from:
            tiers.insert(0, made_from.pop(gives))
            gives = tiers[0]["material"]
        best = {tier.pop("best") for tier in tiers}
        if len(tiers) != 3 or made_from or len(best) != 1 or any(tier["perCraft"] > max(best) for tier in tiers):
            raise SystemExit(f"Resplendent slot {slot}: the components don't form one chain to the final material")
        slots.append({"tiers": tiers, "final": final, "need": need, "bestReward": best.pop()})
    return {"npc": LIMBETH, "territory": EULMORE, "shop": RESPLENDENT_SHOP, "toolShop": RESPLENDENT_TOOL_SHOP, "slots": slots}


def build_exchanges(actions):
    lines = {line["collectType"]: line for line in json.loads(LINES.read_text(encoding="utf-8"))}
    quest_header, quests = load_sheet(SHEETS, "Quest")
    reward_column = quest_header.index("Reward[0]")
    quest_reward = {int(row[0]) - QUEST_ROW_BASE: row[reward_column] for row in quests if row[0].isdigit()}
    qcjr_header, qcjr = load_sheet(SHEETS, "QuestClassJobReward")
    qcjr = {row[0]: dict(zip(qcjr_header, row)) for row in qcjr}
    shop_header, shops = load_sheet(SHEETS, "CollectablesShop")
    shops = {row[0]: dict(zip(shop_header, row)) for row in shops}
    item_header, shop_items = load_sheet(SHEETS, "CollectablesShopItem")
    shop_items = [dict(zip(item_header, row)) for row in shop_items]
    refine_header, refines = load_sheet(SHEETS, "CollectablesShopRefine")
    refines = {row[0]: dict(zip(refine_header, row)) for row in refines}
    reward_header, rewards = load_sheet(SHEETS, "CollectablesShopRewardItem")
    rewards = {row[0]: dict(zip(reward_header, row)) for row in rewards}
    item_offers = item_exchange_offers()
    # Items the step's material rows already gather must not be planned twice.
    material_rows = json.loads((ROOT / "extracted" / "tool_extra_materials.json").read_text(encoding="utf-8"))
    listed = {(row["step"], item) for rows in material_rows.values() for row in rows for item in row.get("materialIds", [])}
    result = {}
    for collect_type, shops_by_step in COLLECTABLE_EXCHANGES.items():
        line = lines[collect_type]
        steps = {}
        for tier, step in enumerate(line["steps"]):
            repeatable = actions[collect_type].get(step, {}).get("repeatable", [])
            npc, shop = shops_by_step.get(step) or shops_by_step.get(None) or (0, 0)
            if not repeatable or not shop:
                continue
            if shop not in npc_events(npc):
                raise SystemExit(f"{collect_type} / {step}: NPC {npc} has no CollectablesShop {shop}")
            row = quest_reward[repeatable[0]]
            slots = []
            for slot in range(line["jobs"]):
                reward = qcjr[f"{row}.{slot}"]
                if int(reward["ClassJobCategory"]) != CRAFTER_GATHERER_CATEGORY + slot:
                    raise SystemExit(f"{collect_type} / {step}: QuestClassJobReward {row}.{slot} isn't slot {slot}'s class")
                if int(reward["RewardItem[0]"]) != line["relicIds"][tier * line["jobs"] + slot]:
                    raise SystemExit(f"{collect_type} / {step} slot {slot}: the quest doesn't give that class's tool")
                sources = {}
                shop_row = shops[str(shop)][f"ShopItems[{slot}]"]
                for entry in shop_items:
                    if entry["#"].split(".")[0] != shop_row or entry["Item"] in ("", "0"):
                        continue
                    gives = rewards[entry["CollectablesShopRewardScrip"]]
                    refine = refines[entry["CollectablesShopRefine"]]
                    tiers = [(int(refine[f"{level}Collectability"]), int(gives[f"Reward{level}"])) for level in ("Low", "Mid", "High")]
                    tiers = [(minimum, count) for minimum, count in tiers if minimum > 0 and count > 0]
                    best_min, best_count = max(tiers, key=lambda tier_reward: tier_reward[1])
                    sources.setdefault(int(gives["Item"]), []).append({
                        "collectable": int(entry["Item"]), "minCollectability": best_min, "perCollectable": best_count,
                        "lower": [{"minCollectability": minimum, "count": count} for minimum, count in sorted(tiers) if minimum < best_min and count < best_count],
                        "requiredQuest": int(entry["RequiredQuest"] or 0)})
                components, exchanges, gathered = [], [], []
                for index in range(1, 4):
                    item, need = int(reward[f"RequiredItem[{index}]"]), int(reward[f"RequiredAmount[{index}]"])
                    if item == 0:
                        continue
                    if item in sources:
                        components.append({"item": item, "need": need, "sources": sources[item]})
                    elif item in item_offers:
                        offer = item_offers[item][0]
                        npc_for_shop = ITEM_EXCHANGE_NPCS[offer["shop"]]
                        exchanges.append({"item": item, "need": need, **offer, "npc": npc_for_shop, "territory": npc_territory(npc_for_shop)})
                    elif (step, item) not in listed:
                        gathered.append({"item": item, "need": need})
                slots.append({"components": components, "itemExchanges": exchanges, "gathered": gathered})
            steps[step] = {"npc": npc, "territory": npc_territory(npc), "shop": shop, "slots": slots}
        result[collect_type] = {"steps": steps}
    return result


def custom_talks():
    header, rows = load_sheet(SHEETS, "CustomTalk")
    name = header.index("Name")
    return {int(row[0]): row[name] for row in rows if row[0].isdigit()}


def script_path(name):
    return f"custom/{int(name.rsplit('_', 1)[1]) // 100:03d}/{name}"


def build_talks(lines, result):
    talks = custom_talks()
    for (collect_type, step), (npc, entries) in TALK_STEPS.items():
        line = lines[collect_type]
        tier = line["steps"].index(step)
        events = npc_events(npc)
        scripts = []
        for talk, option, question in entries:
            if talk not in events or talk not in talks:
                raise SystemExit(f"{collect_type} / {step}: NPC {npc} has no CustomTalk {talk}")
            entry = {"customTalk": talk, "script": script_path(talks[talk])}
            if option:
                entry["option"] = option
            if question:
                entry["question"] = question
            scripts.append(entry | TALK_EXTRAS.get(talk, {}))
        slots = [{"shop": 0, "item": line["relicIds"][tier * line["jobs"] + slot], "before": []} for slot in range(line["jobs"])]
        result.setdefault(collect_type, {})[step] = {
            "npc": npc, "territory": npc_territory(npc), "talks": scripts, "slots": slots,
            "jobBound": (collect_type, step) in JOB_BOUND_STEPS,
        }


def build_trades():
    lines = {line["collectType"]: line for line in json.loads(LINES.read_text(encoding="utf-8"))}
    offers = shop_offers()
    result = {}
    for (collect_type, step), npc in TRADE_NPCS.items():
        line = lines[collect_type]
        tier = line["steps"].index(step)
        territory = npc_territory(npc)
        events = npc_events(npc)
        slots = []
        for slot in range(line["jobs"]):
            item = line["relicIds"][tier * line["jobs"] + slot]
            if len(offers.get(item, [])) != 1:
                raise SystemExit(f"{collect_type} / {step}: item {item} has {len(offers.get(item, []))} shop offers")
            shop, costs = offers[item][0]
            script_shops = SCRIPT_SHOPS.get(npc)
            if shop not in events and not (script_shops and shop in script_shops[0]):
                raise SystemExit(f"{collect_type} / {step}: NPC {npc} doesn't offer shop {shop}")
            # A cost the same shop also sells (Talan's seals) is exchanged first.
            # A previous-stage relic is handed in, never bought again.
            before = [{"shop": shop, "item": cost} for cost in costs
                      if cost not in line["relicIds"] and any(other == shop for other, _ in offers.get(cost, []))]
            if line["jobList"][slot] == "PLD" and (shield := SHIELD_TRADES.get((collect_type, step))):
                given, taken = shield
                if not any(other == shop and taken in cost for other, cost in offers.get(given, [])):
                    raise SystemExit(f"{collect_type} / {step}: shop {shop} doesn't trade {taken} for {given}")
                before.append({"shop": shop, "item": given, "cost": taken})
            slots.append({"shop": shop, "item": item, "before": before})
        entry = {"npc": npc, "territory": territory, "slots": slots, "jobBound": (collect_type, step) in JOB_BOUND_STEPS}
        if npc in SCRIPT_SHOPS:
            _, talk, option, excluded = SCRIPT_SHOPS[npc]
            entry["menu"] = {"script": script_path(custom_talks()[talk]), "option": option, "notOptions": excluded}
        result.setdefault(collect_type, {})[step] = entry
    build_talks(lines, result)
    return result


def main():
    lines = {line["collectType"]: line for line in json.loads(LINES.read_text(encoding="utf-8"))}
    FATES_OUT.write_text(json.dumps(build_fates(lines), indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    BOOKS_OUT.write_text(json.dumps(build_books(), indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    GRIND_OUT.write_text(json.dumps(build_grind(), indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    TOMESTONES_OUT.write_text(json.dumps(build_tomestones(), indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    RESPLENDENT_OUT.write_text(json.dumps(build_resplendent(lines["Resplendent Tools"]), indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    trades = build_trades()
    TRADES_OUT.write_text(json.dumps(trades, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    result = build()
    OUT.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    EXCHANGES_OUT.write_text(json.dumps(build_exchanges(result), indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {OUT.name}: {sum(len(steps) for steps in result.values())} steps in {len(result)} lines")


if __name__ == "__main__":
    main()
