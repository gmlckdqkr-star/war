# Gate 1: the lord's banner (grey box)

Implements `unity/specs/GATE1_LORD_BANNER_SPEC.md`. New scene `Assets/Scenes/LordBanner.unity`, first in the build
(`Battle.unity` second). It reuses the stage-7/8 castle and sim; the player is the defenders' commander, on a horse.

Code: `Scripts/BattleLord.cs` (sim), `Scripts/BattleViewLord.cs` (controls, camera, feel, HUD), small hooks in
`BattleSim.cs` / `BattleHorn.cs` / `BattleView.cs`, `Editor/WarEditor.cs` (`SetupLordScene`, `LordTest`).

## Castle change
- The curtain wall is twice as wide: x −160…+160 (80 columns of 4 m, towers every 80 m).
- The three threats are 120 m apart: gate x=20, east wall x≈120, west wall x≈−100. At 9 m/s that is about 13 s of riding.
- **This changes the stage-7/8 battle too.** Their recorded tables (`stage8_*.txt`) were made on the narrow wall and no longer match it.

## Lord
- **Stick (left thumb, floating):** steers the horse in the direction the camera looks. Top speed 9 m/s.
  - Speeds up at 5 m/s², brakes at 7–10 m/s².
  - Turns fast at a walk (4.5 rad/s) and wide at a gallop (1.9 rad/s). Hauling round more than ~110° reins him in to 2.5 m/s.
  - A press of men in front slows a walking horse to 1.2–5.5 m/s.
- **Camera (right thumb drag):** orbits 14 m behind and above. It swings back in behind the horse while riding, pulls back and widens at a gallop, and looks down over the wall instead of hiding behind it.
- **Gallop (>5.5 m/s):** men in his path are ridden down (knocked over and thrown aside, 14 damage) and slow him a little.
- **CHARGE (button, 8 s cooldown):** 0.9 s at 14 m/s.
  - Everyone within 3.3 m in front is thrown 2.5–5.5 m and knocked down for 1.7–2.5 s, taking 22 damage.
  - 22 % die outright (45 % of archers and engine crews).
  - The 30 knights charge with him.
  - Feel: a 0.1 s hitstop on first contact, a white flash, camera shake, and the thrown men fly in a 0.6 s arc.
- **Banner (15 m):** squads under it deal ×1.6 damage and take ×0.6. They gain morale at +14/s. Routed squads rally on the spot.
  - Attacker squads within 20 m of him lose 5 morale/s.
- **HP 1600.** His mail lets 30 % of each blow through. Out of the press (no enemy within 8 m) he gets his breath back at 25 HP/s. At 0 he falls from the horse and the battle is lost (the whole garrison routs).

## Guards and orders
- 30 knights follow the banner and attack whatever comes within 16 m of it.
- Tap a blue banner to pick a squad, then press one of three buttons:
  - **FOLLOW:** rides with the lord and fights what comes near.
  - **HOLD HERE:** this becomes its new post.
  - **ATTACK:** goes for the nearest enemy ahead of the lord.
- Squads left alone hold their post. They attack enemies who get inside within 32 m of it, then go back.
- **HORN (once):** 120 relief horse (4 × 30) come out of the gate and charge where the lord is facing.

