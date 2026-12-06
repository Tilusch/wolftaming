// Check 1: a wolf pup is raised the way vanilla raises an elk fawn. It eats food lying on the ground by itself,
// nothing is fed by hand, 12 portions make it an unclaimed wolfdog and too few a wild wolf. Dog pups mature
// into their own breed, and no dog breeds, as no elk does.
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace WolfTamingTest
{
    public partial class HarnessSystem
    {
        static float Saturation(Entity e) => e.WatchedAttributes.GetTreeAttribute("hunger")?.GetFloat("saturation") ?? 0;

        /// <summary>Stages portions an animal has already eaten (the value the vanilla eat task counts up).</summary>
        static void SetSaturation(Entity e, float portions)
        {
            ITreeAttribute tree = e.WatchedAttributes.GetTreeAttribute("hunger");
            if (tree == null) e.WatchedAttributes["hunger"] = tree = new TreeAttribute();
            tree.SetFloat("saturation", portions);
            e.WatchedAttributes.MarkPathDirty("hunger");
        }

        bool Gone(long entityId) => sapi.World.GetEntityById(entityId) == null;

        /// <summary>Stone walls around a square, three blocks high (pups step up one block). half = 0 leaves a single free block.</summary>
        List<BlockPos> BuildPen(Vec3d center, int half)
        {
            Block stone = sapi.World.GetBlock(new AssetLocation("game:rock-granite"));
            var walls = new List<BlockPos>();
            int cx = (int)center.X, cy = (int)center.Y, cz = (int)center.Z, r = half + 1;
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dz = -r; dz <= r; dz++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                    for (int h = 0; h < 3; h++)
                    {
                        var bp = new BlockPos(cx + dx, cy + h, cz + dz, 0);
                        sapi.World.BlockAccessor.SetBlock(stone.Id, bp);
                        walls.Add(bp);
                    }
                }
            }
            return walls;
        }

        void RemoveBlocks(List<BlockPos> blocks)
        {
            foreach (var bp in blocks) sapi.World.BlockAccessor.SetBlock(0, bp);
        }

        /// <summary>Items lying on the ground around a spot, counted piece by piece.</summary>
        int LooseItems(Vec3d around, double range, System.Func<string, bool> code = null)
        {
            return sapi.World.LoadedEntities.Values
                .Where(e => e is EntityItem ei && e.Alive && ei.Itemstack != null && e.Pos.DistanceTo(around) <= range && (code == null || code(ei.Itemstack.Collectible.Code.ToString())))
                .Sum(e => ((EntityItem)e).Itemstack.StackSize);
        }

        /// <summary>The bot throws whole stacks on the ground where it stands, as the drop key does.</summary>
        void DropStacks(Bot b, params int[] slots)
        {
            foreach (int slot in slots) b.Player.InventoryManager.DropItem(Hotbar(b, slot), true);
        }

        /// <summary>Vanilla wolf pups sleep from 10 to 18 and from 1 to 3 o'clock, elk fawns from 10 to 18 and from 1 to 4, and eat nothing meanwhile.</summary>
        static bool YoungAnimalsAwake(double hour) => hour >= 18.5 || hour < 0.5 || (hour >= 4.5 && hour < 9.5);

        /// <summary>Skips the break a young animal takes between two meals (1 to 4 in-game hours), ending at an hour at which pups and fawns are awake.</summary>
        float SkipMealBreak()
        {
            var cal = sapi.World.Calendar;
            float add = 4.25f;
            while (!YoungAnimalsAwake((cal.HourOfDay + add) % 24)) add += 0.25f;
            cal.Add(add);
            return add;
        }

        bool HasBehavior(string entityCode, string behaviorCode)
        {
            EntityProperties type = sapi.World.GetEntityType(new AssetLocation(entityCode));
            if (type == null) throw new Exception("no entity type " + entityCode);
            return type.Server?.BehaviorsAsJsonObj?.Any(b => b["code"].AsString() == behaviorCode) == true
                || type.Client?.BehaviorsAsJsonObj?.Any(b => b["code"].AsString() == behaviorCode) == true;
        }

        static JsonObject GrowConfig(Entity e) => e.Properties.Server.BehaviorsAsJsonObj.FirstOrDefault(b => b["code"].AsString() == "grow");

        /// <summary>Holds food out to an animal and right clicks it. Nothing may happen: neither fawns nor pups are fed by hand.</summary>
        IEnumerable<Wait> OfferByHand(Bot a, Entity animal, int foodSlot, string label)
        {
            foreach (var w in Hold(a, foodSlot)) yield return w;
            foreach (var w in StandNextTo(a, animal)) yield return w;
            int before = Hotbar(a, foodSlot).StackSize;
            float saturation = Saturation(animal);
            double reach = a.Entity.Pos.DistanceTo(animal.Pos);
            foreach (var w in Click(a, animal)) yield return w;
            yield return Wait.Ms(600);
            Check(label, reach < 3 && Hotbar(a, foodSlot).StackSize == before && Saturation(animal) == saturation && ((animal as EntityAgent)?.LeftHandItemSlot?.Empty ?? true),
                "hand " + before + " -> " + Hotbar(a, foodSlot).StackSize + ", portions " + Saturation(animal) + ", clicked from " + reach.ToString("0.0") + " blocks");
        }

        IEnumerator<Wait> Scenario_raise()
        {
            var a = Join("WttA");
            foreach (var w in JoinSurvival(a)) yield return w;
            if (!a.Playing) yield break;

            var cal = sapi.World.Calendar;
            Vec3d home = Ground(Spawnpoint.X + 6, Spawnpoint.Z + 6);
            foreach (var w in MoveTo(a, home)) yield return w;
            SkipMealBreak();      // start at an hour at which young animals are awake

            // ---------------------------------------------------------------- 0. no dog breeds, as no elk does
            string[] breeds = { "wolf", "hunting", "shepherd", "corgi", "peach" };
            string[] dogCodes = breeds.SelectMany(b => new[] { "wolftaming:dog-" + b + "-male", "wolftaming:dog-" + b + "-female", "wolftaming:dog-" + b + "-pup" }).ToArray();
            string[] elkCodes = { "game:tameddeer-elk-male-adult", "game:tameddeer-elk-female-adult", "game:semitameddeer-elk-male-adult", "game:semitameddeer-elk-female-adult" };
            Check("control: a wild adult wolf has the vanilla breeding behavior (multiply)", HasBehavior("game:wolf-eurasian-adult-female", "multiply"));
            Check("no elk has the breeding behavior", !elkCodes.Any(c => HasBehavior(c, "multiply")));
            Check("no dog of any breed has the breeding behavior", !dogCodes.Any(c => HasBehavior(c, "multiply")), string.Join(",", dogCodes.Where(c => HasBehavior(c, "multiply"))));
            Check("no dog is fed by hand (no hand-feed behavior on any breed)", !dogCodes.Any(c => HasBehavior(c, "doghandfeed")));

            // ---------------------------------------------------------------- 1. pens: a wolf pup and an elk fawn are raised side by side
            // Pups run from players within 8 blocks, fawns from players and wolves within 20, so every pen is far from the others
            // and from the spot where the bot waits.
            Vec3d penFed = Ground(home.X + 16, home.Z), penPit = Ground(home.X - 16, home.Z), penPartial = Ground(home.X, home.Z + 16), penFawn = Ground(home.X, home.Z - 30);
            BuildPen(penFed, 3);
            var pitWalls = BuildPen(penPit, 0);
            BuildPen(penPartial, 3);
            BuildPen(penFawn, 3);

            Entity pup = Spawn("game:wolf-eurasian-baby-male", new Vec3d(penFed.X - 1.5, penFed.Y, penFed.Z - 1.5), "fedpup");
            Entity pitPup = Spawn("game:wolf-eurasian-baby-female", new Vec3d((int)penPit.X + 0.5, penPit.Y, (int)penPit.Z + 0.5), "pitpup");
            Entity partial = Spawn("game:wolf-eurasian-baby-female", new Vec3d(penPartial.X - 1.5, penPartial.Y, penPartial.Z - 1.5), "partialpup");
            Entity fawn = Spawn("game:deer-elk-baby-male", new Vec3d(penFawn.X - 1.5, penFawn.Y, penFawn.Z - 1.5), "fawn");
            long pupId = pup.EntityId, pitPupId = pitPup.EntityId, partialId = partial.EntityId, fawnId = fawn.EntityId;
            double hoursAtSpawn = cal.TotalHours;
            yield return Wait.Ms(1500);

            // the threat sensor is on every creature: it tells dogs who hurt whom
            string[] modParts = pup.SidedProperties.Behaviors.Where(b => b.GetType().Namespace?.StartsWith("WolfTaming") == true).Select(b => b.PropertyName()).ToArray();
            Check("wild pup has no mouth inventory and no hand-feed behavior; the mod adds only the threat sensor every creature gets",
                pup.GetBehavior<EntityBehaviorMouthInventory>() == null && modParts.SequenceEqual(new[] { "wolftamingthreatsensor" }), string.Join(",", modParts));
            JsonObject growCfg = GrowConfig(pup), fawnGrow = GrowConfig(fawn);
            Note("wildPupGrowConfig", growCfg?.ToString());
            Note("fawnGrowConfig", fawnGrow?.ToString());
            Check("wild pup grow config: fed adult is the wolfdog of the same gender",
                growCfg != null && growCfg["fedAdultEntityCodes"].AsArray<string>()?.SequenceEqual(new[] { "wolftaming:dog-wolf-male" }) == true,
                growCfg?["fedAdultEntityCodes"].ToString());
            int portions = growCfg?["orPortionsEatenForGrowing"].AsInt(-1) ?? -1;
            Check("a wolf pup needs as many portions as an elk fawn (12)", portions == 12 && fawnGrow?["orPortionsEatenForGrowing"].AsInt(-1) == 12,
                "pup " + portions + ", fawn " + fawnGrow?["orPortionsEatenForGrowing"].AsInt(-1));
            JsonObject pupEat = TaskConfig(pup, "seekfoodandeat"), fawnEat = TaskConfig(fawn, "seekfoodandeat");
            Check("pup and fawn eat with the same vanilla task and the same break between meals (1 to 4 hours)",
                pupEat != null && fawnEat != null && pupEat["mincooldownHours"].AsFloat() == 1 && pupEat["maxcooldownHours"].AsFloat() == 4
                && fawnEat["mincooldownHours"].AsFloat() == 1 && fawnEat["maxcooldownHours"].AsFloat() == 4);

            // the fawn: 11 portions are staged, the 12th is a carrot dropped into its pen
            SetSaturation(fawn, 11);
            int carrot = Give(a, "game:vegetable-carrot", 2);
            foreach (var w in MoveTo(a, penFawn)) yield return w;
            foreach (var w in OfferByHand(a, fawn, carrot, "vanilla: a carrot held out to an elk fawn is not taken")) yield return w;
            Hotbar(a, carrot).TakeOut(1); Hotbar(a, carrot).MarkDirty();
            foreach (var w in MoveTo(a, penFawn)) yield return w;
            DropStacks(a, carrot);
            foreach (var w in MoveTo(a, penPartial)) yield return w;
            yield return Wait.Ms(300);
            Check("the dropped carrot lies in the fawn's pen", LooseItems(penFawn, 6) == 1, LooseItems(penFawn, 6).ToString());

            // the under-fed pup gets three pieces of meat and no more
            int few = Give(a, "game:redmeat-raw", 3);
            DropStacks(a, few);
            foreach (var w in MoveTo(a, penFed)) yield return w;
            yield return Wait.Ms(300);
            Check("three pieces of meat lie in the under-fed pup's pen", LooseItems(penPartial, 6) == 3, LooseItems(penPartial, 6).ToString());

            // the pup that will be fully fed: nothing is taken from the hand, and it still runs from people
            yield return Wait.For("vanilla: a wild pup runs from a player who comes close", () => TaskActive(pup, "AiTaskFleeEntity"), 8000);
            int stick = Give(a, "game:stick", 1);
            int redmeat = Give(a, "game:redmeat-raw", 3);
            foreach (var w in OfferByHand(a, pup, stick, "a stick held out to a wild pup is not taken")) yield return w;
            foreach (var w in OfferByHand(a, pup, redmeat, "raw meat held out to a wild pup is not taken either (no hand feeding, as with a fawn)")) yield return w;
            foreach (var w in MoveTo(a, penFed)) yield return w;
            int bushmeat = Give(a, "game:bushmeat-raw", 3);
            DropStacks(a, redmeat, bushmeat, stick);
            Hotbar(a, carrot).Itemstack = null; Hotbar(a, carrot).MarkDirty();

            // the pit pup: 11 portions are staged, the 12th is a piece of meat placed in its single free block
            SetSaturation(pitPup, 11);
            sapi.World.SpawnItemEntity(new ItemStack(sapi.World.GetItem(new AssetLocation("game:redmeat-raw")), 1), new Vec3d((int)penPit.X + 0.5, penPit.Y + 0.3, (int)penPit.Z + 0.5));

            foreach (var w in MoveTo(a, home)) yield return w;
            yield return Wait.Ms(300);
            Check("six pieces of meat and a stick lie in the pup's pen, dropped by the player", LooseItems(penFed, 6) == 7, LooseItems(penFed, 6).ToString());
            Check("the player waits more than 8 blocks from every pup and more than 20 from the fawn",
                a.Entity.Pos.DistanceTo(pup.Pos) > 8 && a.Entity.Pos.DistanceTo(partial.Pos) > 8 && a.Entity.Pos.DistanceTo(pitPup.Pos) > 8 && a.Entity.Pos.DistanceTo(fawn.Pos) > 20);

            // ---------------------------------------------------------------- 2. the animals eat on their own
            // The vanilla task looks for food at most every 15 seconds and then rests 1 to 4 in-game hours, so the calendar is moved on after every meal.
            long feedingStarted = sapi.World.ElapsedMilliseconds;
            float eatenSeen = 0, hoursSkipped = 0;
            int breaks = 0;
            bool secondHelping = false, shortChecked = false;
            var mealLog = new List<string>();
            System.Func<float> eaten = () => Saturation(pup) + Saturation(pitPup) + Saturation(partial) + Saturation(fawn);
            System.Func<bool> allFed = () => Saturation(pup) >= portions && Saturation(pitPup) >= portions && Saturation(partial) >= 3 && Saturation(fawn) >= 12;
            eatenSeen = eaten();
            while (!allFed() && sapi.World.ElapsedMilliseconds - feedingStarted < 540000)
            {
                yield return Wait.Until_(() => eaten() > eatenSeen || allFed(), 5000);
                if (eaten() <= eatenSeen) continue;
                eatenSeen = eaten();
                mealLog.Add(((sapi.World.ElapsedMilliseconds - feedingStarted) / 1000) + "s: pup " + Saturation(pup) + ", pit " + Saturation(pitPup) + ", under-fed " + Saturation(partial) + ", fawn " + Saturation(fawn));

                if (!shortChecked && Saturation(pup) == portions - 1)
                {
                    shortChecked = true;
                    yield return Wait.Ms(4500);      // the grow behavior looks every 3 seconds
                    Check("pup is still a pup one portion short", !Gone(pupId) && Saturation(pup) == portions - 1, Saturation(pup).ToString());
                }
                if (!secondHelping && Saturation(pup) >= 6)
                {
                    // dropped items disappear after 10 minutes, so the food comes in two helpings, as a player would bring it
                    secondHelping = true;
                    Check("the first helping is eaten up, the stick is left", LooseItems(penFed, 6, c => c != "game:stick") == 0 && LooseItems(penFed, 6, c => c == "game:stick") == 1,
                        LooseItems(penFed, 6).ToString());
                    foreach (var w in MoveTo(a, penFed)) yield return w;
                    int poultry = Give(a, "game:poultry-raw", 3), fish = Give(a, "game:fish-raw", 2), egg = Give(a, "game:egg-chicken-raw", 1), bone = Give(a, "game:bone", 1);
                    DropStacks(a, poultry, fish, egg, bone);
                    foreach (var w in MoveTo(a, home)) yield return w;
                    yield return Wait.Ms(300);
                    Check("the second helping lies in the pen: poultry, fish, an egg, and a bone", LooseItems(penFed, 6, c => c != "game:stick") == 7, LooseItems(penFed, 6).ToString());
                }

                hoursSkipped += SkipMealBreak();
                breaks++;
            }
            Note("meals", mealLog);
            Note("feeding", new { realSeconds = (sapi.World.ElapsedMilliseconds - feedingStarted) / 1000, mealBreaksSkipped = breaks, hoursSkipped });

            // ---------------------------------------------------------------- 3. outcomes
            Check("the pup ate 12 portions from the ground by itself: raw red meat, bushmeat, poultry, fish and an egg", Saturation(pup) >= portions, Saturation(pup).ToString());
            yield return Wait.For("fed pup was replaced (vanilla grow, fed path)", () => Gone(pupId), 45000);
            double hoursTaken = cal.TotalHours - hoursAtSpawn;
            Check("fed growth happened before the 336 h timer", hoursTaken < 336, hoursTaken.ToString("0.0") + " h");
            Entity fedDog = sapi.World.GetEntitiesAround(penFed, 12, 6, e => e.Code.Domain == "wolftaming" && e.Code.Path.StartsWith("dog-wolf-") && !e.Code.Path.EndsWith("pup")).FirstOrDefault();
            Check("fed male pup became wolftaming:dog-wolf-male", Code(fedDog) == "wolftaming:dog-wolf-male", Code(fedDog));
            Check("bones and sticks are not food: both are still lying in the pen, all food is gone",
                LooseItems(penFed, 8, c => c == "game:bone") == 1 && LooseItems(penFed, 8, c => c == "game:stick") == 1 && LooseItems(penFed, 8) == 2, LooseItems(penFed, 8).ToString());
            if (fedDog != null)
            {
                Check("the new wolfdog is unclaimed", OwnerUid(fedDog) == null && Record(a, DogGroup) == null);
                Check("the new wolfdog can be claimed (has the dog ownership group)", fedDog.GetBehavior<EntityBehaviorOwnable>()?.Group == DogGroup, fedDog.GetBehavior<EntityBehaviorOwnable>()?.Group);
                Check("the new wolfdog was fed to adulthood (vanilla marker)", fedDog.Attributes.GetBool("wasFedToAdulthood"));
                Check("an adult dog has no breeding behavior and no breeding state", fedDog.GetBehavior<EntityBehaviorMultiplyBase>() == null && fedDog.WatchedAttributes.GetTreeAttribute("multiply") == null);
                Note("fedDog", new { code = Code(fedDog), generation = fedDog.WatchedAttributes.GetInt("generation"), hoursTaken });
                int meat = Give(a, "game:redmeat-raw", 2);
                foreach (var w in OfferByHand(a, fedDog, meat, "raw meat held out to an adult dog is not taken")) yield return w;
                Hotbar(a, meat).Itemstack = null; Hotbar(a, meat).MarkDirty();
                foreach (var w in MoveTo(a, home)) yield return w;
                fedDog.Die(EnumDespawnReason.Removed);
            }
            Check("no wild adult wolf appeared from the fed pup", sapi.World.GetEntitiesAround(home, 40, 10, e => e.Code.Path.StartsWith("wolf-eurasian-adult")).Length == 0);

            // the elk fawn next to it went the same way
            Check("vanilla: the fawn ate the carrot from the ground", Saturation(fawn) >= 12 && LooseItems(penFawn, 8) == 0, Saturation(fawn) + " portions, " + LooseItems(penFawn, 8) + " items left");
            yield return Wait.For("vanilla: the fed fawn was replaced", () => Gone(fawnId), 45000);
            Entity elk = sapi.World.GetEntitiesAround(penFawn, 12, 6, e => e.Code.Path.StartsWith("semitameddeer-elk-")).FirstOrDefault();
            Check("vanilla: the fed fawn became a semi-tamed elk, as the fed pup became a wolfdog", Code(elk) == "game:semitameddeer-elk-male-adult", Code(elk));
            elk?.Die(EnumDespawnReason.Removed);

            // a fully fed pup without room waits
            yield return Wait.Ms(4500);
            Check("a fully fed pup that has no room for an adult stays a pup for now", !Gone(pitPupId) && Saturation(pitPup) >= portions, Saturation(pitPup).ToString());
            RemoveBlocks(pitWalls);
            yield return Wait.For("once it has room the fully fed pup grows up", () => Gone(pitPupId), 15000);
            var pitDog = sapi.World.GetEntitiesAround(penPit, 12, 6, e => e.Code.ToString() == "wolftaming:dog-wolf-female").FirstOrDefault();
            Check("a fed female pup becomes wolftaming:dog-wolf-female", pitDog != null);
            pitDog?.Die(EnumDespawnReason.Removed);

            Check("under-fed pup ate its 3 pieces and is still a pup", !Gone(partialId) && Saturation(partial) == 3 && LooseItems(penPartial, 8) == 0, Saturation(partial).ToString());

            // ---------------------------------------------------------------- 4. unfed and under-fed wild pups grow into wild wolves;
            //                                                                     dog pups grow into adults of their own breed
            Entity unfed = Spawn("game:wolf-eurasian-baby-male", Ground(home.X - 18, home.Z + 14), "unfedpup");
            var dogPups = new Dictionary<string, Entity>();
            for (int i = 0; i < breeds.Length; i++)
            {
                dogPups[breeds[i]] = Spawn("wolftaming:dog-" + breeds[i] + "-pup", Ground(home.X + 14 + i * 3, home.Z + 30), "pup-" + breeds[i]);
            }
            yield return Wait.Ms(1500);

            Check("dog pups have no ownership, gear or combat parts",
                dogPups.Values.All(p => p.GetBehavior<EntityBehaviorOwnable>() == null && p.GetBehavior<EntityBehaviorAttachable>() == null
                    && !(Tasks(p)?.AllTasks.Any(t => t.GetType().Name.StartsWith("AiTaskDog") || t is AiTaskMeleeAttack || t is AiTaskSeekEntity) ?? false)));
            Note("dogPupGrowConfig", GrowConfig(dogPups["corgi"])?.ToString());
            int pupMeat = Give(a, "game:redmeat-raw", 2);
            foreach (var w in OfferByHand(a, dogPups["shepherd"], pupMeat, "raw meat held out to a dog pup is not taken")) yield return w;
            foreach (var w in MoveTo(a, home)) yield return w;

            // get the bot out of the way of the wild wolves that are about to grow up
            Console("/gamemode " + a.Name + " creative");
            yield return Wait.Ms(300);

            long unfedId = unfed.EntityId;
            var pupIds = dogPups.ToDictionary(k => k.Key, k => k.Value.EntityId);
            cal.Add(340f);
            // Vanilla looks every 3 seconds whether a young animal is due, and puts growing up off for as long
            // as the adult's box would touch a block where the young one stands. A pup lying against its pen
            // wall can therefore take longer. So watch whether the penned pup has room; if it is late, it
            // must be for that reason, and it is then put in the middle of its pen.
            System.Func<bool> allGrown = () => Gone(partialId) && Gone(unfedId) && pupIds.Values.All(Gone);
            EntityProperties wildAdult = sapi.World.GetEntityType(new AssetLocation("game:wolf-eurasian-adult-female"));
            long roomSinceMs = -1, longestRoomMs = 0;
            long roomListener = sapi.Event.RegisterGameTickListener(dt =>
            {
                if (Gone(partialId)) return;
                if (sapi.World.CollisionTester.IsColliding(sapi.World.BlockAccessor, wildAdult.SpawnCollisionBox, partial.Pos.XYZ, false)) { roomSinceMs = -1; return; }
                long nowMs = sapi.World.ElapsedMilliseconds;
                if (roomSinceMs < 0) roomSinceMs = nowMs;
                longestRoomMs = Math.Max(longestRoomMs, nowMs - roomSinceMs);
            }, 100);
            yield return Wait.Until_(allGrown, 20000);
            if (!Gone(partialId))
            {
                Check("the under-fed pup is late to grow up only because the adult has no room where it stands (vanilla rule)", longestRoomMs < 4000,
                    "at " + P(partial.Pos) + ", longest time with room " + longestRoomMs + " ms");
                partial.TeleportTo(new Vec3d((int)penPartial.X + 0.5, penPartial.Y, (int)penPartial.Z + 0.5));
            }
            yield return Wait.For("all pups grew up after 340 h", allGrown, 40000);
            sapi.Event.UnregisterGameTickListener(roomListener);

            var around = sapi.World.GetEntitiesAround(home, 80, 20, e => !(e is EntityPlayer) && e is EntityAgent);
            Note("entitiesAfterGrowth", around.Select(e => Code(e) + "@" + P(e.Pos)).ToArray());

            var wildAdults = around.Where(e => e.Code.Path.StartsWith("wolf-eurasian-adult")).ToArray();
            Check("under-fed female pup became a wild wolf (female)", wildAdults.Any(e => e.Code.Path == "wolf-eurasian-adult-female"));
            Check("unfed male pup became a wild wolf (male)", wildAdults.Any(e => e.Code.Path == "wolf-eurasian-adult-male"));
            Check("exactly two wild adults, and no wolfdog came from unfed pups", wildAdults.Length == 2, wildAdults.Length.ToString());
            foreach (var w in wildAdults) w.Die(EnumDespawnReason.Removed);

            foreach (string breed in breeds)
            {
                // the wolfdogs raised from wild pups were removed above, so each breed has exactly the adult from its own pup
                var adults = around.Where(e => e.Alive && e.Code.Domain == "wolftaming" && (e.Code.Path == "dog-" + breed + "-male" || e.Code.Path == "dog-" + breed + "-female")).ToArray();
                Check("dog pup of breed '" + breed + "' matured into one adult of the same breed", adults.Length == 1, string.Join(",", adults.Select(Code)));
                Check("grown '" + breed + "' dog is unclaimed", adults.All(d => OwnerUid(d) == null));
            }
            Check("no pup is left", !around.Any(e => e.Alive && e.Code.Path.EndsWith("-pup") && sapi.World.GetEntityById(e.EntityId) != null && e.Code.Domain == "wolftaming"));

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
