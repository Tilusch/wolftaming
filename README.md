# Wolftaming
This mod makes the wolves in Vintage Story companions you can raise, equip, travel and fight with.

It needs no other mod. It targets Vintage Story 1.22.7.

![Thumbnail](Thumbnail.png)

## Raising a wolfdog
- Find a wild wolf pup and feed it. Pups run from people, so fence it in or catch it in a basket trap first. Right click the pup with a bone or with raw bushmeat, redmeat or poultry to put the food into its mouth. It needs about one in-game hour between meals. It also eats raw meat lying on the ground near it.
- Look at the pup to see how many portions it has eaten. After 12 portions it grows up within moments into an adult wolfdog that does not belong to anyone yet. It needs about 2 x 2 blocks of free space to do so.
- A pup that is not fed enough grows into an ordinary wild wolf 14 days after its birth. A pup released from a basket trap gets more time (the vanilla rule for hand-raised animals).
- Pups bought from traders or born to your dogs grow into adults of their own breed after 14 days, fed or not.

## Making a dog yours
- Hold a dog collar and Ctrl + right click the neck of an adult dog that nobody owns. The dog is now yours.
- You can own one dog at a time (and an elk next to it). While you own a dog, a second collar is refused and stays in your hand, even if your first dog is far away.
- Taking the collar off (Ctrl + right click on the collar with an empty hand) releases the dog.
- To change collars without releasing the dog, Ctrl + right click the worn collar with the new one in hand.
- Scarves use the same slot, but a scarf alone never makes a dog yours.

## Gear
- Once a dog wears your collar, nobody but you can change its gear or open its backpack. A dog nobody owns takes gear from anyone, like an elk nobody owns.
- Ctrl + right click the dog's back, body or head with a dog backpack, dog armor or dog helmet to put it on, and with an empty hand to take it off. Corgis wear only a collar or scarf.
- Armor and helmets reduce the damage the dog takes.
- Right click a worn backpack to open its 8 slots. The contents are saved with the dog. A backpack has to be empty before it can be taken off.

## Following and calling
- A newly collared dog follows its owner on its own and returns after a fight. It always walks and never teleports while following.
- **Stay** and **Follow** in the flute's menu switch following off and on. A dog that was told to stay does not follow and does not wander off. It still fights according to its stance and still comes when you play the flute, and it then stays wherever the fight or the call took it; there is no fixed spot it walks back to. Stay also stops a call that is under way. A dog tied up with a rope does not follow either.
- The **Dog Bone Flute** (knife + bone + rope in the crafting grid, the knife is kept) calls your dog with a plain right click. It is the vanilla bone flute pointed at dogs, so the rules are the elk's: the dog must be loaded and within 1000 blocks, it walks to you, it is moved to your side only if it is stuck or more than 200 blocks away, and the flute pauses 4 seconds between calls. A called dog walks at the elk's recall pace (`movespeed` 0.019 of the `cometoowner` task in `dog-adult.json`), which is slower than its normal following, so wait for it.
- The call itself is exactly the elk's. The vanilla recall also re-runs on its own for up to 20 seconds after each start. A dog keeps those re-runs as another try when a call did not get it to you. They are skipped where they would work against Follow / Stay and the stances: once the dog has reached you or you have chosen Follow or Stay since (a following dog then follows at its normal pace, a staying dog stays where it is), and while it is fighting, has a target or an attack order. Set `"vanillaRecallReruns": true` on the `dogcompanion` behavior in `dog-adult.json` to keep them in every case.
- The bone flute calls only your elk and the Dog Bone Flute only your dog.

## Stances and commands
All commands use the Dog Bone Flute in your hand.

| Input | What it does |
|---|---|
| Right click | Call your dog (also makes it drop its current fight) |
| Shift + right click while looking at a creature | **Attack target**, up to 24 blocks away. Needs the Protective or Aggressive stance |
| Tool mode key (F by default) | Choose the stance, **Follow** or **Stay**, **Call off**, or **Attack target** (the creature you are looking at; use this while riding, because Shift dismounts) |

| Stance | Behavior |
|---|---|
| Passive | Stops fighting at once. Never starts a fight and never fights back |
| Neutral | Fights back against an attacker that hurt it. A newly collared dog starts here |
| Protective | Also attacks whoever hurts you and whatever you hit |
| Aggressive | Also hunts drifters, shivers, bowtorns and hyenas on its own |

- The current stance is shown as an icon at the top of the screen while you hold the flute. The text shown when you look at your dog gives its stance and whether it follows or stays.
- **Call off** works in every stance. It stops the chase and cancels a bite that has not landed yet. A dog that is hurt again afterwards still defends itself, and an Aggressive dog starts hunting again after about 10 seconds; choose Passive to keep it out of a fight completely.
- A dog never attacks its owner or its owner's elk. It fights other players and their animals only on servers that allow PvP.
- Pups do not fight. An adult dog that nobody has collared defends itself when it is hurt, like a Neutral dog.
- Dogs cannot be healed with poultices, and there is no "downed" state: a dog that is killed is dead. Its owner can then collar another dog, and whatever it wore can be taken off the body by anyone.

## Good to know
- Feed adult dogs the same way as pups. Well-fed females have pups when a male of the same breed is close by.
- Throw a dog toy and your dog fetches it.
- Dogs tamed with older versions of this mod (which used PetAI) are not carried over. Take such a dog's collar off and put it back on to claim it.
- You are free to collar another dog once your dog has died or you took its collar off. If a collared dog is removed from the world in another way while it is not loaded (for example a server admin regenerating the chunks it stands in), the game still counts it as yours and there is no command to clear that.
- Gone together with PetAI: dog names, the Sit / Lie / Speak commands, obedience, pet cushions and the taming progress messages.

## Building
Set `VINTAGE_STORY` to your game folder and run `bash build.sh`. The packaged mod is written to `Releases/`.
