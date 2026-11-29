# Wolf Taming

Raise a wolfdog, fit it with a collar and take it travelling. This standalone mod targets Vintage Story 1.22.7. Install the release ZIP in your Mods folder on both client and server.

## Raising a dog

Right-click a wild wolf pup with a **bone, raw bushmeat, raw redmeat or raw poultry**. Give it one piece at a time and let it chew. A wild pup normally waits 1–1.5 game hours between meals. The vanilla growth behavior counts portions eaten. At 12 portions the pup grows into an unclaimed wolfdog of the same sex. A pup that matures before reaching 12 portions grows into a wild wolf. Its normal growth time is 336 game hours. Give it room to grow into the adult hitbox.

Trader and homebred dog pups mature in 336 game hours and keep their breed. To breed dogs, keep a male and female of the same breed near each other and feed the female. Adult dogs use the same mouth-feeding interaction. Pups do not fight.

## Equipment and ownership

Aim at the **attachment point** on the dog. The base body and the collar, helmet, armor and backpack points are separate targets.

| Action | Default input |
| --- | --- |
| Claim an unowned adult | Hold an actual dog collar and Ctrl + right-click its neck. A new claim starts in Neutral. |
| Change collars | Ctrl + right-click the same slot with the replacement collar. The old one returns to your hand. |
| Release the dog | Ctrl + right-click its collar with an empty hand, or swap the collar for a scarf. |
| Equip armor, helmet or backpack | Ctrl + right-click the corresponding attachment point on your dog with the gear. |
| Take equipment off | Ctrl + right-click its attachment point with an empty hand. |
| Use the backpack | Right-click the attached pack. It has eight slots. The items travel with the pack when you take it off. |

Each player can have one collared dog and one elk. A collar on an unloaded dog still counts. Removing the collar ends the dog's follow and command access and frees the claim. A scarf is cosmetic. Corgis have only the collar/scarf slot. Other breeds can wear armor and a helmet together. Each piece reduces the damage that gets past the previous piece.

## Flute and combat

Craft a **dog bone flute** in one vertical column with a bone on top, a stick in the middle and a knife at the bottom. The knife is a tool. The vanilla elk flute and the dog flute call their respective animals.

| Action | Default input with the dog bone flute |
| --- | --- |
| Recall | Right-click. This works with any command selected. |
| Select a command | Press **F** for the tool-mode menu. The flute tooltip shows the selection. |
| Give the selected command | **Shift + right-click**. For **Attack target**, aim at a creature within normal selection reach. |

A collared dog follows its owner during travel and after combat. The flute uses the vanilla elk recall. It can call a loaded animal within 1,000 blocks, subject to the same four-second flute cooldown, health checks, pathfinding and conditional teleport as the elk. A blocked route can leave the animal where it is. Mortally wounded animals need help where they fell.

| Command | Effect |
| --- | --- |
| Passive | Disengage immediately and ignore attacks. |
| Neutral | Retaliate when an attacker damages the dog. |
| Protective | Also defend the owner and assist against a creature the owner hits. |
| Aggressive | Also hunt creatures on the dog's configured target list. |
| Attack target | Order a Protective or Aggressive dog to attack the selected target. Player targets follow server PvP settings. |
| Call off | Stop pursuit and any pending bite in any stance. The dog keeps its stance. |

## Local build

Use the .NET 10 SDK and an extracted Vintage Story 1.22.7 installation. From the repository root, run

```sh
export VINTAGE_STORY=/path/to/vintagestory
bash build.sh
```

Cake validates the JSON, publishes the assembly and writes `Releases/wolftaming_v6.0.0.zip`. Install this ZIP as a single mod. The in-game handbook has a **Wolf taming** guide.

![Wolf Taming](Thumbnail.png)
