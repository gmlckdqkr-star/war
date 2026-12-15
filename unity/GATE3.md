# Gate 3 — the realm: real-time preparation, timed waves, the enemy from beyond the hills

Continues from gate 2b (68ffcd0). The game now opens the realm (`-warRealm 0` gives the gate 2 five nights, `-warCampaign 0` the single battle).

## The loop

1. **Preparation (2–3 min of real time; 3:00 before wave 1, then 2:30).** The castle is seen from above and the sim runs at full speed.
   - Build, train, place, and level the lord.
   - The four works outside the walls produce all the time: farm (food), lumber camp (wood), quarry (stone), gold mine (gold).
   - Raiding bands of 10–30 orcs or goblins walk to a work and plunder it. A plundered work stops producing, its stock is carried off and it slowly burns down; mending costs wood.
   - **RIDE OUT** drops into the lord's view so he can cut them down (the knights ride with him). Or let them be.
2. **NEXT WAVE IN m:ss** counts down at the top (WAVE NOW skips the wait). At 0 the scene reloads into the wave.
3. **The wave** is seen from the lord only. There is no view from above; orders go through the squad cards at the bottom.
4. **A held wave pays its reward:** gold, and a perk to choose. Then the next preparation.
5. **Ten waves make a chapter.** Wave 5 brings the troll chief (their champion: the duel), wave 10 the dragon.

