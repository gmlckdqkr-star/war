# Gate 2: the tactical view, living formations, the general's tools, the castle's five nights

Continues from gate 1c (1e3dc9f). Scene `LordBanner.unity`. The game now starts the five-night campaign (`-warCampaign 0` gives the single battle).

Code:
- Sim: `Scripts/BattleGeneral.cs` (stamina, war cry, banner, champions, perks, paths, tactical orders), organic movement in `BattleSim.cs` (`UnitJob`).
- Campaign: `Scripts/LordCampaign.cs` (nights, sites, costs, the morning's sums, campaign bots).
- View: `BattleViewTactic.cs` (tactical view), `BattleViewDay.cs` (day screen, castle look), `BattleViewGeneral.cs` (abilities and champion HUD), `BattleViewGate2Rec.cs` (video).
- Tests: `Editor/WarEditor.cs` (`LordTest`, new `LordCampaignTest`).
- Models: `blender/make_models.py`, which adds Champion, PalisadeBlock, PalisadeTop, OuterWall, OuterPost, Barracks, Smithy, Infirmary and BuildStake.

## How to play (short)
- **Night (riding):**
  - Left thumb: the reins. Right thumb: look around.
  - CHARGE costs 25 of the horse's wind. The bar under CHARGE is the wind: the horse tires at a gallop and gets its breath back at a walk. A winded horse can't go faster than a trot.
  - WAR CRY (40 s cooldown): your squads within 28 m gain morale, and routed squads rally. Enemies within 14 m lose heart.
  - BANNER (60 s cooldown): plants your banner where you stand for 30 s. Your men inside the 18 m ring take a quarter less damage and gain morale. The enemy inside loses morale.
  - Keys: Space charge, R war cry, B banner, H horn, T tactical view.
- **TACTIC button (night):** the camera rises over the castle and time runs at a quarter speed.
  - Tap a squad (its card, or the squad on the field) to pick it. With nothing picked, drag a box to pick several.
  - Tap the ground and they go there, side by side, facing the enemy.
  - Drag a line and they walk it (the line is rounded off). They end facing the way the line ends.
  - Pinch, or WIDER/DEEPER, to set how wide the line is. HOLD / CHARGE (nearest foe) / FOLLOW (the lord). Press TACTIC again to go back behind the lord.
  - With nothing picked: pinch to zoom, two fingers to pan. On PC, use right drag and the wheel.
- **Day (between nights):**
  1. The night's report, then pick 1 of 3 perks.
  2. Tap the build sites (walls, three towers, gatehouse, barracks, smithy, infirmary), then BUILD. You can also REPAIR, RECRUIT and buy ARMOUR (needs the smithy, applies to the picked squad's class).
  3. Pick squads and tap the ground to set where they stand tonight. This is kept for the night.
  4. Press NIGHT FALLS.

## 1. Tactical view
- The camera blends up in 0.7 s, looking down at 56°, about 250 m over the castle. Pans and zooms ease in.
- Time ×0.25 at night. The day doesn't step at all.
- Paths: drawn points are resampled every 5 m and the corners are cut twice. Each squad gets its own path, offset sideways so the squads walk abreast. A squad moves to its next point when its anchor is within 4 m of it.
- On the field you can see the gold rings of the picked squads, their front as it will form, chevrons running along the paths, and the line you are drawing.

## 2. Formations that move like men (inside the Burst job)
- Every man has two fixed random numbers. They set his own offset inside his slot (0.2 m, or 0.55 m for horse at the charge), his speed (±10 %), and the moment he steps off.
- **The ripple:** the front rank steps off first. Each rank behind starts 0.16 s later, with up to 0.35 s more per man. A man who is far out of place (>30 m) goes at once.
- Turning uses the existing smooth wheel. Paths are rounded.
- **At the contact line:** the front ranks shove back and forth (a slow sway, out of step with each other).
- **Low morale:** the ranks shake and the rear drifts back. At rest, men shift on their feet a little.
- The outer wall slows attackers to 22 % for the 1.4 m they need to climb it.

## 3. The general
- Horse wind 100 (×1.5 with STRONG HORSE). It drains 7/s above 6 m/s and refills 15/s below 3.5 m/s.
- War cry and banner: see the controls above.
- **Champions:** one named man leads each wave: ORVAN THE BLACK WOLF, SIR GAUT IRONJAW, HRODRIC THE RED.
  - He is the first man of the wave's biggest sword squad: HP 1500 × the night's strength, a head taller, horned helm, red cape and pennant.
  - His squad and the squads within 20 m fight as under a banner. He hits the lord for 28 HP/s within 3.2 m, a charge can't kill him at once, and he shrugs off knockdowns.
  - On the screen: his name over him, and his strength at the top when you are close. The first time you reach him, time slows for 1.3 s and "DUEL" appears.
  - When he falls, his wave loses 45 morale and breaks once its foot is down to 72 % of its strength (instead of 60 %). If the lord cut him down, that night pays +60 gold.
- **Perks (1 of 3 each day):** SPURS (charge every 5.6 s), WIDE BANNER (aura 21 m), KEEN BLADE (cuts +40 %), STRONG HORSE (wind +50 %), LOUD HORN (war cry every 26 s), STUBBORN FLAG (banner 45 s), HEAVY MAIL (HP +25 %).

## 4. The castle's five nights
- Five nights. The enemy's strength by night: ×0.8, 1.05, 1.35, 1.7, 2.0 (sizes of their foot squads).
- Dawn saves the castle only if fewer than 70 attackers are over the wall. Otherwise the night is lost ("the walls are theirs").
- **Walls:**
  - Timber palisade at the start: 30 % wall HP, 50 % gate HP. Climbers get over 1.6× faster, and defenders on it fight with a smaller edge.
  - → stone wall (650 gold).
  - → outer wall (900 gold): a low curtain 14 m out with a gap at the gate. Attackers crawl over it under the archers.
  - The models change: logs and sharpened tips, then stone blocks and merlons, then the outer curtain.
- **Other sites:**

  | Site | Cost | Effect |
  |---|---|---|
  | Towers at x = 48 / 92 / −104 | 260 each | 25 archers each; the wall there can't be breached |
  | Gatehouse | 220 / 440 | gate HP +50 % each level |
  | Barracks | 350 | 25 free recruits each morning; recruiting costs 1 gold a man |
  | Smithy | 380 | armour |
  | Infirmary | 300 | half of each night's fallen come back |

- **Each morning:**
  - Walls mend 30 % of the damage for free and the gate 40 %. The rest costs gold to repair.
  - Income: 260 + 40 × night + kills/3 + 150 if all waves broke + 60 per champion the lord cut down.
- Saved in `lordcampaign.json` (see `CAMPAIGN_SAVE.md`). Upkeep code from stage 8 is reused (walls, gate, garrison, recruiting, armour, the `Campaign` rules).

## Checks
- **Regression** (`gate2_bottest.txt`, 10 seeds, single battle):
  - no input: 0/10 wins.
  - stays at the gate: 1/10 wins (it loses 90 %).
  - rides to the worst threat: 10/10 wins, 8 with all waves broken.
  - The riding bot used 2–5 war cries and 3–4 banners a battle. 2 champions fell each battle, but **none by the lord's own hand**: the bot rides at them yet others finish them.
- **Campaign** (`gate2_campaign_test.txt`, 6 seeds, riding bot):

  | Bot | Survived all 5 nights | Average nights | Notes |
  |---|---|---|---|
  | builds nothing (recruits and repairs only) | 2/6 | 3.7 | fell on night 4 four times |
  | builds (stone wall on day 1, then towers and barracks) | 5/6 | 4.8 | mostly breaks all three waves |

- **Frame rate** (Windows build, RTX 2060 SUPER, 1280×720, `-warDemo lordfps`, single battle, 1500 units): 399 fps on average, worst frame 52 ms.
  - Not measured: night 5 at ×2.0 (about 2,600 men) and phones.

## Video
`media/gate2_45s.mp4`: `-warDemo gate2 -warRecord <dir>`.
- Night 1 is played off camera by the bot.
- Then, in order:
  1. Day report, perk.
  2. Close on the palisade, BUILD, and it becomes stone.
  3. East tower. A squad is set at the gate.
  4. Night in the tactical view: two squads walk a drawn curve, and a line is made wider.
  5. Fast-forward to a champion, then banner and war cry from the lord's view.
  6. Formations from above at full speed.

## Known limits
- The outer wall is a low curtain that slows attackers, not a second siege line with its own ladders.
- In the day, squad width is not saved for the night (only the place).
- A box can only be dragged when nothing is picked (otherwise the drag draws a path).

---

# Gate 2b — Korean UI and troop types by castle stage

The game structure is unchanged from Gate 2: five nights, with building in the day.

## Korean
- **Strings:** every on-screen string goes through `Loc.T()` (`Assets/Scripts/Loc.cs`).
  - It holds one table of (English, Korean) pairs. English is the fallback.
  - Lines with `{0}`/`{1}` are patterns (numbers and names are kept). The other lines are whole-word phrases, longest first.
  - `-warLang en` switches Korean off.
- **Font:** Noto Sans KR (SIL OFL 1.1), subset to the characters in the table. It is 56 KB, with 406 glyphs.
  - Files: `Assets/Resources/Fonts/NotoSansKR-UI.ttf` and `OFL.txt`.
- **Adding a Korean string:**
  1. Run `node unity/tools/loc_chars.js` to list the characters needed.
  2. If a character is new, rebuild the font: `node unity/tools/make_font.js <NotoSansKR variable .ttf> unity/tools/loc_chars.txt <out.ttf>`.
- **Phone screens:** checked at 1600×720 (20:9), the frames of `media/gate2b_30s.mp4`.
  - The troop panel's rows now shrink with the screen height, so the send-home row no longer covers the last troop kind.

## Troop types (`Tp` in `WarDefs.cs`; each fights with a base class behaviour and its own stats)
| Castle stage | Unlocks | Role / counter |
|---|---|---|
| Timber palisade | Militia, Archer, Hunter | Militia: cheap spear line. Hunter: short-range javelins, hits hard. |
| Stone wall | Spearman, Sword & shield, Crossbow, Knight | Crossbow bolts ignore 80 % of armour and pick plate and horse first. Sword > spear. |
| Outer wall | Pike, Longbow, Heavy horse, Boiling-oil crew, Engineers, Ballista crew | Pike ×1.6 against horse. Longbow 150 m, hunts their archers. Oil burns climbers and the ram's crew. Engineers mend the wall. Ballista bolts go to engines first. |

- **Barracks** (two levels) raise the squad slots: 7 → 9 → 11. They also make men cheaper and give free recruits.
- **Smithy** (two levels) raises squad size (40 → 45 → 50) and unlocks armour levels per troop type.
- **Day screen → TROOPS panel:**
  - Form a new squad, retrain the picked squad, or send it home.
  - A locked kind shows the wall it needs.
- **The enemy:**
  - From night 3, some foot come in plate (Heavy).
  - From night 4, their horse waits for the gate.
- **Models:** each troop kind has its own Blender model (`unity/blender/make_models.py`, 11 new).

## Checks
- **Regression** (`gate2b_bottest.txt`, 10 seeds, single battle):
  - no input: 0/10 wins.
  - stays at the gate: 1/10 wins.
  - rides to the worst threat: 10/10 wins (8 with all waves broken).
  - These are the same as Gate 2.
  - The first run showed no input winning 5/10, for two reasons: the gate wave's layout had changed, and the new wall-shooter targeting also applied to the single battle. Both now apply to the campaign only.
- **Counters** (`gate2b_counter_test.txt`):
  - Setup: night 4, stone wall, 5 seeds. One change per row against the base garrison.

  | Change | Held | Our fallen | Effect |
  |---|---|---|---|
  | base (archers on the gate wall) | 5/5 | 249 | men in plate killed 50 |
  | crossbows on the gate wall | 5/5 | 222 | plate killed 84, horse killed 44 (vs 31) |
  | pikes at the gate | 5/5 | 246 | gate squad lost 4.6 (spearmen 11.4) |
  | + ballista | 5/5 | **182** | 27 killed by bolts |
  | + boiling oil (east ladders) | 5/5 | 229 | 15.6 burnt, ladders toppled |
  | + engineers | 3/5 | 282 | gate HP 100 %, 3,739 wall HP mended; the posts they take thin the wall |

- **Campaign** (`gate2b_campaign_test.txt`, 10 seeds, riding bot):

  | Bot | Survived 5 nights | Average nights |
  |---|---|---|
  | builds nothing | 0/10 | 3.2 |
  | builds, first troops only | 6/10 | 4.2 |
  | builds, new troops (retrains as walls unlock) | 5/10 | 4.1 |

  - The new troops do **not** beat the first troops in the bot campaign.
    - The bot spends its gold on retraining instead of barracks.
    - Ground squads only fight inside the walls, so their kind matters little to a bot that never moves them.
    - The counters do work one at a time (table above). In the campaign, the money they cost is the limit.
- **Frame rate:**
  - Setup: night 5, every troop kind, about 2,800 men. Windows build, RTX 2060 SUPER, 1280×720, `-warDemo lordfps -warNight 5`.
  - Result: 386 fps on average, worst frame 5 ms.

## Video
`media/gate2b_30s.mp4` (Korean, 1600×720): `-warDemo gate2b -warRecord <dir>`.
- Night 1 is played off camera.
- Then, in order:
  1. The stone wall, the outer wall.
  2. The TROOPS panel: the hunters are retrained as crossbows, and an oil crew and a ballista crew are formed.
  3. Night: boiling oil at the gate, and a ballista bolt at the siege tower.
  4. The lord's view.
