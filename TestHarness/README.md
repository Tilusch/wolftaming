# Headless in-game tests

These scenarios run Wolf Taming on the real Vintage Story dedicated server, with simulated players
("bots") that send the same packets a game client sends: joining, moving, selecting hotbar slots,
Ctrl + right clicking gear slots, using held items, tool modes, bag inventory packets, melee hits and chat
commands. The checks then read the server's state (entity attributes, inventories, AI tasks, the vanilla
ownership registry).

This folder is test-only. It is not part of the packaged mod and must never be installed on a real server.
It relies on public but unofficial types of `VintagestoryLib.dll` and is pinned to game version 1.22.7.

## Running

```bash
bash build.sh
```

```bash
VINTAGE_STORY=/path/to/vintagestory-server WTT_TIMEOUT=1200 bash TestHarness/run.sh raise ownership+ownership2 gear+gear2 follow recall combat hunt
```

`WTT_TIMEOUT` is the time limit per server boot in seconds (default 420). `raise` needs the longer limit: it waits
while a pup eats 12 meals on its own, and the vanilla eat task looks for food at most every 15 seconds.

Each argument gets a new world. Scenarios joined with `+` run on the same world in separate server boots,
which is how persistence across a restart is tested. The script prints one line per scenario and exits
non-zero if any check failed or the server logged an error. Reports are written to
`$WTT_DATA/<group>/wtt-report-<scenario>.json` (default `/tmp/wolftaming-test`).

## Scenarios

| Scenario | What it covers |
|---|---|
| `raise` | A wild pup and an elk fawn raised side by side from food dropped on the ground (nothing is taken from the hand), the fed pup becoming an unclaimed wolfdog, under-fed and unfed pups becoming wild wolves, dog pups of every breed maturing into their breed, no dog and no elk having the breeding behavior |
| `ownership`, `ownership2` | Scarf vs collar, the newest collar replacing the earlier dog exactly as a second medallion replaces the earlier elk (also with the first animal unloaded), collar swap, elk + dog, simultaneous claims, release, a killed dog being simply dead, restart |
| `gear`, `gear2` | Armor and helmet damage reduction, a poultice healing an elk but not a dog, corgi layout, names of the gear spots, the 8 slot backpack, non-owner lock-out, restart, the backpack of a dead and harvested dog used next to its carcass window |
| `follow` | Ordinary following without teleports, Stay and Follow, the flute reaching only the caller's own collared dog, ending with the collar |
| `recall` | Dog Bone Flute vs vanilla bone flute and elk: settings, clear path, obstacle, distance limits, unloaded animals, lethal damage |
| `combat` | All four stances, attack target, call off, Passive mid-bite, recall during a pursuit, two players commanding two dogs, PvP on and off, pups |
| `hunt` | The Aggressive stance: which creatures are hunted and which are spared (asked of the dog's target policy on real spawned creatures, and shown in real fights), bred against wild, other players with PvP on, the 40 block leash on the owner, the 20 block leash on a Stay spot, the Stay spot moving with a flute call, giving up on an animal in a closed pen (within seconds) or one it cannot catch (after 20 seconds), a long fight that keeps bringing bites, call off and flute call during a hunt or a defensive fight, the same animal being hunted again after two minutes, and an attacker of the owner taking precedence over a hunt |

## What these tests cannot see

No game client runs here. Rendering, the tool mode dialog and HUD icon, handbook pages, the crafting grid,
sounds and animations still need a look in a real client.
