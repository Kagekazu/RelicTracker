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
QUEST_ROW_BASE = 65536
MAIN_SCENARIO_SECTIONS = {0, 1}
# Lines whose quest matches were checked by hand; Zodiac also matches unrelated quests that show a relic.
CHECKED_LINES = {"Manderville Weapons"}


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
    msq_genres = main_scenario_genres()
    repeatable = {quest_id: flag for quest_id, flag, _ in quests}
    result = {}
    for line in lines:
        if line["collectType"] not in CHECKED_LINES:
            continue
        per_step = step_quests(line, quests)
        steps = {}
        for tier, name in enumerate(line["steps"]):
            if tier == 0:
                making = per_step[0] - (per_step[1] if len(per_step) > 1 else set())
            else:
                making = per_step[tier] & per_step[tier - 1]
            if not making:
                raise SystemExit(f"{line['collectType']} / {name} matched no upgrade quest")
            order, gates = prerequisites(making, links, msq_genres)
            steps[name] = {
                "oneTime": sorted(quest for quest in making if not repeatable[quest]),
                "repeatable": sorted(quest for quest in making if repeatable[quest]),
                "prerequisites": order,
                "mainScenario": gates,
            }
        if steps:
            result[line["collectType"]] = steps
    return result


def main():
    result = build()
    OUT.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {OUT.name}: {sum(len(steps) for steps in result.values())} steps in {len(result)} lines")


if __name__ == "__main__":
    main()
