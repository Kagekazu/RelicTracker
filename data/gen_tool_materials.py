"""
Generates data/extracted/tool_extra_materials.json - the curated material source for relic
weapons and DoH/DoL relic tools.

One row per (step, material, discipline); on tool lines the `jobs` flags pick the relic job
slot (0-7 crafters, 8 MIN, 9 BTN, 10 FSH). Weapon-line flags are placeholders (all true).
For crafter steps, `craft_step()` takes the turn-in items and reads the rest from the game's Recipe
sheet: collectable -> optional scrip row -> precrafts -> raw materials, linked through `craftOf`.
Collectability-gated steps use best-case (max collectability) counts.

Re-run after editing; do not hand-edit the JSON.
"""
import csv
import json
import math
from pathlib import Path

from item_lookup import attach_tool_extra_materials, load_item_index
from obtain_lookup import CURRENCY_PREFERENCE, ObtainIndex, _load as load_sheet

data_dir = Path(__file__).resolve().parent / "extracted"
item_index = load_item_index(data_dir / "_item.csv")
with open(data_dir / "_item.csv", encoding="utf-8-sig") as handle:
    item_rows = [row for row in csv.DictReader(handle) if row["#"].isdigit()]
item_names = {int(row["#"]): row["Name"] for row in item_rows}

header, recipe_rows = load_sheet(data_dir / "_sheets", "Recipe")
recipes = {}  # item -> [(craft type, yield, {ingredient: amount})]
for row in recipe_rows:
    recipe = dict(zip(header, row))
    parts = {int(recipe[f"Ingredient[{i}]"]): int(recipe[f"AmountIngredient[{i}]"]) for i in range(8)
             if int(recipe[f"Ingredient[{i}]"] or 0) > 19 and int(recipe[f"AmountIngredient[{i}]"] or 0) > 0}
    if parts and int(recipe["ItemResult"] or 0) > 0:
        recipes.setdefault(int(recipe["ItemResult"]), []).append((int(recipe["CraftType"]), int(recipe["AmountResult"]), parts))

# The plugin's MaterialVia has to list every currency written here, or the file doesn't load.
KNIGHTSHOPPER_CURRENCIES = {"Gil", "Tomestones", "Scrips", "Bicolor Gemstones", "Skybuilders' Scrips",
                            "Hunt seals", "Cosmocredits", "MGP", "PvP"}

SLOT = {"CRP":0,"BSM":1,"ARM":2,"GSM":3,"LTW":4,"WVR":5,"ALC":6,"CUL":7,"MIN":8,"BTN":9,"FSH":10}
def flags(*slots):
    a=[False]*11
    for s in slots: a[s]=True
    return a
ALL=[True]*11
rows=[]
def add(step, material, per, *slots, role=None, craft_of=None, purchase=None):
    row={"step":step,"material":material,"perUnit":per,"jobs":flags(*slots)}
    if role: row["role"]=role
    if craft_of: row["craftOf"]=craft_of
    if purchase: row["purchase"]=purchase
    rows.append(row)

# ===== Lucis Tools (ARR) - shared currencies =====
rows.append({"step":"Supra","material":"Mastercraft Demimateria","perUnit":1,"jobs":ALL})
rows.append({"step":"Lucis","material":"Moonstone","perUnit":5,"jobs":ALL,"purchase":{"currency":"GC seals","unit":4000}})

# Lucis Tools gatherers turn in a Talan seal (Supra) / mastery seal (Lucis) instead of a craft.
# The seal is a quest reward that covers its gathered items, so a prefarmed seal credits them.
def talan_seal(step, cls, seal, items):
    s = SLOT[cls]
    add(step, seal, 0, s, role="quest")
    for name, count in items:
        add(step, name, count, s)
        add(step, name, count, s, role="covers", craft_of=seal)

talan_seal("Supra", "MIN", "Talan's Seal of Mining", [("Antumbral Rock", 30), ("Fieldcraft Demimateria III", 2)])
talan_seal("Supra", "BTN", "Talan's Seal of Botany", [("Redolent Log", 30), ("Fieldcraft Demimateria III", 2)])
talan_seal("Supra", "FSH", "Talan's Seal of Fishing", [("Olgoi-Khorkhoi", 1), ("Fieldcraft Demimateria III", 2)])
talan_seal("Lucis", "MIN", "Talan's Seal of Mining Mastery", [("Magicked Oilcloth", 15), ("Antumbral Rock", 30)])
talan_seal("Lucis", "BTN", "Talan's Seal of Botany Mastery", [("Bamboo Paper", 15), ("Redolent Log", 30)])
talan_seal("Lucis", "FSH", "Talan's Seal of Fishing Mastery", [("Glacier Crystal", 15), ("Gigant Clam", 10)])

