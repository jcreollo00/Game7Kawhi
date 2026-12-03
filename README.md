# Game 7: The Shot (ICS 485 Project 3, XR for Quest 3)

Relive the final 4.2 seconds of Game 7 of the 2019 Eastern Conference Semifinals (May 12, 2019, Toronto):
Kawhi Leonard's corner fadeaway over Joel Embiid that bounced on the rim four times before it dropped.
You are a **spectator**, not a player. It is an experience, not a game.

## What's in it
| Rubric item | What we built |
|---|---|
| Content suitability | A moment that is famous because of *where you were* and *time*: both are things only XR can give you. |
| Representation | Full-scale arena (NBA court dimensions), 10 players, a ~8,000-fan instanced crowd, a jumbotron, a shot clock, and a red LED at 0.0. Bullet time freezes the ball on the rim. The shot arc, numbered rim bounces and player names appear when time is frozen. |
| Interaction | Controller buttons: play/freeze time, slow motion (1x / 0.5x / 0.25x), restart. A floating panel follows your gaze. Time auto-freezes at **0.0 with the ball on the rim**. |
| Locomotion | Seat-to-seat teleport with a fade (comfortable), the template's teleport and smooth move inside the arena, and a **tabletop mixed-reality mode** that shrinks the arena onto your real table (passthrough). |
| Sound design | 10 spatial crowd emitters around the bowl, dribbles and 4 rim clanks from the ball itself, the buzzer from the jumbotron, a crowd hush during the bounces, and a roar on the make. A heartbeat plays while the ball is on the rim. Slow motion pitches the audio down, and bullet time muffles the arena. |

## Controls (Quest 3 controllers)
| Button | Action |
|---|---|
| **A** | Start / freeze time (bullet time) / continue |
| **B** | Speed: 1x, 0.5x, 0.25x |
| **Y / X** | Next / previous seat |
| Right stick click | Restart from the inbound |
| Left stick click | Tabletop (mixed reality) view |
| Menu (left) | Show / hide help |
| Left stick / right stick | Walk / turn (template locomotion) |

Keyboard in the Unity editor: Space, C, X/Z, keys 1–7 (seats), R, V, H, and the arrow keys to walk and turn.

## Seats
1. Baseline courtside 2. Raptors bench 3. Lower bowl, behind the shot 4. Behind the basket
5. 300 level, upper deck 6. On the floor, beside Kawhi 7. Above the rim

## Project setup (one time, already done if you cloned the repo)
1. Unity Hub → **New project** → Unity 6 → **Mixed Reality** template (the VR template also works) → Create.
2. Copy the `Game7` folder into the project's `Assets` folder.
3. In Unity: menu **Game 7 → Build Game 7 Scene (new scene)**. It creates `Assets/Game7/Scenes/Game7.unity`,
   adds the template's XR rig, and puts the scene first in the build list.
4. Press **Play**.

## Build to the Quest 3
1. Quest: turn on Developer Mode (Meta Horizon phone app → Devices → Developer Mode). Plug in with USB-C and allow USB debugging.
2. Unity: **File → Build Profiles → Android → Switch Platform**.
3. **Edit → Project Settings → XR Plug-in Management → Android tab**: OpenXR checked, with the **Meta Quest** feature group.
   Under **Project Validation**, click **Fix All**.
4. Build Profiles → **Build And Run** (save the .apk outside `Assets`, e.g. a `Builds/` folder).

## Team workflow
- Everyone uses the **same Unity version** (check `ProjectSettings/ProjectVersion.txt`).
- Pull before you start, and commit small. Two people editing `Game7.unity` at once causes merge conflicts.
  Most things are built from code, so edit scripts or prefabs instead of the scene when you can.
- Player choreography lives in **Game7 Arena → Cast** (Inspector). Each path key is `(time, x, z)`;
  select Cast to see the paths in the Scene view. Seats are objects under **Game7 Arena → Seats**, and you can drag them.
- Sound effects: drop clips into the slots on **Game7 → Game7 Audio**. The real broadcast audio is copyrighted:
  it's fine for the class demo and video, but keep the repo private and don't post the video publicly with it.
- Don't commit files over 100 MB (GitHub will reject the push).

## For teammates: where to plug things in
| You want to add | Where | Notes |
|---|---|---|
| **Real Game 7 audio** | `Game7` object → **Game7 Audio** → *Game Audio* | Set *Game Audio At Inbound* to the second in the clip when Gasol inbounds. The clip follows the replay: it pauses in bullet time and slows down in slow motion. Tick *Mute Generated Crowd/Effects* if the clip already has them. |
| **Audience models** | `Game7 Arena/Crowd` → **Crowd Renderer** | *Fan Mesh + Fan Materials* = static model, GPU-instanced (thousands, cheap). *Fan Prefabs* = animated fans (e.g. Mixamo + cheering Animator) placed in the closest *Max Prefab Fans* seats. |
| **Premade stadium** | `Game7 Arena` → **Arena Builder** → *Custom Venue* | Untick *Build Seating Bowl / Roof / Jumbotron* (keep *Hoops* so the ball physics matches). Line the stadium up with the orange court + rim gizmos. Add **Crowd Section** components on its seating blocks and untick *Use Arena Rows* on the Crowd. *Venue Roof Child Name* hides its roof in tabletop mode. |
| **Player models** | `Game7 Arena/Cast` → player → *Model Override* | Any **Humanoid** model (Mixamo FBX: Rig → Animation Type = Humanoid). It is scaled to the player's height and posed from the same choreography, with no animation clips needed. Kawhi uses *Body Style = Simple* until his model is added. |

## Ball physics
The shot is a real simulation (`BallPhysics.cs`): size-7 ball (0.1193 m, 0.624 kg), drag, Magnus lift
from backspin, impulse collisions with the rim, backboard and floor (bounce + friction that changes spin),
and a net that slows the ball. **Game 7 → Bake Ball Physics** searches release speed, angle, aim and spin
until the ball touches the rim 4 times and drops. That gives about 7.9 m/s and about 3.8 rev/s of backspin.
The result is saved to `Assets/Game7/ShotBake.asset`, so it plays back identically on the Quest.
**Re-bake after changing Kawhi's path, the release time or the physics settings** on the Ball.
The inbound pass is a solved physical throw, and each dribble is a physical floor bounce (restitution 0.83).

## Notes / honesty
- Player positions and timing are approximations of the broadcast, tuned by eye. No NBA or team logos are used.
- AI disclosure: the code scaffold was written with Claude (Anthropic) and then tested and tuned by the team.