The save (`realm.json` in the app's data folder) is written after every step and every 5 s of a preparation. A restart resumes the preparation (timer and all) or the wave.

## Economy (`Scripts/Realm.cs`)

| | per second per level | outside the walls at | max level |
|---|---|---|---|
| Farm | 1.0 food | (-62, 32) | castle rank + 1 (palisade 1, stone 2, outer wall 3) |
| Lumber camp | 0.85 wood | (112, 26) | 〃 |
| Quarry | 1.0 stone | (-128, 16) | 〃 |
| Gold mine | 0.9 gold | (56, 6) | 〃 |

- **What things cost:**
  - Walls, towers and the gatehouse: gold + stone.
  - Barracks, smithy and infirmary: gold + wood.
  - A new squad: 3 food a man + gold by kind.
  - Recruits: 3 food + gold each.
  - Retraining and armour: gold.
  - The lord: gold for each level (HP +15 %, sword +12 %, up to level 5).
- **Income:** the works, plus the wave reward (110 + 20 × wave + kills / 6, +120 if all three parts were broken, +60 for each champion cut down by the lord).
- **Raiders:** 1 + wave / 3 bands each preparation (goblins from wave 3). Each steals 1.6 × (1 + 0.15 × wave) of the work's goods a second and burns it 0.9 % a second.

## The enemy (`Scripts/BattleFantasy.cs`; stats and counters in `WarDefs.cs`)

| enemy | what it does | its answer |
|---|---|---|
| Orc horde | fast (3.9), 125 HP, takes twice the losses before it wavers | braced spears: pikes ×1.6, spears ×1.35; boiling oil |
| Goblin sappers / bombers | sappers tunnel under the west wall (as before); from wave 2, bombers run at the west curtain and blow a hole (260 wall HP each) | the lord rides out and cuts them down (55 HP) |
| Troll | 2,500 HP, beats the gate or a wall column at 85 HP/s; arrows do ×0.3, most blows ×0.5 | ballista bolts (a troll in reach is the first mark, 320 a bolt), crossbows and pikes ×1.0, the duel |
| The risen dead | never rout; each one that falls gets up again once after 8 s, unless boiling oil (or the dragon's fire) caught it | oil; horse and swords ×1.35; kill them fast |
| Harpies | fly over the wall into the yard and go for the keep; melee ×0.45 | bowmen posted **in the yard** (×1.3); the wall walk faces out and does not shoot into the yard |
| Troll chief (wave 5) | 5,000 HP champion at the gate | the lord's duel, bolts |
| Dragon (wave 10) | 6,000 HP, circles at 26 m; every 9 s it breathes fire on the most crowded stretch of wall (80 to everyone within 10 m; a palisade takes 1,200 and stone 500 per column); every third pass it lands in the yard for 10 s | crossbows (0.34 HP/s a man), longbows, ballistae (42 HP/s each) within 70 m; stone towers shelter the men by them (×0.4); men in the yard when it lands |

Humans stay low-fantasy and real.

The new Blender models (`blender/make_models.py`) are Orc, Goblin, Troll, TrollChief, Skeleton, Harpy (flies 3 m up, wings beat), Dragon (wings beat), Farm, Lumber, Quarry and Mine. Their champion is drawn as an orc warlord, a head taller.

## Checks

All numbers below come from the runs whose full output is committed: `gate3_realm_test.txt`, `gate3_counter_test.txt`, `gate3_fps.txt`.

### Bots over a 10-wave chapter (`WarEditor.RealmTest`, 10 seeds)

Each wave is a full preparation (the raiders included) and then the wave from the lord.

| bot | won the chapter | waves held (avg) | produced | stolen by raiders | works burnt out |
|---|---|---|---|---|---|
| no input | **0/10** (falls at wave 2) | 1.0 | 284 | 421 | 2 |
| builds, lord idle (never rides out) | **0/10** (falls at wave 4) | 3.0 | 1,514 | 563 | 5 |
| good bot (rides at raiders, new troops for the foe, yard bowmen, lord levels) | **9/10** (the dragon brought down in 9) | 9.9 | 8,119 | 0 | 0 |
| good bot, first troops only (militia and archers) | 2/10 (the dragon brought down in 4) | 9.2 | 8,094 | 0 | 0 |
| good bot, raiders let be (5 seeds) | 0/5 (falls at waves 5–8) | 6.0 | 2,048 | 963 | 11 |

- **The new troops pay:** the same bot wins 9/10 with them and 2/10 without. Militia and archers hold to wave 9, but wave 10 takes the keep or the lord in 8 of 10: no bolts and too few heavy bows bring the dragon down in only 4 of 10.
- **What letting the raiders be costs:** production drops by three quarters (8,119 → 2,048 over the chapter). About 960 goods are carried off and 11 works burn out. The castle never gets past stone walls, and every chapter is lost (0/5).
- **Money stays short:** the good bot ends with 440–680 gold and 275–635 stone.
  - Gold runs out on the way: the outer wall, the gatehouse and the second barracks and smithy each wait a wave or two.
  - The bot that only builds ends with no food and no wood.

### Each enemy with and without its answer (`WarEditor.FantasyCounterTest`, 5 seeds, one wave each)

| enemy | without | with the answer |
|---|---|---|
| orc horde (w2) | 7 of ours fall | pikemen at the gate: **3** fall |
| goblin bombers (w8) | 4/5 held; 0–23 bombs reach the wall (up to 2,080 wall HP); 281 fall | the lord rides them down: 5/5 held; **0 bombs**; 112 fall |
| the dragon (w10) | **0/5** held; dragon at 46–97 % HP; 11–16 fires; 422 fall | crossbows + ballistae: 3/5 held; **down in 5/5** after 5–6 fires; 304 fall |
| trolls (w8) | 112 fall; 1,445–3,115 HP of damage to the gate and walls | two ballistae: 104 fall; 1,101–2,869 (a small gain) |
| the dead (w6) | 34 fall; 109–156 rise again | boiling oil: 43 fall; 130–163 rise; 0 burnt for good (**the answer does not work yet**) |
| harpies (w9) | 170 fall | bowmen in the yard: 215 fall (**worse**: the squad leaves the wall) |

Three answers work clearly: pikes, the lord against the bombers, and bows and bolts against the dragon.

- **Trolls:** the ballistae help only a little.
- **The dead:** the oil never reaches them. Oil is poured only on men at the wall foot and on ladders, and the dead die elsewhere.
- **Harpies:** taking a squad off the wall costs more than it saves.

These two (the dead and harpies) are listed under known limits as the first fixes for the next gate.

### FPS with the dragon (`-warDemo lordfps -warWave 10`, RTX 2060 SUPER, full garrison of the new troops)

| screen | avg fps | worst frame | units alive (avg) |
|---|---|---|---|
| 1280×720 | 298 | 10 ms | 2,376 of 3,345 |
| 2400×1080 | 311 | 10 ms | 2,377 of 3,345 |

Measured at 66–83 s of wave 10, with the dragon in the air (2 fires). The dragon is one extra instance; its fire and the burning wall are a few dozen particles. The cost is the same as a gate 2b night.

## Video

`media/gate3_60s.mp4` (1600×720, 60 s, Korean UI):
1. The preparation before wave 10 from above: the works outside the walls, the stores and the timer.
2. The gold mine upgraded, and a bow squad sent into the yard for the harpies.
3. A raiding band plundering a work (smoke and fire over it); RIDE OUT, and the lord rides it down.
4. Back above, the timer runs out.
5. The wave from the lord.
6. The dragon's fire on the wall, the camera looking up at it.

## Known limits

- The dragon is moved by the main thread, not the Burst job, and hit by an analytic sum of the bows and bolts in reach. Single arrows are not drawn hitting it.
- Raiders only come during preparations; the works are not attacked in a wave.
- Two answers are not yet worth their price (counter table): oil does not burn the dead for good (it is poured only at the wall foot and on ladders), and bowmen in the yard cost more on the wall than they save against harpies. Trolls take only a little more from ballistae.
- Squads formed or retrained during a preparation join at the next wave. The men already on the field stay as they are.
