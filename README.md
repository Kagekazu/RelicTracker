<div align="center">

<img src="images/icon.png" alt="Reliquary" width="128">

# Reliquary

**All the relics, a lot less grind.**

</div>

See what every relic weapon, tool and armor set still needs, on all your jobs. For weapons, tools and Phantom Vision armor, press **Do this step** and Reliquary does the quests, shopping, gathering, crafting, farming and trading with your helper plugins. **Finish this relic** runs all the remaining stages one after another.

You always see what's left for you first, and **Stop** works at any time.

## Install

1. Add this in `/xlsettings` → **Experimental** → Custom Plugin Repositories, then save:

   ```text
   https://puni.sh/api/repository/kage
   ```

2. Install **Reliquary** and **MogVault** (it counts everything you own) from `/xlplugins`.
3. Type `/reliquary` (`/relic`, `/rtracker` and `/relictracker` work too), pick a relic and a job, and press **Do this step**.

**Coming from RelicTracker?** Same plugin, new name. Your progress is kept.

## More

<details>
<summary><b>What it does, and what's left for you</b></summary>

| Relic | Reliquary does | You do |
|---|---|---|
| Zodiac weapons | Quests and trades, Atma, Animus books with their hunts, dungeons, FATEs and leves, Alexandrite maps, the Novus scroll and its infusions, Nexus light, Zodiac crafts with their desynthesized parts, melding the first weapon, recreating later ones, Mahatma | Buying the Novus materia on the market board, a few Zodiac craft materials that only drop from monsters or treasure maps |
| Anima weapons | Quests with their dungeons and trials, Luminous crystals and their trade, filling the weapon with aether, tomestone and Grand Company items, Crystal Sand, growing the anima with Ulan | Earning Grand Company seals |
| Eureka weapons | Trades with Gerolt | Everything you farm inside Eureka |
| Resistance weapons | Quests, Thavnairian Scalepowder, the memories that drop from FATEs or level 60 and 70 dungeons | Everything you farm inside Bozja |
| Manderville weapons | Quests, materials, turn-ins, the stats on the last two | - |
| Phantom weapons | Quests, crafts, trades, Demiatma from Occult Crescent and FATEs, Crystal Paste from The Merchant's Tale or Occult Crescent, other Occult Crescent drops | The roulettes one quest asks for |
| Lucis tools | Class quests, materials, trades | Levelling to 50, melding for some class quests |
| Skysteel tools | Materials, collectables (fish too), trades, quests | Diadem materials, fish WahTools can't catch |
| Resplendent tools | Crafter tools, start to finish | Gatherer and fisher achievements |
| Splendorous tools | Materials, collectables (fish too), trades, quests | Fish WahTools can't catch |
| Cosmic tools | Travel, missions and upgrades | Keeping a gearset for each class and for one combat job |
| Phantom Vision armor | Farms obols in the North Horn with BOCCHI, buys the pieces and upgrades them to +3, one role at a time, in the gearset you pick | Pieces with materia in them |
| Other armor | Shows what each piece costs | Farming and trading |

Along the way, Reliquary also:

- takes materials you already own from your retainers. If you're visiting another world, it goes home first
- also goes home to gather items that only appear at certain times
- farms in Occult Crescent in the gearset you pick under **Farm as**, for relic weapons and armor alike
- shows what it's doing in a small window, with your progress on books, Nexus light, Mahatma, Anima density and Alexandrite
- waits a few seconds before it teleports, and fights back if something attacks it on the way to a FATE
- follows the NPC in escort FATEs that an Animus book asks for
- farms tomestones with AutoDuty and Duty Support when you're short
- repairs your gear, with your own dark matter or at the nearest repair NPC
- skips the treasure chests in dungeons, so they don't fill your bags
- discards the crafting materials its fights bring in, after every book and step and when your bags are nearly full, if you turn that on
- looks for the last FATEs of an Animus book on other worlds, if you turn that on

The relic page follows the job you're on, and the **Overview** tab shows every stage of every weapon and tool on all your jobs.

The **Materials** tab adds up what all your jobs still need:

- **Buy all** buys what shops and NPCs sell
- **Take from retainers** gets what your current stages need
- **Gather all** gathers and fishes what's missing
- **Craft all** gets the crafting materials it can and crafts everything you're short on, then lists what's left for the market board
- for Novus it lists the materia to buy, with spares for failed infusions
- click an item's name to copy it, so you can paste it into the market board