## Threats
| | what | breaks unattended | how the lord stops it |
|---|---|---|---|
| GATE | a ram (crew 20, under a roof: arrows barely hurt them, they never rout) plus 2 × 40 foot archers, 3 + 2 + 2 foot squads in waves at 4 / 110 / 215 s | gate opens at **87 s** on average (no input), then the foot floods the courtyard | ride out and kill the ram crew, or hold the gateway inside it |
| EAST | 4 ladders at once, a siege tower creeping up (at the wall at ~2:36 if its crew lives; a ladder that can't be pushed off and takes men 4× faster), waves at 18 / 125 / 200 s | 12+ men over the wall at **67–72 s** | ride down the men coming off the stairs; the banner makes the wall garrison hold |
| WEST | sappers dig from 3:00; at 3:30 a tunnel opens in the west courtyard and a squad of 30 comes up every 14 s (4 squads) | opens at 210 s by design | kill what comes up, then stand on the mouth with no enemy near for 3 s to collapse it |

- Breach chain: whatever gets in heads for the keep. The keep falls when 20+ attackers there outnumber its defenders 3:2 for 10 s.
  - The keep guard is only 25 spears. Pulling courtyard squads off their posts leaves their wall section thinner.
- Two or more threats past half way after 2:00: on average **122 s** per battle (of the 180 s after 2:00).

## HUD
- Time to dawn and the lord's HP bar.
- Three threat cards: severity bar, what is happening (gate %, men over the wall, tower %, tunnel %), and seconds of riding to get there.
- Edge markers that grow and pulse with severity.
- A minimap with squads, threats, the lord and his heading.
- Stick, CHARGE with its cooldown, HORN, and order buttons.
- A how-to-play line for the first 10 s, and a result screen ("tap to ride again" reloads the scene).
- Desktop: WASD, Space charge, H horn, 1/2/3 orders, mouse drag.

## Bot check (`gate1_bottest.txt`, 10 seeds, 5-minute battles)
| bot | defender wins | target |
|---|---|---|
| no input (the lord stands by the keep) | **0/10** (6 lord fell, 4 keep fell) | lose ✓ |
| rides to the gate and stays there | **1/10** (8 keep fell, 1 lord fell) | lose ≥80 % ✓ (90 %) |
| reads the threat cards and rides to the worst (and to the keep door when 8+ are there) | **10/10** (lord HP left 46–100 %) | win ≥80 % ✓ |

- The roaming bot also rides through enemy squads and out the other side instead of standing in them.
- It rests by the keep below 30 % HP until 70 %.
- It blows the horn when two threats are past half way (72–76 s in 9 of 10 battles).

Limits, stated plainly:
- A win means holding till dawn, not destroying the attack: about 800 of ~1100 attackers are still alive at 5:00.
- "East broke" (12 men over the wall) happens at 67–72 s even with the lord riding there. The banner then wins that fight, but the threat card says it broke.
- The bots read exact severity numbers. Whether a person can read the cards and markers fast enough on a phone has not been tested.

## Video
`media/gate1_30s.mp4`: 540×960, 30 s, lord's view.
- The roaming bot drives the stick, and its thumb is shown on the stick.
- Seed 2, from 1:35. It fights at the east stairs (a charge, thrown men), then rides to the gate.

## Run
- Bot check: `Unity.exe -batchmode -nographics -projectPath unity/WarProto -executeMethod WarEditor.LordTest -warSeeds 10 -warOut gate1_bottest.txt`
- Scene: `-executeMethod WarEditor.SetupLordScene`. The Editor menu "War/Setup Lord Banner Scene" does the same.
- Video: `WarProto.exe -screen-width 540 -screen-height 960 -warSeed 2 -warDemo record -warFF 95 -warRecord <dir>`

# Gate 1b: controls and feel (after the first phone test)

Player feedback: the camera and the controls felt disconnected, it needed first person, riding felt poor, and giving squad orders was awkward.

## Riding
- **Reins, not a direction:** the left stick's up/down is speed (up = ride on, down = pull up hard), sideways is turning.
  - Turning is fast standing still (3.4 rad/s) and wide at a gallop (1.0 rad/s).
  - A dead zone and a soft curve make small thumb moves gentle.
- **The camera is always behind the horse's head.** The right thumb only glances (±110°). Let go and the view returns in about 0.4 s. Glancing never changes where the horse goes.
- **Faster:** standstill to gallop in about 1.4 s (6.5 m/s²). Running into a crowd slows the horse and shakes the view.

## First person (default; VIEW button switches to third)
- From the lord's eyes you see the horse's neck and ears, and the banner lance in the right hand with its pennant at the tip. The lance is levelled during a charge.
- The view bobs with the gallop (small) and leans into turns (up to 8°). It lurches forward on a charge.
- FOV goes from 60° standing to 75° at a gallop.
- Wind streaks run out from the vanishing point, and dirt flies off the hooves.
- The phone vibrates only when a charge lands (Android/iOS).

## Squad orders
- The small banner taps are gone. There is a **card row along the bottom**, one card per squad: type, men, distance from the lord, and state (following / holding / fighting / RUNNING).
- **Tap a card:** three big buttons appear right above it: FOLLOW, HOLD HERE (where the lord is), ATTACK (nearest enemy ahead).
- **Move a squad to another spot** in either of two ways:
  - with a card open, tap the minimap;
  - drag a card onto the minimap.
- **ALL FOLLOW:** every free squad within 70 m rides with the banner.
- **Confirmation:** the card flashes, and an arrow over the squad plus a short dotted line to its destination show for 1.8 s.
- **Button sizes:** buttons are at least about 9 mm (cards 10 mm, order buttons 11 mm, CHARGE 20 mm) from the phone's DPI. The stick area stops above the card row and the order buttons.

## Regression check (`gate1b_bottest.txt`, 10 seeds)
| bot | defender wins (1b) | gate 1 |
|---|---|---|
| no input | 0/10 | 0/10 |
| stays at the gate | 0/10 | 1/10 |
| rides to the worst threat | 10/10 | 10/10 |

The bots still steer by direction. Only the faster acceleration reaches them.

## Video
`media/gate1b_30s.mp4`: first person, 540×960, 30 s.
- Seed 2, from 1:33: galloping, turning and a charge at the east wall.
- Then a squad card is tapped, FOLLOW is pressed, and ALL FOLLOW is pressed. The touches show as white dots.
- The roaming bot drives the horse, and its stick is drawn from its turn and speed.
