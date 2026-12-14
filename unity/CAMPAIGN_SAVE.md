# Campaign save format (stage 8)

The game saves one file, `Application.persistentDataPath/campaign.json`. It is written by `JsonUtility.ToJson(CampaignState)` when a battle starts and after every battle (CONTINUE). Source: `Assets/Scripts/Campaign.cs`. A sample from the headless test is `unity/campaign_save_sample.json`.

| field | type | meaning |
|---|---|---|
| `version` | int | format version, now 1. A file with another version is ignored and a new campaign starts. |
| `battle` | int | the next battle to fight, 1..3. 4 means the campaign is won. |
| `gold`, `wood`, `stone` | int | resources. Spoils after each battle: gold 200 + attackers killed/4 (+150 if held), wood 150, stone 200. |
| `secLvl[10]` | int 0..2 | reinforcement per wall section. A section is 8 columns of 2 m, west to east. Each level adds +50 % column HP. |
| `colHp[80]` | float | HP left in each 2 m wall column. 0 for towers and the gatehouse. Standing rows = ceil(hp / max × 5). |
| `secRows[10]`, `secHp[10]` | int, float | derived per section (fewest standing rows, HP sum), for readers. They are recomputed on load. |
| `tower[3]` | bool | campaign towers at x = −60, −20, 60. A tower makes its columns solid and adds a 20-archer squad on top. |
| `gateLvl` | int 0..2 | gate reinforcement, +50 % gate HP each. |
| `gateHp` | float | gate HP now. −1 means full. |
| `classLvl[8]` | int 0..2 | armour level per class index (0 spear, 1 sword, 2 archer, 3 cavalry): +25 % HP each. |
| `squads[]` | `{cls, size, men, vet}` | the garrison in sim order: castle squads without the commander, relief horse and tower archers. `men` is the number standing now and `size` is full strength. Missing men stay empty until recruited. `vet` (0..3) counts battles survived, worth +5 % HP each. |
| `results[]` | int | per battle fought: 1 held, 2 fell, 0 timeout. |
| `log[]` | string | one line per battle, shown on the upkeep screen. |

What carries over between battles:

- Wall damage: 40 % of the missing HP is mended for free. The rest stays until it is repaired with stone.
- Gate: 50 % of the missing HP is mended for free. A broken gate comes back at 35 %.
- Losses: routers come back; the dead stay missing until recruited (2 gold a man, cavalry 4).

The relief horse (the horn) is refilled for each battle.

Squad and class rules (HP multiplier, recruit and upgrade costs, maximum levels) sit behind `ICampaignArmy` (`Campaign.Army`). The class/commander module on the other branch can replace `GreyboxArmy` without changing this format.

## Gate 2: the lord's five nights (`mode = 1`)

Saved in `lordcampaign.json` in the same folder (the stage-8 `campaign.json` is not touched). Same `CampaignState`, `version = 1`, with these extra fields:

| field | type | meaning |
|---|---|---|
| `mode` | int | 0 stage-8 campaign, 1 the lord's five nights. A `lordcampaign.json` with another mode is ignored. |
| `battle` | int 1..6 | the next night (6 = all five survived). |
| `wallStage` | int 0..2 | 0 timber palisade (30 % wall HP, 50 % gate HP, quicker to climb, weaker to fight from), 1 stone wall, 2 stone wall + an outer curtain 14 m out that slows attackers. |
| `tower[3]` | bool | in mode 1 the towers stand at x = 48 (gate), 92 (east ladders), −104 (west tunnel). Each adds a 25-archer squad. |
| `barracks`, `smithy`, `infirmary` | int 0/1 | barracks: recruits cost 1 gold and 25 men join free each morning. Smithy: armour upgrades. Infirmary: half the fallen come back. |
| `perks[]` | int | lord perks taken (`BattleSim.PerkName`). |
| `offer[3]` | int | the perks on offer this day; empty once one is taken. |
| `posted[]`, `postX[]`, `postZ[]` | bool, float | where the player set each garrison squad in the day (index as `squads[]`). Unposted squads muster where they always do. |
| `lastKills`, `lastIncome`, `lastFallen`, `lastBack`, `champsByLord` | int | the last night's report; champions cut down by the lord over the campaign. |

What carries over between nights in mode 1: walls mend 30 % of the missing HP for free, the gate 40 % (a broken gate comes back at 30 %). Income each morning: 260 + 40 × night + kills / 3, +150 if all three waves broke, +60 per champion the lord cut down himself.