C=["CRP","BSM","ARM","GSM","LTW","WVR","ALC","CUL"]
SCRIP_ITEMS = ("Select ", "Oddly Specific ", "Oddly Delicate ")

def ingredients(item_id, quantity, craft_type=None):
    """Ingredients without crystals (IDs 2-19) for crafting `quantity` of an item; empty when it has no recipe."""
    options = recipes.get(item_id, [])
    if not options:
        return {}
    _, result_yield, parts = next((r for r in options if r[0] == craft_type), options[0])
    crafts = math.ceil(quantity / result_yield)
    return {part: amount * crafts for part, amount in parts.items()}

def raw_materials(item_id, quantity):
    parts = ingredients(item_id, quantity)
    if not parts:
        return {item_id: quantity}
    total = {}
    for part, amount in parts.items():
        for raw, raw_amount in raw_materials(part, amount).items():
            total[raw] = total.get(raw, 0) + raw_amount
    return total

def craft_step(step, count, products, flatten=False, hq=False):
    """One turn-in item per crafter (CRP..CUL) with its game recipe; flatten lists raws without their precrafts; hq: the trade only takes HQ."""
    shared = {row["material"] for row in rows if row["step"] == step and all(row["jobs"])}
    for s, product in enumerate(products):
        add(step, product, count, s, role="craft")
        if hq:
            rows[-1]["hq"] = True
        for part, amount in ingredients(item_index.resolve(product), count, s).items():
            name = item_names[part]
            if name in shared:
                continue
            if name.startswith(SCRIP_ITEMS):
                add(step, name, amount, s, role="scrip", craft_of=product)
                continue
            precraft = part in recipes and not flatten
            if precraft:
                add(step, name, amount, s, role="precraft", craft_of=product)
            for raw, raw_amount in raw_materials(part, amount).items():
                add(step, item_names[raw], raw_amount, s, craft_of=name if precraft else product)

# Lucis Tools crafters craft a class turn-in each step; the shared Mastercraft Demimateria / Moonstone rows above
# cover the rest.
craft_step("Supra", 1, [
    "Reinforced Spruce Plywood", "Balanced Darksteel Hook", "Reinforced Darksteel Wire", "Calibrated Rose Gold Cog",
    "Water-hardened Hippogryph Strap", "Intricate Silver Brocade", "Concentrated Spirits of Salt", "Rich Tomato Relish",
])
# Talan takes 5 of the class item per Lucis tool, HQ only (SpecialShop 1769555, CostType 1).
craft_step("Lucis", 5, [
    "Petrified Orb", "Mummer's Daggers", "Lapdog Collar Bell", "Fluorite Lens",
    "Patent Leather", "Camlet", "Enchanted Quicksilver", "Duck Broth",
], hq=True)

# ===== Skysteel +1 (IL455) - craft 20 =====
craft_step("Skysteel +1", 20, [
    "Oddly Specific Petrified Orb", "Oddly Specific Rivets", "Oddly Specific Wire", "Oddly Specific Whetstone",
    "Oddly Specific Leather", "Oddly Specific Moonbeam Silk", "Oddly Specific Synthetic Resin", "Oddly Specific Seed Extract",
], hq=True)
add("Skysteel +1","Oddly Specific Obsidian",340,SLOT["MIN"]); add("Skysteel +1","Oddly Specific Mineral Sand",120,SLOT["MIN"])
add("Skysteel +1","Oddly Specific Latex",340,SLOT["BTN"]); add("Skysteel +1","Oddly Specific Fossil Dust",120,SLOT["BTN"])
add("Skysteel +1","Thinker's Coral",40,SLOT["FSH"])

# ===== Dragonsung (IL475) - craft 30 =====
craft_step("Dragonsung", 30, [
    "Oddly Specific Shaft", "Oddly Specific Fitting", "Oddly Specific Chainmail Sheet", "Oddly Specific Gemstone",
    "Oddly Specific Vellum", "Oddly Specific Velvet", "Oddly Specific Glass", "Oddly Specific Seed Flour",
], flatten=True, hq=True)
add("Dragonsung","Oddly Specific Dark Matter",510,SLOT["MIN"]); add("Dragonsung","Oddly Specific Striking Stone",180,SLOT["MIN"])
add("Dragonsung","Oddly Specific Amber",510,SLOT["BTN"]); add("Dragonsung","Oddly Specific Bauble",180,SLOT["BTN"])
add("Dragonsung","Dragonspine",60,SLOT["FSH"])

