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