In **Setup** (the gear) you can also:

- pick the duty for tomestones, and the one for Nexus light and Mahatma. By default Reliquary chooses that one by your job's level
- pick the combat gearset for dungeons. By default Reliquary takes the one with the highest item level
- pick the stats for your Novus weapon. By default it uses as few as possible, which is usually cheapest
- swap the Arcanaut's +1 and +2 pieces you carry for Phantom Vision pieces, which saves obols. Off by default
- pick the stats for your Anima, Manderville and Occultum weapons. By default that is Critical Hit, Determination and Direct Hit
- choose when to repair, and how often to retry a failed levequest
- set how much gil the aged parts for the Zodiac crafts may cost
- turn off tomestone farming, or turn on discarding junk and looking for FATEs on other worlds
- do the Zodiac quests along with the Animus books, which saves up to 10 dungeon runs from your second weapon on

`/reliquary setup` opens Setup, `/reliquary stop` stops what it is doing, and `/reliquary help` lists all commands.

The three dots next to the tabs change the look: Reliquary's own, Puni.sh, or the colors of your Dalamud theme.

It tracks ultimate weapons too, and comes in English, German, French, Japanese, Korean and Chinese.

</details>

<details>
<summary><b>Helper plugins</b></summary>

You don't need these just to track your progress. Setup (the gear) lists them under **Helpers**, with what each one does and which relics use it. Keep them up to date.

| Plugin | What it does for you |
|---|---|
| Knightshopper | Buys materials, or saves them as a shopping list |
| Artisan | Crafts turn-ins and components |
| Gather & Chill | Gathers materials (not released yet) |
| WahTools | Catches fish, collectables too, and hunts the monsters in Animus books |
| Questionable | Does the relic quests, their duties and the quests before them |
| MappingTheRealm | Travels to NPCs, zones, FATEs, retainer bells and other worlds |
| Boss Mod | Fights in FATEs, treasure maps and leves (not Boss Mod Reborn) |
| AutoDuty | Runs the duties for books, quests, light, aether and tomestones |
| BOCCHI | Farms drops and obols in Occult Crescent |
| Ice's Cosmic Exploration | Runs Cosmic Exploration missions and tool upgrades |

</details>

<details>
<summary><b>Something not working?</b></summary>

**A step stopped.** The small window says why. Fix that, then press **Do this step** again: it carries on from what you already have.

**It says Boss Mod is missing, but you have it.** Reliquary only works with Boss Mod, not Boss Mod Reborn. Turn Reborn off.

**It says MappingTheRealm is missing or too old.** You need version 2.0.0.0 or newer.

**It waits next to a FATE.** While farming, it leaves boss and escort FATEs alone, and FATEs that are nearly over or too high for your level. The small window says which one and why. It does do the ones an Animus book asks for.

**A trip takes long to start in a new zone.** MappingTheRealm maps every zone the first time you go there. The small window shows how far it is.

**Novus stopped halfway.** Some infusions failed and the materia ran out. The small window lists what to buy. Every stat starts with grade I, so buy that first.

**A helper isn't working.** **Helpers** in Setup (the gear) shows whether it's installed, switched on and ready, and how to fix it.

**Knightshopper won't buy anything.** In Knightshopper's **IPC** settings, turn on both purchase options and add RelicTracker (the name it knows Reliquary by) to the allowed plugins.

**Quests don't turn themselves in.** Turn on **Configure TextAdvance** in Questionable's settings.

**An Anima quest won't start its dungeons.** In Questionable's duty settings, turn on **Run duties with AutoDuty** and **Run content unsynced where safe**.

**Your gear isn't repaired.** Check **Repair gear at or below** in **Setup**. At 0 it never repairs.

**A finished relic isn't marked.** Your achievements cover most relics you no longer own. For the rest, link your [FFXIV Collect](https://ffxivcollect.com) profile in Setup (the gear).

**The Materials tab is empty.** Install and enable MogVault, then wait for it to finish loading.

</details>

[Report a problem](https://github.com/Kagekazu/RelicTracker/issues) · [Buy me a coffee](https://ko-fi.com/kagekazu)