# ===== Augmented Dragonsung (IL485) - best case 18 (gathered 36) =====
craft_step("Augmented Dragonsung", 18, [
    "Oddly Specific Cedar Lumber", "Oddly Specific Iron Nails", "Oddly Specific Mythril Rings", "Oddly Specific Silver Nugget",
    "Oddly Specific Gaganaskin Strap", "Oddly Specific Cloth", "Oddly Specific Glue", "Oddly Specific Oil",
])
add("Augmented Dragonsung","Oddly Specific Schorl",500,SLOT["MIN"]); add("Augmented Dragonsung","Oddly Specific Landborne Aethersand",180,SLOT["MIN"])
add("Augmented Dragonsung","Oddly Specific Dark Chestnut Log",500,SLOT["BTN"]); add("Augmented Dragonsung","Oddly Specific Leafborne Aethersand",180,SLOT["BTN"])
add("Augmented Dragonsung","Petal Shell",60,SLOT["FSH"])

# ===== Skysung (IL500) - best case 21 =====
craft_step("Skysung", 21, [
    "Oddly Specific Cedar Plank", "Oddly Specific Iron Ingot", "Oddly Specific Mythril Plate", "Oddly Specific Silver Ingot",
    "Oddly Specific Gagana Leather", "Oddly Specific Undyed Woolen Cloth", "Oddly Specific Rubber", "Oddly Specific Paste",
], flatten=True)
add("Skysung","Oddly Specific Primordial Ore",600,SLOT["MIN"]); add("Skysung","Oddly Specific Primordial Asphaltum",200,SLOT["MIN"])
add("Skysung","Oddly Specific Primordial Log",600,SLOT["BTN"]); add("Skysung","Oddly Specific Primordial Resin",200,SLOT["BTN"])
add("Skysung","Allagan Hunter",70,SLOT["FSH"])

# ===== Skybuilders' (IL510) - best case 20 (gathered 100 each, Diadem) =====
AG="Approved Grade 4 Artisanal Skybuilders' "
craft_step("Skybuilders'", 20, [
    "Oddly Delicate Pine Lumber", "Oddly Delicate Silver Gear", "Oddly Delicate Wolfram Square", "Oddly Delicate Celestine",
    "Oddly Delicate Gazelle Leather", "Oddly Delicate Rhea Cloth", "Oddly Delicate Holy Water", "Oddly Delicate Shark Oil",
])
add("Skybuilders'","Oddly Delicate Adamantite Ore",36,SLOT["MIN"]); add("Skybuilders'","Oddly Delicate Raw Jade",750,SLOT["MIN"])
add("Skybuilders'","Oddly Delicate Feather",36,SLOT["BTN"]); add("Skybuilders'","Oddly Delicate Birch Log",750,SLOT["BTN"])
add("Skybuilders'","Flintstrike",50,SLOT["FSH"]); add("Skybuilders'","Pickled Pom",50,SLOT["FSH"])

# ===== Splendorous Tools (EW) =====
# Splendorous (base IL570) = note only (Splendorous Coffer from the quest; extras 750 scrips).
# Augmented (IL590): craft 20 first-tier collectables -> 60 splendorous components. Best case 20.
craft_step("Augmented", 20, [
    "Connoisseur's Chair", "Connoisseur's Wall Lantern", "Connoisseur's Ornate Door", "Connoisseur's Vanity Mirror",
    "Connoisseur's Rug", "Connoisseur's Swag Valance", "Connoisseur's Cosmetics Box", "Connoisseur's Pixieberry Tea",
])
# Crystalline (IL620): craft 30 second-tier collectables -> 90 adaptive components. Best case 30.
craft_step("Crystalline", 30, [
    "Connoisseur's Marimba", "Connoisseur's Coffee Brewer", "Connoisseur's Bench", "Connoisseur's Astroscope",
    "Connoisseur's Leather Sofa", "Connoisseur's Red Carpet", "Connoisseur's Elixir Bottle", "Connoisseur's Pixieberry Tart",
])

