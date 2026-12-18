<div align="center">

<img src="images/icon.png" alt="Reliquary" width="128">

# Reliquary

**All the relics, a lot less grind.**

Pick a relic, press a button, and let your plugins do the boring parts.

</div>

## Why you'll like it

- **Know where you are.** Every relic weapon, tool and armor set, on every job: what's done, what's next and what it still needs.
- **Do this step.** One button does the quests, shopping, gathering, crafting, farming and trading for your weapon or tool's current stage.
- **Finish this relic.** Does stage after stage, and stops when it needs you.
- **No surprises.** You see what's left for you before you start, and **Stop** works at any time.
- **All your stuff counts.** Materials on your retainers count too, and Reliquary fetches them when a step needs them.

It covers relic weapons from Zodiac to Phantom, relic tools from Lucis to Cosmic, and the Eureka, Bozja and Occult Crescent armor.

## Install

1. Open `/xlsettings` → **Experimental** → Custom Plugin Repositories.
2. Paste this, tick it, and press **Save**:

   ```text
   https://puni.sh/api/repository/kage
   ```

3. Open `/xlplugins` and install **Reliquary** and **MogVault** (it counts everything you own).
4. Type `/reliquary` and pick your first relic.

**Coming from RelicTracker?** It's the same plugin with a new name. It updates like before and keeps your progress, and `/relictracker` and `/rtracker` still work.

## Your first relic

1. On the **Collection** tab, pick a relic, then a job.
2. Check what the stage still needs, and what's left for you.
3. Press **Do this step** and watch it go. A small window shows what it's doing.

Want to look around first?

- **Overview** - every stage of every weapon and tool, for all your jobs at once.
- **Materials** - your full shopping list, with buttons to buy, craft or gather it all.
- **Helpers** - which plugins Reliquary can use, and how to fix one that isn't ready.

You can also right-click a relic or material in your inventory to jump straight to it.

## Who does what

Reliquary does a lot, but not everything. This is how the work is split:

| Relic | Reliquary does | You do |
|---|---|---|
| Zodiac weapons | Quests and trades, Atma, Animus books and their leves, Alexandrite, Nexus light, Mahatma | One book leve (Someone's in the Doghouse), Novus materia, recreating extra Zodiac weapons |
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

Your job needs to be high enough for the step.

**Short on tomestones?** Reliquary farms them with AutoDuty and Duty Support, then buys what the step needs. You can pick the duty or turn this off in the settings (the gear button).

## Helper plugins

Reliquary is the boss, and these do the work. You don't need any of them just to track your progress, and the **Helpers** tab shows which ones your relics use.

| Plugin | What it does for you |
|---|---|
| Knightshopper | Buys materials, or saves them as a shopping list |
| Artisan | Crafts turn-ins and components |
| Gather & Chill | Gathers materials |
| WahTools | Catches fish and hunts the monsters in Animus books |
| Questionable | Does the relic quests and the quests before them |
| MappingTheRealm | Travels to NPCs, zones and FATEs |
| TextAdvance | Clicks through talk and fills in hand-ins |
| Boss Mod | Fights in FATEs and leves, and at treasure coffers |
| AutoDuty | Runs dungeons for books, light and tomestones |
| BOCCHI | Farms drops in Occult Crescent |
| Ice's Cosmic Exploration | Runs Cosmic Exploration missions and tool upgrades |

Keep them up to date: some steps only work with the newest versions.

## Something not working?

**A step stopped.** The small window says why. Fix that, then press **Do this step** again: it carries on from what you already have.

**A helper isn't working.** The **Helpers** tab shows whether it's installed, switched on and ready, and how to fix it.

**Knightshopper won't buy anything.** In Knightshopper's **IPC** settings, turn on both purchase options and add RelicTracker (the name it knows Reliquary by) to the allowed plugins.

**Quests don't turn themselves in.** Turn on **Configure TextAdvance** in Questionable's settings.

**A finished relic isn't marked.** Your achievements cover most relics you no longer own. For the rest, link your [FFXIV Collect](https://ffxivcollect.com) profile on the **Helpers** tab.

**The Materials tab is empty.** Install and enable MogVault, then wait for it to finish loading.

Still stuck? [Open an issue](https://github.com/Kagekazu/RelicTracker/issues).

## Support

Reliquary saved you a few evenings? You can [buy me a coffee on Ko-fi](https://ko-fi.com/kagekazu).
