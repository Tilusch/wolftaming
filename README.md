# Wolftaming
This mod makes the wolves in Vintage Story companions you can raise, equip, travel and fight with.

It needs no other mod. It targets Vintage Story 1.22.7.

![Thumbnail](Thumbnail.png)

## Raising a wolfdog
- A wolf pup is raised the way an elk fawn is: it is not fed by hand, it eats what lies on the ground. Find a wild wolf pup. Pups run from people who come closer than about 8 blocks, so fence it in or catch it in a basket trap first.
- Drop meat, fish fillets or eggs into its pen and walk at least 10 blocks away. The pup walks over and eats one piece. It rests one to four in-game hours after each meal, and it sleeps through most of the day (10 to 18 o'clock).
- Items on the ground vanish after 10 minutes, so drop a piece or two at a time and not a whole stack. Troughs do not take meat. Nothing shows how many portions a pup has eaten; that is the same for a fawn.
- Keep the pen lit or open to the sky. A wild pup left in the dark with nobody within 8 blocks disappears after about five minutes. This is a vanilla rule for wild young animals; the pup's info text then says "Deprived of light, might die soon".
- After 12 portions it grows up within moments into an adult wolfdog that does not belong to anyone yet. It needs about 2 x 2 blocks of free space to do so.
- A pup that is not fed enough grows into an ordinary wild wolf 14 days after its birth. A pup released from a basket trap gets more time (the vanilla rule for hand-raised animals).
- Pups bought from traders grow into adults of their own breed after 14 days, fed or not.

## Making a dog yours
- Hold a dog collar and Ctrl + right click the neck of an adult dog that nobody owns. The dog is now yours.
- You own one dog at a time (and an elk next to it). As with an elk and its medallion, the newest collar counts: if you collar another dog, that one becomes yours and your earlier dog no longer belongs to anyone. It keeps its collar and gear, and anyone can take them.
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
| Aggressive | Also attacks every creature it notices, on its own: wild animals and monsters alike (details below) |

- The current stance is shown as an icon at the top of the screen while you hold the flute. The text shown when you look at your dog gives its stance and whether it follows or stays.
- **Call off** works in every stance. It stops the chase and cancels a bite that has not landed yet. A dog that is hurt again afterwards still defends itself. An Aggressive dog starts hunting again after about 10 seconds, but it leaves the animal you called it off from alone for two minutes. Choose Passive to keep it out of a fight completely.
- A dog never attacks its owner or its owner's elk. It fights other players and their animals only on servers that allow PvP, and even there never on its own: only when they hurt it or you, when you hit them yourself, or on your order.

### What an Aggressive dog hunts
Every creature it notices within 30 blocks: boars, wolves, bears, deer, hares, foxes, chickens, drifters, shivers, bowtorns, locusts and so on. It picks a fight with a bear as readily as with a hare, and a dog that is killed is dead, so think about where you use this stance.

It does **not** go for these on its own:
- players, and anything that belongs to a player (collared dogs, elks with a medallion, hacked locusts, mechanical helpers)
- traders and villagers
- other dogs and pups of this mod, and tame elks, with or without an owner
- wolf pups and elk calves, so it cannot kill the ones you are raising
- farm animals that were born in captivity. An animal you caught in the wild always counts as wild; only its young, born in your pen, are spared. Keep an Aggressive dog away from wild-caught animals
- straw dummies, worms and grubs, fish and whatever else swims or flies
- the small bells and the eidolon of the story locations

You can still send it at any of these with **Attack target**, except traders, villagers and your own animals (and other players and what is theirs only where PvP is allowed). The dog also still defends itself and you against whatever attacks.

An Aggressive dog stays near you:
- While it follows, it only hunts what is within 40 blocks of you. A chase ends when the animal gets farther away than that.
- If you told it to **Stay**, it only hunts what comes within 20 blocks of that spot. After a kill it stays where it is; it does not walk back to the spot. If defending you, an order or a flute call takes it far from the spot, the place where it ends up is its spot from then on.
- It gives up on an animal it finds no way to (in a pen, across a gap) or cannot get a bite on within 20 seconds, and leaves that animal alone for two minutes.
- Whoever attacks you or the dog comes first: it drops a hunt for that at once.
- A dog on a rope does not hunt.
- While you are away (offline, dead or in another dimension), a following dog hunts within 20 blocks of the place where you left it.

These limits are for hunting only. An animal that has hurt the dog or you is an attacker, not prey: the dog fights it for up to 30 seconds after its last hit and follows it beyond the 40 or 20 blocks to do so.

The lists, ranges and times can be changed in `assets/wolftaming/entities/land/dog-adult.json`, in the `dogcompanion` block of the server behaviors: `huntEntityCodes` (what is hunted, `"*"` means everything), `neverHuntEntityCodes` (what is spared), `huntBredAnimals` (set to `true` to hunt farm animals born in captivity as well), `huntLeashRange`, `huntStayRange`, `huntPatienceSeconds`, `huntGiveUpSeconds` and `huntPauseSeconds` (the pause after Call off or a flute call). The 30 blocks are `seekingRange` of the `dogseekentity` task in the same file. Players, animals that belong or can belong to a player, traders, villagers and whatever swims or flies are never hunted on the dog's own initiative, whatever the lists say.

- Pups do not fight. An adult dog that nobody has collared defends itself when it is hurt, like a Neutral dog.
- Dogs cannot be healed with poultices, and there is no "downed" state: a dog that is killed is dead. Its owner can then collar another dog, and whatever it wore can be taken off the body by anyone.

## Good to know
- Like elks, dogs do not breed. Other breeds than the wolfdog come from traders, who sell wolfdog, hunting dog, shepherd and corgi pups.
- Throw a dog toy and your dog fetches it.
- Dogs tamed with older versions of this mod (which used PetAI) are not carried over. Take such a dog's collar off and put it back on to claim it.
- Gone together with PetAI: dog names, the Sit / Lie / Speak commands, obedience, pet cushions and the taming progress messages.

## Building
Set `VINTAGE_STORY` to your game folder and run `bash build.sh`. The packaged mod is written to `Releases/`.