# Chora-Zoi's (IL625): craft 30 -> 90 customized components. Best case 30.
craft_step("Chora-Zoi's", 30, [
    "Connoisseur's Picture Frame", "Connoisseur's Samurai Blade", "Connoisseur's Aquarium", "Connoisseur's Glaives",
    "Connoisseur's Varsity Shoes", "Connoisseur's Linen Parasol", "Connoisseur's Topiary Moogle", "Connoisseur's Squid Baguette",
])
# Brilliant (IL630): craft 30 -> 90 brilliant components. Best case 30.
craft_step("Brilliant", 30, [
    "Connoisseur's Bookshelf", "Connoisseur's Chandelier", "Connoisseur's Escutcheon", "Connoisseur's Baghnakhs",
    "Connoisseur's Drinking Apkallu", "Connoisseur's Jacket", "Connoisseur's Planter Partition", "Connoisseur's Spaghetti al Nero",
])
# Vrandtic Visionary's (IL635): craft 20 -> 60 inspirational components. Best case 20. Expert recipes.
craft_step("Vrandtic", 20, [
    "Connoisseur's Bamboo Fence", "Connoisseur's Rousing Chronometer", "Connoisseur's Trumpet", "Connoisseur's Washbasin",
    "Connoisseur's Targe", "Connoisseur's Petasos", "Connoisseur's Lunar Curtain", "Connoisseur's Crab Cakes",
])
# Lodestar (IL640): craft 20 -> 60 nightforged components. Best case 20. Expert recipes (final).
craft_step("Lodestar", 20, [
    "Connoisseur's Shishi-odoshi", "Connoisseur's Retainer Bell", "Connoisseur's Marching Horn", "Connoisseur's Marble Fountain",
    "Connoisseur's Leather Jacket", "Connoisseur's Fat Cat Sofa", "Connoisseur's Tincture of Vitality", "Connoisseur's Chili Crab",
])
# Splendorous Miner/Botanist: one collectable each per step (count = collectables gathered; best
# case via Aetherial Reduction for Vrandtic/Lodestar). The hidden items per job and count come from
# the QuestClassJobReward sheet (RequiredItem[2] / RequiredAmount[2], category 17 MIN, 18 BTN).
SPL_GATH={
 "Augmented":("Connoisseur's Prismstone","Connoisseur's Wattle Petribark",60,"Splendorous Water Shard","Splendorous Earth Shard",180),
 "Crystalline":("Connoisseur's Red Malachite","Connoisseur's Levin Mint",70,"Adaptive Fire Crystal","Adaptive Lightning Crystal",210),
 "Chora-Zoi's":("Connoisseur's Soiled Femur","Connoisseur's Miracle Apple",70,"Custom Ice Crystal","Custom Wind Crystal",210),
 "Brilliant":("Connoisseur's Aurum Regis Ore","Connoisseur's Cloves",70,"Brilliant Lightning Cluster","Brilliant Earth Cluster",210),
 "Vrandtic":("Connoisseur's Asphaltum","Connoisseur's Gianthive Chip",74,"Inspirational Wind Cluster","Inspirational Fire Cluster",220),
 "Lodestar":("Connoisseur's Raw Onyx","Connoisseur's Glimshroom",74,"Nightforged Ice Cluster","Nightforged Water Cluster",220),
}
for st,(mi,bo,cnt,mi_hidden,bo_hidden,hidden) in SPL_GATH.items():
    add(st,mi,cnt,SLOT["MIN"]); add(st,bo,cnt,SLOT["BTN"])
    add(st,mi_hidden,hidden,SLOT["MIN"]); add(st,bo_hidden,hidden,SLOT["BTN"])
# Splendorous Fisher: two fish per step (count = caught of each, best case). Vrandtic and Lodestar
# take one component type that either fish gives, so only the better fish is listed.
SPL_FISH={
 "Augmented":[("Platinum Seahorse",30),("Clavekeeper",30)],
 "Crystalline":[("Mirror Image",40),("Spangled Pirarucu",40)],
 "Chora-Zoi's":[("Gold Dustfish",40),("Forgiven Melancholy",40)],
 "Brilliant":[("Oil Slick",40),("Gonzalo's Grace",40)],
 "Vrandtic":[("Ronkan Bullion",43)],
 "Lodestar":[("Saint Fathric's Face",43)],
}
for st,fishes in SPL_FISH.items():
    for fname,fcnt in fishes: add(st,fname,fcnt,SLOT["FSH"])

# ===== Resplendent Tools (ShB) - single "Resplendent" step =====
# Crafters: buy Material A (25 Purple Crafters' Scrips each) and craft up the chain
# (Component A -> Material B -> Component B -> Material C -> Component C -> Final Material);
# 60 Final Material buys the tool. Best case (max collectability) = 30 Material A/class.
# Intermediates (Component A/B/C, Material B/C) are 1-2 per turn-in (RNG) and transient, so we
# track only the two stable endpoints: Material A (the scrip buy) and Final Material (the gate).
# Gatherers earn their tools from gathering-log achievements (no materials) - note only.
CLASS_NAME={"CRP":"Carpenter","BSM":"Blacksmith","ARM":"Armorer","GSM":"Goldsmith",
            "LTW":"Leatherworker","WVR":"Weaver","ALC":"Alchemist","CUL":"Culinarian"}
for cls in C:
    nm=CLASS_NAME[cls]; s=SLOT[cls]
    add("Resplendent", f"Resplendent {nm}'s Material A", 30, s)
    add("Resplendent", f"Resplendent {nm}'s Final Material", 60, s)

# Cosmic Tools (DT) have no materials - upgraded via Cosmic Exploration research data (notes only).

