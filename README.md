# Reliquary

See what every relic weapon, tool and armor set still needs on each of your jobs, and let your helper plugins do the work.

Reliquary covers every relic weapon from Zodiac to Phantom, every relic tool from Lucis to Cosmic, and the Eureka, Bozja and Occult Crescent armor. It tracks your progress by itself. With the right plugins installed, it can also do the steps: quests, shopping, gathering, crafting, farming and trading.

Reliquary used to be called RelicTracker.

## Install

1. Open `/xlsettings` → **Experimental** → Custom Plugin Repositories.
2. Paste this, tick it, and press **Save**:

   ```text
   https://puni.sh/api/repository/kage
   ```

3. Open `/xlplugins` and install **Reliquary** and **MogVault**. MogVault counts the relics and materials in your bags, retainers, dresser and armoire.
4. Open Reliquary with `/reliquary`.

**Coming from RelicTracker?** Your saved progress moves over the first time you start Reliquary. `/relictracker` and `/rtracker` still work. If you use Knightshopper, allow Reliquary once in its IPC settings.

## How to use it

1. On the **Collection** tab, pick a relic, then a job.
2. The page shows the stage you're on, what it still needs, and what's left for you to do.
3. Press **Do this step**. A small window shows each action as it runs, and **Stop** works at any time.

**Finish this relic** does all the remaining stages in a row. When it reaches something only you can do, it prepares what it can for the later stages, then stops and tells you what's left.

The other tabs:

- **Overview** shows every stage of every weapon and tool against every job.
- **Materials** lists everything a relic still needs, with buttons to buy, craft or gather it all.
- **Helpers** shows which plugins Reliquary can use, what each one does, and how to fix one that isn't ready.

You can also right-click a relic or material in your inventory to jump straight to it.

## What it does, and what's left for you

| Relic | Reliquary does | You do |
|---|---|---|
| Zodiac weapons | Quests and trades, Atma, Animus books, Alexandrite, Nexus light, Mahatma | Book leves, Novus materia, recreating extra Zodiac weapons |
| Anima weapons | Quests, Luminous crystals, tomestone materials | Grand Company items, Crystal Sand, some dungeons and trials, filling the weapon with aether |
| Eureka weapons | Trades with Gerolt | Everything you farm inside Eureka |
| Resistance weapons | Quests, Thavnairian Scalepowder | Everything you farm inside Bozja |
| Manderville weapons | Quests, materials, turn-ins | Choosing stats on the last two |
| Phantom weapons | Quests, crafts, trades, Occult Crescent drops | The roulettes one quest asks for |
| Lucis tools | Class quests, materials, trades | Levelling to 50, melding for some class quests |
| Skysteel tools | Materials, collectables, trades, quests | Diadem materials, collectable fish |
| Resplendent tools | Crafter tools, start to finish | Gatherer and fisher achievements |
| Splendorous tools | Materials, collectables, trades, quests | Collectable fish |
| Cosmic tools | Travel, missions and upgrades | Keeping a gearset ready for each class |
| Armor | Shows what each piece costs | Farming and trading |

Each job needs to be high enough for its step. Anything Reliquary can't do is listed on the stage before you start.

**Short on tomestones?** Reliquary farms them in a Duty Support duty with AutoDuty, then buys what the step needs. You can choose the duty or turn this off in the settings (the gear button).

## Helper plugins

You don't need any of these to track your progress. The **Helpers** tab shows which ones your relics use.

| Plugin | What it does for Reliquary |
|---|---|
| Knightshopper | Buys materials, or saves them as a shopping list |
| Artisan | Crafts turn-ins and components |
| Gather & Chill | Gathers materials |
| WahTools | Catches fish and hunts the monsters in Animus books |
| Questionable | Does the relic quests and the quests before them |
| MappingTheRealm | Travels to NPCs, zones and FATEs |
| TextAdvance | Clicks through talk and fills in hand-ins |
| Boss Mod | Fights in FATEs and at treasure coffers |
| AutoDuty | Runs dungeons for books, light and tomestones |
| BOCCHI | Farms drops in Occult Crescent |
| Ice's Cosmic Exploration | Runs Cosmic Exploration missions and tool upgrades |

Keep them up to date: some steps only work with the newest versions.

## Questions

**A helper isn't working.** Open the **Helpers** tab. It shows whether the plugin is installed, switched on and ready, and how to fix it.

**Knightshopper won't buy anything.** In Knightshopper's **IPC** settings, turn on both purchase options and add Reliquary to the allowed plugins.

**Quests don't turn themselves in.** Turn on **Configure TextAdvance** in Questionable's settings.

**A finished relic isn't marked.** Your achievements cover most relics you no longer own. For the rest, link your [FFXIV Collect](https://ffxivcollect.com) profile on the **Helpers** tab.

**The Materials tab is empty.** Install and enable MogVault, then wait for it to finish loading.

**A step stopped.** The small window says why. Fix that, then press **Do this step** again: it carries on from what you already have.

## Support

[Issues](https://github.com/Kagekazu/Reliquary/issues) · [Ko-fi](https://ko-fi.com/kagekazu)
