"""
Rewrites the five DoH/DoL tool-line entries in data/extracted/relic_step_notes.json with
discipline-tagged step notes. Text before the first [[tag]] is shared intro shown to every job;
[[Crafters]] / [[Gatherers]] / [[Fisher]] sections are shown only to the matching discipline
(slots 0-7 / 8-9 / 10) - see PluginUI.Detail.NoteForDiscipline. Weapon/armor notes in the same
file are left untouched. Re-run after editing; do not hand-edit these five entries in the JSON.
"""
import json, os

def N(*lines):
    """One note from its lines. Markup (drawn by PluginUI.DrawNote): "1. " numbered step, "- " bullet,
    "Tip: " tip, a short line ending in ':' is a sub-heading. [[Crafters]] / [[Gatherers]] / [[Fisher]]
    start a discipline section; text before the first tag is shown to every job."""
    return "\n".join(lines)

TOOL_NOTES = {
 "Lucis Tools": {
  "_line": N(
   "ARR Disciple of the Hand & Land relic tools. Start 'Just Tooling Around' from Guiding Star in Mor Dhona (X:21.9, Y:6.9).",
   "Three stages: Mastercraft (IL55) → Supra (IL75) → Lucis (IL90)."),
  "Mastercraft": N(
   "IL55.",
   "Lost it? A Calamity Salvager sells a replacement for 1,000 gil once you finish the class quest."),
  "Supra": N(
   "IL75 (patch 2.3). Talan is at X:21.9, Y:6.8 in Mor Dhona.",
   "[[Crafters]]",
   "The class item is made from a gathered material (mostly an Unspoiled Node item), then combined with the 2 Fieldcraft Demimateria III into the turn-in."),
  "Lucis": N(
   "IL90 (patch 2.5). Moonstones cost about 4,000 GC seals each (20,000 total).",
   "Tip: once you have one crafter Lucis and one gatherer Lucis, a Calamity Salvager sells the other tools in that category for 1,000 gil each - e.g. Miner Lucis unlocks Botanist and Fisher; one crafter Lucis unlocks all crafter tools.",
   "[[Crafters]]",
   "All-in cost: ~36,500 GC seals (Weaver ~37,400, Culinarian ~29,150).",
   "[[Gatherers]]",
   "The Mastery seal needs:",
   "- Miner: 15 Magicked Oilcloth + 30 Antumbral Rock",
   "- Botanist: 15 Bamboo Paper + 30 Redolent Log"),
 },
 "Skysteel Tools": {
  "_line": N(
   "Disciple of the Hand & Land tools from patch 5.25, built at the Skysteel Manufactory in Foundation (Ishgard). Hand-ins and collectables go to Denys (X:8.0, Y:10.0), except the Skybuilders' collectables, which go to Spanner. Quest steps go to Nimie and Emeny.",
   "Six stages: Skysteel → Skysteel +1 → Dragonsung → Augmented Dragonsung → Skysung → Skybuilders'.",
   "Tip: from Augmented Dragonsung on, the current tool must be equipped while you gather or fish the upgrade items."),
  "Skysteel": N(
   "IL440."),
  "Skysteel +1": N(
   "IL455.",
   "[[Crafters]]",
   "Each collectable uses one 'Oddly Specific' material (20 Purple Crafters' Scrips at a Scrip Exchange, or Market Board; ~400 scrips per tool) plus a gathered item.",
   "Tip: Atrociraptor Skin and Vampire Vine Sap aren't gatherable (Hunting ventures or Bicolor traders).",
   "[[Gatherers]]",
   "The hidden items come from the same nodes.",
   "[[Fisher]]",
   "The Thaliak River is in the Dravanian Hinterlands."),
  "Dragonsung": N(
   "IL475.",
   "[[Crafters]]",
   "The recipe needs 'Oddly Specific' mats (~600 Purple Crafters' Scrips), gathered mats and an intermediate craft.",
   "Tip: Zonure Skin and Ovim Fleece come from Hunting ventures or Bicolor traders; Ala Mhigan Salt Crystal is a timed node in The Lochs.",
   "[[Fisher]]",
   "Dragonspit is in the Coerthas Western Highlands."),
  "Augmented Dragonsung": N(
   "IL485. Nimie gives the quest with the tool equipped or in your bag.",
   "[[Crafters]]",
   "Denys gives the gobbiegoo; each collectable costs about 20 Purple or Skybuilders' Scrips.",
   "Tip: collectability returns 2/3/5 gobbiegoo per craft, so 18 crafts best case, 45 worst.",
   "[[Fisher]]",
   "Plum Spring is in Yanxia."),
  "Skysung": N(
   "IL500. After 'The Tools of Tomorrow', finish 'Oddness in the End'.",
   "[[Crafters]]",
   "21 collectables at max collectability: ~420 Purple or Skybuilders' Scrips best case, 1,060 worst.",
   "[[Fisher]]",
   "The Alpha Quadrant is in Azys Lla."),
  "Skybuilders'": N(
   "IL510.",
   "[[Crafters]]",
   "20 collectables at max collectability (fixed macros work). Cost: ~400 Purple / 600 Skybuilders' Scrips best case, 1,200 / 1,800 worst; other mats are gathered in The Diadem.",
   "[[Gatherers]]",
   "Gather on the Diadem central isle. The turn-in gives 250 oddly delicate parts + 25 inconceivably delicate parts.",
   "[[Fisher]]",
   "The turn-in gives 200 Oddly Delicate Fishing Rod Parts + 200 Fishing Reel Parts."),
 },
 "Resplendent Tools": {
  "_line": N(
   "Shadowbringers Disciple of the Hand & Land tools - a single Resplendent upgrade.",
   "Crafters and gatherers earn theirs in completely different ways."),
  "Resplendent": N(
   "[[Crafters]]",
   "Material A costs 25 Purple Crafters' Scrips each. Components B and C each take 2 of the previous material.",
   "Tip: at max collectability every step you need about 30 Material A per class (~750 scrips); at minimum up to 240 (~6,000).",
   "[[Gatherers]]",
   "The achievements: I Found That: Miner VII → Resplendent Minefiend's Pickaxe; Botanist VII → Fieldfiend's Hatchet.",
   "Tip: items from any expansion count, including Legendary Node items (Tomes of Regional Folklore).",
   "[[Fisher]]",
   "The achievement: I Caught That VII → Resplendent Tacklefiend's Rod."),
 },
 "Splendorous Tools": {
  "_line": N(
   "Endwalker Disciple of the Hand & Land tools, built at the Crystarium. Crafters hand collectables to Quinnana (X:10.4, Y:7.7) and upgrade items to Chora-Zoi (X:10.5, Y:7.7).",
   "Seven stages: Splendorous → Augmented → Crystalline → Chora-Zoi's → Brilliant → Vrandtic → Lodestar.",
   "Tip: gatherers and the Fisher must have the current tool equipped while gathering or fishing (the Fisher uses a Select Bait Ball from Quinnana)."),
  "Splendorous": N(
   "IL570."),
  "Augmented": N(
   "IL590.",
   "[[Crafters]]",
   "20 collectables; each 'Select' material is 25 Purple Crafters' Scrips (~500 best case, 1,500 worst).",
   "Tip: Almasty Fur and Petalouda Scales aren't gatherable (Hunting ventures or Bicolor traders).",
   "[[Gatherers]]",
   "The hidden items are Splendorous Water/Earth Shards."),
  "Crystalline": N(
   "IL620.",
   "[[Crafters]]",
   "30 collectables; 25 Purple Crafters' Scrips per 'Select' item (~750 best case, 2,250 worst).",
   "Tip: Ophiotauros Hide and Lunatender Blossom come from Hunting ventures or Bicolor traders.",
   "[[Gatherers]]",
   "The hidden items are Adaptive Fire/Lightning Crystals."),
  "Chora-Zoi's": N(
   "IL625.",
   "[[Crafters]]",
   "30 collectables; 30 Purple Crafters' Scrips per 'Select' item (~900 best case, 2,700 worst).",
   "[[Gatherers]]",
   "The hidden items are Custom Ice/Wind Crystals.",
   "Tip: Aetherial Reduction also yields the components."),
  "Brilliant": N(
   "IL630.",
   "[[Crafters]]",
   "30 collectables; 30 Purple Crafters' Scrips per 'Select' item (~900 best case, 2,700 worst).",
   "[[Gatherers]]",
   "The clusters are Brilliant Lightning/Earth Clusters (Aetherial Reduction also works)."),
  "Vrandtic": N(
   "IL635.",
   "[[Crafters]]",
   "20 collectables; 35 Purple Crafters' Scrips per 'Select' item (~700 best case, 2,100 worst).",
   "[[Gatherers]]",
   "The clusters are Inspirational Wind/Fire Clusters.",
   "Tip: about 74 collectables is the best case via Aetherial Reduction; turning in to Quinnana takes 110.",
   "[[Fisher]]",
   "Deadwood Shadow also works but gives fewer components per fish."),
  "Lodestar": N(
   "IL640.",
   "[[Crafters]]",
   "20 collectables; 35 Purple Crafters' Scrips per 'Select' item (~700 best case, 2,100 worst).",
   "[[Gatherers]]",
   "The clusters are Nightforged Ice/Water Clusters.",
   "Tip: about 74 collectables is the best case via Aetherial Reduction; turning in to Quinnana takes 110.",
   "[[Fisher]]",
   "Little Bounty also works but gives fewer components per fish."),
 },
 "Cosmic Tools": {
  "_line": N(
   "Dawntrail Disciple of the Hand & Land tools (patch 7.2), upgraded entirely through Cosmic Exploration - nothing to craft, gather or catch.",
   "1. Get the first prototype from a Cosmic Prototype Coffer (quest 'A Cosmic Homecoming'). Later class prototypes are free from Researchingway in the Cosmic zones (Sinus Ardorum, Phaenna, Oizys, Auxesia).",
   "2. Earn per-class research data (Types I-VII) from stellar missions.",
   "3. Talk to Researchingway to upgrade. Tools climb a 19-step ladder from level 10 (ilvl 10) to level 100 (ilvl 780).",
   "Tip: finishing a tool's final tier stage gives a research bonus for the rest of that tier (+50% for 1-2 tools done, +100% for 3-4, +150% for 5+), so finish one tool at a time and do crafters before gatherers.",
   "Link FFXIV Collect in Setup to see upgrades you earned and no longer own."),
  "Cosmic": N(
   "Novice tier - the base prototype through v0.2-v0.8 to the Cosmic tool, using Type I-IV research data (per class, cumulative).",
   "Needed to reach Cosmic:",
   "- about 2,800 Type I, 2,900 Type II, 2,300 Type III, 1,500 Type IV",
   "Tip: the tool doesn't need to be equipped to earn data, but equipping it for a whole mission adds a zone-credit bonus.",
   "[[Crafters]]",
   "Recommended on Auxesia: class D and C missions.",
   "[[Gatherers]]",
   "Recommended on Oizys: the class A 'Mineral Gravitational Stabilizers' (Miner) / 'Fibrous Gravitational Stabilizers' (Botanist).",
   "[[Fisher]]",
   "Recommended: 'Northwestern Water Inspection' and 'Absolute Specimen', then 'Aquatic Inspection I'."),
  "Stellar": N(
   "Intermediate tier - v1.1-v1.4 up to the Stellar tool, now also needing Type V data.",
   "Cumulative totals at Stellar:",
   "- about 4,700 each of Types I-III, 4,000 Type IV, 1,500 Type V",
   "[[Crafters]]",
   "Recommended: class C, then class B missions.",
   "[[Gatherers]]",
   "Stay on class A, dipping into class B if Type V lags."),
  "Hyper": N(
   "Advanced tier - v1.1-v1.2 up to the Hyper tool, adding Type VI data.",
   "Cumulative totals at Hyper:",
   "- about 7,100 each of Types I-IV, 3,150 Type V, 1,600 Type VI",
   "[[Crafters]]",
   "Recommended: class B, then class A.",
   "Tip: Type VI is only on class A and is the longest grind.",
   "[[Gatherers]]",
   "Focus class A 'Gravitational Stabilizers', using class B if Type V lags."),
  "Stellar (final)": N(
   "Expert tier - the final level 100 / ilvl 780 tool (the Stars stage). v1.1-v1.2 up to Stars, adding Type VII data.",
   "Cumulative totals at Stars:",
   "- about 9,500 each of Types I-IV, 5,600 Type V, 2,700 Type VI, 1,600 Type VII",
   "This is the current end of the line; further upgrades come in later patches."),
 },
}

path=os.path.join(os.path.dirname(__file__),"extracted","relic_step_notes.json")
notes=json.load(open(path,encoding="utf-8"))
notes.update(TOOL_NOTES)
json.dump(notes,open(path,"w",encoding="utf-8"),ensure_ascii=False,indent=2)
print("Updated tool notes:", ", ".join(TOOL_NOTES))