# ===== ARR Zodiac weapons (A Relic Reborn) =====
# Activity relic (quests, FATEs, dungeons, books) - notes carry most of it; only stockpilable items
# get rows. Weapon-line `jobs` flags are ignored (the Tracker scales by all jobs; the Relic tab
# shows all step items), so the flag array is just a placeholder.
arr_rows=[]
def arr_add(step, material, per, role=None, craft_of=None, purchase=None):
    row={"step":step,"material":material,"perUnit":per,"jobs":[True]*10}
    if role: row["role"]=role
    if craft_of: row["craftOf"]=craft_of
    if purchase: row["purchase"]=purchase
    arr_rows.append(row)

def zodiac_reward(product, *components):
    """Prefarmable sub-quest reward; owned copies credit covered materials in the Tracker."""
    arr_add("Zodiac", product, 0, role="quest")
    for mat in components:
        arr_add("Zodiac", mat, 1, role="covers", craft_of=product)
# Relic: base quest turn-in (1 Radz-at-Han Quenching Oil, 15 Poetics).
arr_add("Relic", "Radz-at-Han Quenching Oil", 1)
# Relic: each job also hands Gerolt its own crafted weapon melded with 2 job-specific Materia III.
# These rows are job-specific, so their flags follow the line's job order (unlike the rest of ARR).
ARR_JOBS = ["PLD", "MNK", "WAR", "DRG", "BRD", "WHM", "BLM", "SMN", "SCH", "NIN"]
def arr_job(step, material, per, *jobs):
    arr_add(step, material, per)
    arr_rows[-1]["jobs"] = [job in jobs for job in ARR_JOBS]
for job, weapon, materia in [
    ("PLD", "Aeolian Scimitar", "Battledance Materia III"),
    ("WAR", "Barbarian's Bardiche", "Battledance Materia III"),
    ("DRG", "Champion's Lance", "Savage Aim Materia III"),
    ("MNK", "Wildling's Cesti", "Savage Aim Materia III"),
    ("NIN", "Vamper's Knives", "Heavens' Eye Materia III"),
    ("BRD", "Longarm's Composite Bow", "Heavens' Eye Materia III"),
    ("BLM", "Sanguine Scepter", "Savage Might Materia III"),
    ("SMN", "Erudite's Picatrix of Casting", "Savage Might Materia III"),
    ("WHM", "Madman's Whispering Rod", "Quicktongue Materia III"),
    ("SCH", "Erudite's Picatrix of Healing", "Quicktongue Materia III"),
]:
    arr_job("Relic", weapon, 1, job)
    arr_job("Relic", materia, 2, job)
# Zenith: 3 Thavnairian Mist (20 Poetics each).
arr_add("Zenith", "Thavnairian Mist", 3)
# Atma: one of each of the 12 FATE-drop Atma, one row each so each shows its own zone.
for sign in ["Lion", "Water-bearer", "Ram", "Crab", "Fish", "Bull", "Scales", "Twins", "Scorpion", "Archer", "Goat", "Maiden"]:
    arr_add("Atma", f"Atma of the {sign}", 1)
# Animus: 9 Trials of the Braves books, held one at a time -> note only.
# Novus: Sphere Scroll = 3 Superior Enchanted Ink + 75 Alexandrite (+ ~75 materia, grade I-IV -> note).
arr_add("Novus", "Superior Enchanted Ink", 3)
arr_rows[-1]["unlockQuest"] = 65536 + 1462  # Celestial Radiance takes the ink, so it runs after the ink is in
arr_add("Novus", "Alexandrite", 75)
# Nexus: Light grind (Soulglaze) -> note only.
# Zodiac (Braves): 4 sub-quests; per weapon = purchased + 8 HQ crafted items.
arr_add("Zodiac", "Bombard Core", 4)          # 20,000 Company Seals each
arr_rows[-1]["purchase"] = {"currency": "GC seals", "unit": 20000}
arr_add("Zodiac", "Sacred Spring Water", 4)   # 200 Poetics each
arr_add("Zodiac", "Furite Sand", 1)           # 100,000 gil
arr_add("Zodiac", "Allagan Resin", 1)         # 100,000 gil
arr_add("Zodiac", "Bronze Lake Crystal", 1)   # 100,000 gil
arr_add("Zodiac", "Brass Kettle", 1)          # 100,000 gil
for craft in ["Perfect Firewood","Perfect Pestle","Perfect Mortar","Furnace Ring",
              "Perfect Vellum","Perfect Cloth","Perfect Pounce","Tailor-made Eel Pie"]:
    arr_add("Zodiac", craft, 1)               # HQ Master Recipe I crafts (desynth ingredients)
    arr_rows[-1]["hq"] = True
# Sub-quest rewards (repeatable before Nexus) - owning one credits its turn-in materials.
zodiac_reward("Book of Skylight",
    "Bombard Core", "Sacred Spring Water", "Bronze Lake Crystal", "Furnace Ring", "Perfect Firewood")
