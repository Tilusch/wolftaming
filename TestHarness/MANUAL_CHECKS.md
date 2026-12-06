# Checks that need a real game client

The headless scenarios in this folder cover the server side. Nothing below has been run, because no
game client was available where the mod was developed. Each step says what to do and what to expect.

Use Vintage Story 1.22.7, a new creative-enabled world, only Wolf Taming installed (no PetAI).
Give yourself items with `/giveitem <code>`.

## 1. The mod loads and looks right
1. Start the world. Expect no error dialog and no red lines about `wolftaming` in `client-main.log`.
2. Creative inventory, search "dog". Expect the Dog bone flute next to the collars, scarves, armor,
   helmets, backpack and toy, each with a name and a model. The Dog bone flute looks like the vanilla
   bone flute.
3. Handbook (H): search "Dog bone flute". Expect a page with a "Created by" recipe (knife, bone, rope)
   and a "Commanding your dog" section. Its link opens the "Taming guide: wolves and dogs" page, and
   the link to the flute in that guide opens the flute page.
4. Survival mode: put a knife, a bone and a rope in the crafting grid. Expect one Dog bone flute and the
   knife to stay. Knife + bone alone must still give the vanilla Bone flute.

## 2. Raising
1. Fence in a few blocks under the open sky and `/entity spawn wolf-eurasian-baby-male 1` inside. In survival mode, expect the
   pup to run from you while you are within about 8 blocks.
2. Hand feeding no longer exists. To confirm: hold raw meat, look at the pup and right click. Nothing may
   happen: no "Feed" hint, and the meat stays in your hand.
3. Drop a few pieces of raw meat into the pen (Q) and walk more than 8 blocks away. Expect the pup to walk
   to the meat within a minute or so, to hear it eat, and one piece to disappear. A bone dropped next to
   the meat must stay. (Between 10 and 18 o'clock and between 1 and 3 o'clock pups mostly sleep.)
4. The pup rests 1 to 4 in-game hours after each meal (`/time add 5 hours`), and dropped items vanish after
   10 minutes, so bring fresh meat. After 12 pieces expect the pup to turn into a wolfdog whose info text
   says "Unclaimed. A collar makes it yours."
5. The same for an adult dog: right click it with raw meat in hand. Nothing may happen. Dogs are not fed by
   hand and do not breed, exactly like elks.

## 3. Collar and gear
1. Hold a dog collar, Ctrl + right click the wolfdog's neck. Expect the collar on the dog, the chat line
   "This dog is now yours. It starts out neutral.", info text "Owned by <you>" and "Stance: Neutral",
   and a marker for the dog on the world map.
2. Put a second collar on another adult dog. Expect that dog to become yours (as a second medallion does with an
   elk), and the first dog to keep its collar but show no owner any more.
3. Put on armor, helmet and backpack (Ctrl + right click on body, head, back). Expect each to be drawn
   on the dog. Right click the backpack: expect a dialog with 8 slots.
4. With a second player: they must get "This is not your dog." for every gear slot and for the backpack.
5. Point at the dog's neck, back, body and head. Expect the info text to name the spot ("Collar spot",
   "Backpack spot", "Armor spot", "Helmet spot") and never a line starting with `creature-wolftaming:`.
6. Put a few items into the backpack, kill the dog (`/entity cmd l[] kill` while looking at it, or by hand) and
   cut the body up with a knife. Right click the body: expect the carcass window. Right click the backpack: expect
   the backpack window, with the carcass window still open. Click items in both windows: each click must act in
   the window you clicked, and nothing may disconnect you. Empty the backpack, then Ctrl + right click it with an
   empty hand: expect it in your hand.

## 4. Flute
1. Hold the Dog bone flute. Expect hints for right click (call), Shift + right click (attack target) and
   F (stance / commands), and a letter icon for the current stance at the top of the screen
   (Pa, Ne, Pr, Ag).
2. Press F. Expect eight entries: Passive, Neutral, Protective, Aggressive and, on a second row, Follow,
   Stay, Call off and Attack target.
   Pick Protective: expect "Your dog is now Protective." and the icon and the dog's info text to change.
3. Walk 30 blocks away, right click. Expect the elk-call sound, the flute animation and the dog coming
   to you. A second click within 4 seconds does nothing.
4. Own an elk as well (medallion). The bone flute must call only the elk, the Dog bone flute only the dog.
5. Protective stance: Shift + right click while looking at a straw dummy 10 blocks away. Expect
   "Your dog goes after: Straw dummy" and the dog attacking it with its bite animations. F, Call off:
   the dog stops and returns to you.
6. Ride your elk, look at the straw dummy, press F and choose Attack target. Expect the same attack without
   being dismounted.
7. F, Stay, then walk away. Expect the dog to stay where it is, its info text to say "Told to stay", and the
   flute to still call it. F, Follow: it comes along again.
8. Tie the dog to a fence with a rope and walk away. Expect it to stay.

## 5. Aggressive stance
The headless tests cover which creatures are hunted, the leash and giving up. These steps are for what they
cannot show: real animals that run and fight back, water, and the rope.
1. Set the dog to Aggressive near wild animals (hares, deer, a boar). Expect it to attack them on its own,
   one after the other, and to come back to you when none is left within about 40 blocks of you. An animal
   that has bitten the dog is an attacker: the dog may follow that one farther, for up to 30 seconds after
   its last bite.
2. Walk on while it chases a hare or a deer it cannot catch. Expect it to give up within about 20 seconds and
   follow you again, not to vanish after the animal.
3. Stand next to a pond or the sea with fish in it. Expect the dog to ignore the fish.
4. Put a wild-caught animal in a fenced pen and stand nearby. Expect the dog to try for a moment at most and
   then leave it alone for two minutes, and to attack other animals in the meantime.
5. Bring it near a wolf pup, an elk calf, another dog without a collar, a trader and your own bred farm
   animals (their info text shows "Generation 1" or higher). Expect it to attack none of them.
6. F, Stay, then walk 60 blocks away and let an animal wander near the dog. Expect an attack only when the
   animal is within about 20 blocks of the spot where the dog was told to stay.
7. Tie the Aggressive dog to a fence with a rope while animals are near. Expect it not to hunt. Hit the dog
   yourself with another character or let a wolf attack it: it still defends itself.
8. Meet a bear with an Aggressive dog. Expect the dog to attack it. It will usually die; that is the rule
   "attacks everything" and "a dog that is killed is dead" together.

## 6. Things to watch for
- Dogs show their breed name (names from older worlds are no longer displayed).
- A poultice used on a hurt dog (Ctrl + right click) must not heal it. A dog brought to 0 health dies at once.
- Attack animations, the run and trot animations while following, and the recall trot look right for every
  breed (wolf, hunting, shepherd, corgi, peach).
