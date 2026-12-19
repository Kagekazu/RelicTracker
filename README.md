<div align="center">

<img src="images/icon.png" alt="Reliquary" width="128">

# Reliquary

**All the relics, a lot less grind.**

</div>

See what every relic weapon, tool and armor set still needs, on all your jobs. For weapons and tools, press **Do this step** and Reliquary does the quests, shopping, gathering, crafting, farming and trading with your helper plugins. **Finish this relic** runs all the remaining stages one after another.

You always see what's left for you first, and **Stop** works at any time.

## Install

1. Add this in `/xlsettings` → **Experimental** → Custom Plugin Repositories, then save:

   ```text
   https://puni.sh/api/repository/kage
   ```

2. Install **Reliquary** and **MogVault** (it counts everything you own) from `/xlplugins`.
3. Type `/reliquary`, pick a relic and a job, and press **Do this step**.

**Coming from RelicTracker?** Same plugin, new name. Your progress is kept.

## More

<details>
<summary><b>What it does, and what's left for you</b></summary>

| Relic | Reliquary does | You do |
|---|---|---|
 | Zodiac weapons | Quests and trades, Atma, Animus books with their hunts, dungeons, FATEs and leves, Alexandrite maps, the Novus scroll and its infusions, Nexus light, Zodiac crafts, Mahatma | Melding the first weapon, Paladin's Holy Shield books, buying Novus materia, recreating extra Zodiac weapons |
| Anima weapons | Quests with their dungeons and trials, Luminous crystals, filling the weapon with aether, tomestone and Grand Company items | Earning Grand Company seals, Crystal Sand |
| Eureka weapons | Trades with Gerolt | Everything you farm inside Eureka |
| Resistance weapons | Quests, Thavnairian Scalepowder | Everything you farm inside Bozja |
| Manderville weapons | Quests, materials, turn-ins | Choosing stats on the last two |
| Phantom weapons | Quests, crafts, trades, Occult Crescent drops | The roulettes one quest asks for |
| Lucis tools | Class quests, materials, trades | Levelling to 50, melding for some class quests |
| Skysteel tools | Materials, collectables, trades, quests | Diadem materials, collectable fish |
| Resplendent tools | Crafter tools, start to finish | Gatherer and fisher achievements |
| Splendorous tools | Materials, collectables, trades, quests | Collectable fish |
| Cosmic tools | Travel, missions and upgrades | Keeping a gearset for each class and for one combat job |
| Armor | Shows what each piece costs | Farming and trading |

Along the way, Reliquary also:

- takes materials you already own from your retainers
- farms tomestones with AutoDuty and Duty Support when you're short
- repairs your gear, with your own dark matter or at a repair NPC
- skips the treasure chests in dungeons, so they don't fill your bags
- discards the crafting materials its fights bring in when your bags are nearly full, if you turn that on
- looks for the last FATEs of an Animus book on other worlds, if you turn that on

In **Setup** you can turn off the tomestone farming, turn on discarding junk, choose when to repair, and pick the stats for your Novus weapon and the duty for Nexus light and Mahatma.

It tracks ultimate weapons too, and comes in English, German, French, Japanese, Korean and Chinese.

</details>

<details>
<summary><b>Helper plugins</b></summary>

You don't need these just to track your progress. The **Helpers** tab shows which ones your relics use. Keep them up to date.

| Plugin | What it does for you |
|---|---|
| Knightshopper | Buys materials, or saves them as a shopping list |
| Artisan | Crafts turn-ins and components |
| Gather & Chill | Gathers materials (not released yet) |
| WahTools | Catches fish and hunts the monsters in Animus books |
| Questionable | Does the relic quests, their duties and the quests before them |
| MappingTheRealm | Travels to NPCs, zones, FATEs, retainer bells and other worlds |
| TextAdvance | Clicks through talk and fills in hand-ins |
| Boss Mod | Fights in FATEs and leves, and at treasure coffers |
| AutoDuty | Runs the duties for books, quests, light, aether and tomestones |
| BOCCHI | Farms drops in Occult Crescent |
| Ice's Cosmic Exploration | Runs Cosmic Exploration missions and tool upgrades |

</details>

<details>
<summary><b>Something not working?</b></summary>

**A step stopped.** The small window says why. Fix that, then press **Do this step** again: it carries on from what you already have.

**A helper isn't working.** The **Helpers** tab shows whether it's installed, switched on and ready, and how to fix it.

**Knightshopper won't buy anything.** In Knightshopper's **IPC** settings, turn on both purchase options and add RelicTracker (the name it knows Reliquary by) to the allowed plugins.

**Quests don't turn themselves in.** Turn on **Configure TextAdvance** in Questionable's settings.

**An Anima quest won't start its dungeons.** In Questionable's duty settings, turn on **Run duties with AutoDuty** and **Run content unsynced where safe**.

**Your gear isn't repaired.** Check **Repair gear at or below** in **Setup**. At 0 it never repairs.

**A finished relic isn't marked.** Your achievements cover most relics you no longer own. For the rest, link your [FFXIV Collect](https://ffxivcollect.com) profile on the **Helpers** tab.

**The Materials tab is empty.** Install and enable MogVault, then wait for it to finish loading.

</details>

[Report a problem](https://github.com/Kagekazu/RelicTracker/issues) · [Buy me a coffee](https://ko-fi.com/kagekazu)