zodiac_reward("Zodium",
    "Bombard Core", "Sacred Spring Water", "Allagan Resin", "Perfect Mortar", "Perfect Pestle")
zodiac_reward("Flawless Alexandrite",
    "Bombard Core", "Sacred Spring Water", "Brass Kettle", "Tailor-made Eel Pie", "Perfect Cloth")
zodiac_reward("Zodiac Scroll",
    "Bombard Core", "Sacred Spring Water", "Furite Sand", "Perfect Vellum", "Perfect Pounce")
# Zeta: 12 Mahatma Light grind (held one at a time) -> note only.

# ===== HW Anima weapons ===== 13 jobs (flags ignored).
hw_rows=[]
def hw_add(step, material, per):
    hw_rows.append({"step":step,"material":material,"perUnit":per,"jobs":[True]*13})
# Animated: 1 of each of the 6 Luminous Crystals (FATE drops -> Astral/Umbral Nodule turn-in).
for c in ["Wind","Fire","Lightning","Ice","Earth","Water"]:
    hw_add("Animated", f"Luminous {c} Crystal", 1)
# Syndony's shop 1769635: a held nodule covers the crystals it was traded for.
for nodule, crystals in (("Astral Nodule", ["Wind", "Fire", "Lightning"]), ("Umbral Nodule", ["Ice", "Earth", "Water"])):
    hw_add("Animated", nodule, 0)
    hw_rows[-1]["role"] = "quest"
    for c in crystals:
        hw_add("Animated", f"Luminous {c} Crystal", 1)
        hw_rows[-1].update(role="covers", craftOf=nodule)
# Awoken: 10 dungeons in order -> note only.
# Anima: 40 unidentifiable + 16 crafted items.
for u in ["Bone","Shell","Ore","Seeds"]:
    hw_add("Anima", f"Unidentifiable {u}", 10)
for c in ["Adamantite Francesca","Titanium Alloy Mirror","Dispelling Arrow","Kingcake"]:
    hw_add("Anima", c, 4)
# Hyperconductive: 5 Aether Oil (350 Poetics each).
hw_add("Hyperconductive", "Aether Oil", 5)
# Reconditioned: ~57-60 each of Umbrite + Crystal Sand (use 60).
hw_add("Reconditioned", "Umbrite", 60)
hw_add("Reconditioned", "Crystal Sand", 60)
# Sharpened: 50 Singing Cluster.
hw_add("Sharpened", "Singing Cluster", 50)
# Complete: 15 Pneumite (+ aetheric density grind -> note).
hw_add("Complete", "Pneumite", 15)
# Lux: 1 Archaic Enchanted Ink (+ 12 Hard trials -> note).
hw_add("Lux", "Archaic Enchanted Ink", 1)

# ===== SB Eureka weapons =====
# Catalog tracks all 15 sub-tiers; each gets its exact crystal cost. Farming zones come from
# material_sources.json (item ID -> where it is farmed; a material without an entry is grouped by its step).
# 15 jobs (flags ignored).
sb_rows=[]
def sb_add(step, material, per):
    sb_rows.append({"step":step,"material":material,"perUnit":per,"jobs":[True]*15})
# Eureka Anemos - Protean Crystal (1300 total) + 3 Pazuzu's Feather.
sb_add("Base", "Protean Crystal", 100)
sb_add("Base +1", "Protean Crystal", 400)
sb_add("Base +2", "Protean Crystal", 800)
sb_add("Anemos", "Pazuzu's Feather", 3)
# Eureka Pagos - Frosted Protean Crystal (31 total) + 500 Pagos Crystal + 5 Louhi's Ice.
sb_add("Pagos", "Frosted Protean Crystal", 5)
sb_add("Pagos +1", "Frosted Protean Crystal", 10)
sb_add("Pagos +1", "Pagos Crystal", 500)
sb_add("Elemental", "Frosted Protean Crystal", 16)
sb_add("Elemental", "Louhi's Ice", 5)
# Eureka Pyros - Pyros Crystal (650 total) + 5 Penthesilea's Flame (+ Logos Actions note).
sb_add("Elemental +1", "Pyros Crystal", 150)
sb_add("Elemental +2", "Pyros Crystal", 200)
sb_add("Pyros", "Pyros Crystal", 300)
sb_add("Pyros", "Penthesilea's Flame", 5)
# Eureka Hydatos - Hydatos Crystal (350 total) + 5 Crystalline Scale.
sb_add("Hydatos", "Hydatos Crystal", 50)
sb_add("Hydatos +1", "Hydatos Crystal", 100)
sb_add("Base (Physeos)", "Hydatos Crystal", 100)
sb_add("Eureka", "Hydatos Crystal", 100)
sb_add("Eureka", "Crystalline Scale", 5)
# Physeos - 100 Eureka Fragment, dropped only in The Baldesion Arsenal (~28/clear, ~4 runs).
sb_add("Physeos", "Eureka Fragment", 100)

