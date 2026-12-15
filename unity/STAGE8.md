# Stage 8: cavalry improvements, castle and army growth (grey box)

## A. Cavalry

- **Spear brace.** Spear squads that see horse coming at them from up to 70 m stop and set spears toward it.
  - A threat inside 70° of their front is braced against at once. A threat on the flank needs angle/45 s to turn.
  - Spears pressed against the wall never brace toward the flank or rear.
  - A rider hitting a braced front takes 320 damage (about 0.7–1.3× its 288 HP), stops dead, and faces spears that deal 1.8× damage to horse.
- **The relief horse rides home.**
  - Each call charges for 20 s, or until a squad has lost 25 % of the riders it came with. Then the riders ride back out without stopping to fight.
  - Home, they go back into reserve at full health and are reused for the next call (2 calls a battle, pool of 180 knights).
  - Hit-and-run: 3.5 s in a melee, then wheel 35 m away and charge a fresh target. A target that braces is dropped.
- **Bot call decision.**
  - Score = exposed men (attackers within 28 m of the aim, facing away from the riders) − 2 × spear risk (spears in or near the path that face the riders or are braced). Entries scored: west, east, rear.
  - First call at ≥170 exposed. A second call only with ≥150 rested riders home for ≥20 s and ≥200 exposed.

### Seed table (`stage8_simtest.txt`, 5 seeds; the table header still reads "Stage 7")

| mode | wins | avg end | avg attackers left | riders lost |
|---|---|---|---|---|
| no input | 0/5 | — | — | — |
| bot, no horn | 5/5 | 614 s | 605 | — |
| bot + horn (good timing, flank) | 5/5 | 567 s | 596 | 45–51 / 180 (25–28 %) |
| bot + horn into the spear front (30 s, 75 s) | 5/5 | 451 s | 532 | 149–175 / 180 (83–97 %) |

**Rider losses meet the targets:** good use 25–28 % (target 20–35 %), frontal charge into spears 83–97 % (target ≥60 %).

**Not met: the frontal charge still ends the battle sooner and leaves fewer attackers.**

- Cause, from the numbers: the frontal charges still bowl over 128–249 attackers, against 28–75 for the good bot.
  - Only spear squads that see the riders coming brace. The swords and archers beside and behind the spear line are hit unbraced.
  - The test's "into the spears" riders keep fighting until destroyed. They trade 91 % of the knights for heavy early attacker losses, and attacker morale breaks sooner.
  - The good bot pulls its riders out at 20 s or 25 % losses, so it saves riders but kills less.
- The sim currently rewards spending the cavalry early.
- Next fix candidates:
  - Neighbouring squads shelter behind a braced line (no knockdown within ~10 m of braced spears).
  - Fewer kills per bowl-over.
  - A rider stuck in a braced front cannot hit-and-run.

## B. Campaign (castle and army growth)

- `Campaign.cs` (pure C#) holds `CampaignState`: gold, wood, stone, wall sections, towers, gate, class armour, garrison, results.
- Squad and class rules sit behind `ICampaignArmy` so the Army module (other branch) can replace them.
- The save format is in `CAMPAIGN_SAVE.md`; a sample is in `campaign_save_sample.json`.
- **Upkeep screen** (`BattleViewCampaign.cs`):
  - The castle shows its current damage behind the panel.
  - Tap a wall section bar to repair it (stone) or reinforce it (+50 % HP a level, max 2).
  - Raise towers at west/centre/east (solid wall + 20 archers).
  - Repair or reinforce the gate; recruit losses; armour per class (+25 % HP a level).
  - AUTO SPEND, then FIGHT.
  - After a battle, CONTINUE saves and returns to upkeep.
- **Carry-over:** 40 % of wall damage is mended for free and the rest stays. 50 % of the gate is mended (a broken gate comes back at 35 %). The dead stay missing until recruited. The horn is refilled each battle.
- **Enemy growth:** the attacking army is ×1.0 / ×1.2 / ×1.4 over the 3 battles.

### Headless 3-battle comparison (`stage8_campaign.txt`, 5 seeds, the bot commands every battle)

| policy | battle 1 held | battle 2 held | battle 3 | campaigns survived |
|---|---|---|---|---|
| no upgrades | 5/5 | 0/5 (all fell at 165–222 s) | — | 0/5 |
| bot upgrades | 5/5 | 4/5 (1 timeout with the castle standing) | 1 held, 4 timeouts with the castle standing | 5/5 standing at the end (1 full win) |

Without upkeep, battle 2 starts with 325–479 of 611 men and damaged walls, and the castle falls in about 3 minutes. The bot spends on recruits, repairs of the worst sections, gate repair, a tower, gate level, armour, then reinforcement.

## C. Delivery

- fps: `stage8_fps_*.txt`
- Video: `media/stage8_30s.mp4` (upkeep after battle 1 → battle 2 with the new tower and mended wall)