# ===== ShB Resistance weapons (Bozja) ===== Memory-grind relic. 17 jobs (flags ignored).
shb_rows=[]
def shb_add(step, material, per):
    shb_rows.append({"step":step,"material":material,"perUnit":per,"jobs":[True]*17})
shb_add("Resistance", "Thavnairian Scalepowder", 4)          # subsequent weapons (first is free)
for m in ["Tortured","Sorrowful","Harrowing"]:
    shb_add("Augmented", f"{m} Memory of the Dying", 20)
shb_add("Recollection", "Bitter Memory of the Dying", 6)
shb_add("Law's Order", "Loathsome Memory of the Dying", 15)
shb_add("Augmented Law's Order", "Timeworn Artifact", 15)   # 3/Delubrum Reginae clear, or PotD
shb_add("Blade's", "Raw Emotion", 15)                       # Dalriada 3 / DR 2 / SB dungeon 1 / HoH
# One-time grinds, done once per character before the first weapon of that step (not per weapon).
# The optional Aetherial Sealant reallocation stays a note.
def shb_once(step, material, per):
    shb_add(step, material, per)
    shb_rows[-1]["oneTime"] = True
shb_once("Augmented Law's Order", "Haunting Memory of the Dying", 18)
shb_once("Augmented Law's Order", "Vexatious Memory of the Dying", 18)
for m in ["Compact Axle", "Compact Spring", "A Day in the Life: Battles for the Realm", "A Day in the Life: Beyond the Rift",
          "Bleak Memory of the Dying", "Lurid Memory of the Dying"]:
    shb_once("Blade's", m, 30)

# ===== EW Manderville weapons ===== Each tier = 3 of a Poetics item (500 each) from Jubrunnah.
# 19 jobs (flags ignored).
ew_rows=[]
def ew_add(step, material):
    ew_rows.append({"step":step,"material":material,"perUnit":3,"jobs":[True]*19})
ew_add("Manderville", "Manderium Meteorite")
ew_add("Amazing", "Complementary Chondrite")
ew_add("Majestic", "Amplifying Achondrite")
ew_add("Mandervillous", "Cosmic Crystallite")

# ===== DT Phantom weapons (Occult Crescent) - 5 tiers; tomestone arcanites on the first four. =====
# Per weapon (tiers 1-4): exchange 1,500 Allagan Tomestones of Mathematics for 3 arcanites (Ermina,
# Phantom Village) + the previous tier's weapon, traded to Dodokkuli. Occultum (IL795) is a free
# conversion from Eclipticum via 'Final Phantasm' / Dodokkuli - no tracked material. Each earlier
# tier has a one-time unlock grind (demiatmas / aether array / crystal paste / North Horn
# dispellers) -> notes. 21 jobs (flags ignored).
dt_rows=[]
def dt_add(step, material):
    dt_rows.append({"step":step,"material":material,"perUnit":3,"jobs":[True]*21})
dt_add("Penumbrae", "Arcanite")
dt_add("Umbrae", "Waxing Arcanite")
dt_add("Obscurum", "Waning Arcanite")
dt_add("Eclipticum", "Ecliptic Arcanite")
# One-time gate quests per tier (once per character, before the first weapon of that tier). The
# Umbrae aether array is duty progress, not a stockpile -> note.
def dt_once(step, per, *materials):
    for material in materials:
        dt_rows.append({"step":step,"material":material,"perUnit":per,"jobs":[True]*21,"oneTime":True})
dt_once("Penumbrae", 3, *[f"{atma} Demiatma" for atma in
        ["Azurite","Verdigris","Malachite","Realgar","Caput Mortuum","Orpiment"]])
dt_once("Umbrae", 1, "Rroneek Glue", "Ut'ohmu Siderite",
        "Synthetic Dark Matter Alpha", "Synthetic Dark Matter Beta", "Synthetic Dark Matter Gamma")
dt_once("Obscurum", 1, "Umbral Clay", "Aspected Aetheroconductor", "Aspected Aether Agglomerate", "Aspected Aetherocatalyst")
dt_once("Obscurum", 1200, "Crystal Paste")
dt_once("Eclipticum", 1, "Monarch Whetstone", "Ascendant Twine", "Ancestral Alloy Ingot", "Majestic Polish")
# North Horn FATEs give 3 dispellers, CEs 10.
dt_once("Eclipticum", 100, *[f"Phantom Dispeller {d}" for d in ["α", "β", "γ"]])

data={
 "DoHDoL":rows,
 "ARR":arr_rows,
 "HW":hw_rows,
 "SB":sb_rows,
 "ShB":shb_rows,
 "EW":ew_rows,
 "DT":dt_rows,
}
aliases = json.loads((data_dir / "material_aliases.json").read_text(encoding="utf-8"))
attach_tool_extra_materials(data, item_index, aliases)
item_ids = {row["material"]: row["materialIds"][0] for expansion_rows in data.values() for row in expansion_rows}
for expansion_rows in data.values():
    for row in expansion_rows:
        if row.get("craftOf"):
            row["craftOfId"] = item_ids[row["craftOf"]]

# Tag every material row with how it's obtained: craft / gather / fish / buy (+ currency) /
# trade (+ the token) / content. Game sheets decide unless a role or override says
# otherwise. This drives what the Tracker can automate (Artisan, Knightshopper, ...).
OBTAIN_OVERRIDES = {
    # Diadem nodes aren't in GatheringItem.
    **{AG + kind: ("gather", "Diadem") for kind in
       ["Log", "Barbgrass", "Cloudstone", "Silex", "Prismstone", "Caiman", "Cocoon",
        "Ice Stalagmite", "Raspberry", "Spring Water"]},
    # Crafted up the Resplendent chain from Material A; the chain has no recipe rows.
    **{f"Resplendent {CLASS_NAME[cls]}'s Final Material": ("craft", "") for cls in C},
    # Ulan's exchange is not represented in SpecialShop.
    "Crystal Sand": ("trade", ""),
    # Dug up with Auriana's Mysterious Maps; hunt seals are never spent on it (Kage).
    "Alexandrite": ("content", ""),
    # Lead with Eureka farming even where a vendor also accepts zone crystals.
    **{item: ("content", "") for item in
       ["Protean Crystal", "Pazuzu's Feather", "Louhi's Ice", "Penthesilea's Flame"]},
}
market_items = {int(row["#"]) for row in item_rows
                if row["IsUntradable"] == "False" and int(row["ItemSearchCategory"]) > 0}
obtain_index = ObtainIndex(data_dir / "_sheets", item_names)
for expansion_rows in data.values():
    for row in expansion_rows:
        role = row.get("role")
        if role in ("quest", "covers"):
            continue
        if row["material"] in OBTAIN_OVERRIDES:
            kind, via = OBTAIN_OVERRIDES[row["material"]]
        elif role in ("craft", "precraft"):
            kind, via = "craft", ""
        elif role == "scrip":
            kind, via = "buy", "Scrips"
        else:
            kind, via = obtain_index.primary(row.get("materialIds", []))
            ids = row.get("materialIds", [])
            if kind == "content" and ids and all(item_id in market_items for item_id in ids):
                kind, via = "buy", "Market Board"
        row["obtain"] = kind
        if via:
            row["obtainVia"] = via
        ids = row.get("materialIds", [])
        if kind != "buy":
            alternative = obtain_index.purchase_currency(ids)
        elif via not in KNIGHTSHOPPER_CURRENCIES:
            # e.g. GC seals: offer a second shop currency that Knightshopper can buy with.
            alternative = next((c for c in CURRENCY_PREFERENCE
                                if c in KNIGHTSHOPPER_CURRENCIES and ("buy", c) in obtain_index.ways(ids)), "")
        else:
            alternative = ""
        if row["material"] == "Alexandrite":
            alternative = ""
        if alternative:
            row["buyAlternative"] = alternative
        currency = via if kind == "buy" and via in KNIGHTSHOPPER_CURRENCIES else alternative
        if quest := obtain_index.required_shop_quest(ids, currency):
            row["buyAlternativeQuest"] = quest
        # Bought by default but also craftable (the Anima crafts): offer the Artisan list too.
        if kind != "craft" and any(way == "craft" for way, _ in obtain_index.ways(row.get("materialIds", []))):
            row["craftable"] = True

# The quest that takes a one-time material names it in its script parameters.
quest_header, quest_rows = load_sheet(data_dir / "_sheets", "Quest")
params = [(quest_header.index(f"QuestParams[{i}].ScriptInstruction"), quest_header.index(f"QuestParams[{i}].ScriptArg")) for i in range(50)]
taken_by = {int(row[arg]): int(row[0]) for row in quest_rows for name, arg in params if "ITEM" in row[name]}
for expansion_rows in data.values():
    for row in expansion_rows:
        if row.get("oneTime"):
            row["unlockQuest"] = taken_by[row["materialIds"][0]]

out = data_dir / "tool_extra_materials.json"
json.dump(data, open(out, "w", encoding="utf-8"), ensure_ascii=False, indent=2)

print(" · ".join(f"{expansion} {len(expansion_rows)}" for expansion, expansion_rows in data.items()))
