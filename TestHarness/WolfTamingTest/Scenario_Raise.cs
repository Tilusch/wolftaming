// Check 1: fed and unfed wild pups produce the intended outcomes; dog pups mature into their own breed.
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace WolfTamingTest
{
    public partial class HarnessSystem
    {
        static float Saturation(Entity e) => e.WatchedAttributes.GetTreeAttribute("hunger")?.GetFloat("saturation") ?? 0;
        static ItemSlot Mouth(Entity e) => (e as EntityAgent)?.LeftHandItemSlot;

        /// <summary>Right clicks the animal with the held food and waits until the vanilla eat task has swallowed it.</summary>
        IEnumerable<Wait> FeedOnce(Bot a, Entity animal, int foodSlot, float expectSaturation, string label)
        {
            foreach (var w in Hold(a, foodSlot)) yield return w;
            foreach (var w in StandNextTo(a, animal)) yield return w;
            int before = Hotbar(a, foodSlot).StackSize;
            foreach (var w in Click(a, animal)) yield return w;
            yield return Wait.Until_(() => Mouth(animal) != null && (!Mouth(animal).Empty || Saturation(animal) >= expectSaturation), 3000);
            if (label != null)
            {
                Check(label + ": one item left the hand", Hotbar(a, foodSlot).StackSize == before - 1, before + " -> " + Hotbar(a, foodSlot).StackSize);
            }
            yield return Wait.Until_(() => !animal.Alive || Saturation(animal) >= expectSaturation, 25000);
        }

        /// <summary>Breeding still works without PetAI: hand-fed adults have a pup, which matures into the same breed.</summary>
        IEnumerator<Wait> Scenario_breed()
        {
            var a = Join("WttA");
            foreach (var w in JoinSurvival(a)) yield return w;
            if (!a.Playing) yield break;
            var cal = sapi.World.Calendar;
            Vec3d home = Ground(Spawnpoint.X + 6, Spawnpoint.Z + 6);
            foreach (var w in MoveTo(a, home)) yield return w;

            Vec3d pen = Ground(home.X + 3, home.Z);
            Entity female = Spawn("wolftaming:dog-shepherd-female", pen, "mother");
            Entity male = Spawn("wolftaming:dog-shepherd-male", Ground(pen.X + 1.5, pen.Z), "father");
            yield return Wait.Ms(1500);
            cal.Add(12 * 24f);            // past the initial breeding cooldown (4 to 11 days)
            yield return Wait.Ms(500);

            int meat = Give(a, "game:redmeat-raw", 40);
            var multiply = female.WatchedAttributes.GetTreeAttribute("multiply");
            for (int n = 1; n <= 10 && female.WatchedAttributes.GetTreeAttribute("multiply")?.GetBool("isPregnant") != true; n++)
            {
                foreach (var w in FeedOnce(a, female, meat, n, n == 1 ? "feeding an adult dog" : null)) yield return w;
                cal.Add(0.5f);
                male.TeleportToDouble(female.Pos.X + 1.2, female.Pos.Y, female.Pos.Z);
                yield return Wait.Ms(200);
            }
            Check("adult female ate 10 hand-fed portions", Saturation(female) >= 10 || female.WatchedAttributes.GetTreeAttribute("multiply")?.GetBool("isPregnant") == true, Saturation(female).ToString());
            long keepClose = sapi.Event.RegisterGameTickListener(dt => { if (male.Alive && male.Pos.DistanceTo(female.Pos) > 3) male.TeleportToDouble(female.Pos.X + 1.2, female.Pos.Y, female.Pos.Z); }, 500);
            // Vanilla rolls a 6% chance every 3 seconds and sometimes burns a portion without success, so keep her fed.
            System.Func<bool> pregnant = () => female.WatchedAttributes.GetTreeAttribute("multiply")?.GetBool("isPregnant") == true;
            for (int round = 0; round < 100 && !pregnant(); round++)
            {
                if (Saturation(female) < 10 && Mouth(female).Empty && !Hotbar(a, meat).Empty)
                {
                    foreach (var w in FeedOnce(a, female, meat, Saturation(female) + 1, null)) yield return w;
                    cal.Add(0.5f);
                }
                yield return Wait.Ms(3000);
            }
            Check("well-fed female with a male of her breed nearby becomes pregnant", pregnant(), "saturation " + Saturation(female));
            cal.Add(20 * 24f + 2);
            Entity pup = null;
            yield return Wait.For("after the pregnancy a pup of the same breed is born", () =>
                (pup = sapi.World.GetEntitiesAround(female.Pos.XYZ, 12, 6, e => e.Code.ToString() == "wolftaming:dog-shepherd-pup").FirstOrDefault()) != null, 15000);
            sapi.Event.UnregisterGameTickListener(keepClose);
            if (pup == null) yield break;
            int generation = pup.WatchedAttributes.GetInt("generation");
            Note("bornPup", new { code = Code(pup), generation, motherGeneration = female.WatchedAttributes.GetInt("generation") });
            Check("the born pup is one generation after its mother", generation == female.WatchedAttributes.GetInt("generation") + 1, generation.ToString());

            long pupId = pup.EntityId;
            cal.Add(340f);
            yield return Wait.For("the born pup grows up", () => sapi.World.GetEntityById(pupId) == null, 15000);
            var grown = sapi.World.GetEntitiesAround(female.Pos.XYZ, 40, 10, e => e.Code.Path.StartsWith("dog-shepherd-") && !e.Code.Path.EndsWith("pup") && e.WatchedAttributes.GetInt("generation") == generation).FirstOrDefault();
            Check("the bred pup matured into an adult of its parents' breed, unclaimed", grown != null && OwnerUid(grown) == null, Code(grown));

            foreach (var w in LeaveAll()) yield return w;
        }

        IEnumerator<Wait> Scenario_raise()
        {
            var a = Join("WttA");
            foreach (var w in JoinSurvival(a)) yield return w;
            if (!a.Playing) yield break;

            var cal = sapi.World.Calendar;
            Vec3d home = Ground(Spawnpoint.X + 6, Spawnpoint.Z + 6);
            foreach (var w in MoveTo(a, home)) yield return w;

            // ---------------------------------------------------------------- 1. a fed wild pup becomes an unclaimed adult wolfdog
            Entity pup = Spawn("game:wolf-eurasian-baby-male", Ground(home.X + 3, home.Z), "fedpup");
            long pupId = pup.EntityId;
            double hoursAtSpawn = cal.TotalHours;
            yield return Wait.Ms(1500);
            Check("wild pup has the vanilla mouth inventory", pup.GetBehavior<EntityBehaviorMouthInventory>() != null);
            Check("wild pup has the hand-feed behavior", pup.SidedProperties.Behaviors.Any(b => b.PropertyName() == "wolftaminghandfeed"));
            var growCfg = pup.Properties.Server.BehaviorsAsJsonObj.FirstOrDefault(b => b["code"].AsString() == "grow");
            Note("wildPupGrowConfig", growCfg?.ToString());
            Check("wild pup grow config: fed adult is the wolfdog of the same gender",
                growCfg != null && growCfg["fedAdultEntityCodes"].AsArray<string>()?.SequenceEqual(new[] { "wolftaming:dog-wolf-male" }) == true,
                growCfg?["fedAdultEntityCodes"].ToString());
            int portions = growCfg?["orPortionsEatenForGrowing"].AsInt(12) ?? 12;

            int stick = Give(a, "game:stick", 1);
            int bones = Give(a, "game:bone", 8);
            int redmeat = Give(a, "game:redmeat-raw", 4);
            int bushmeat = Give(a, "game:bushmeat-raw", 3);
            int poultry = Give(a, "game:poultry-raw", 3);

            // something that is not food does nothing
            foreach (var w in Hold(a, stick)) yield return w;
            foreach (var w in StandNextTo(a, pup)) yield return w;
            foreach (var w in Click(a, pup)) yield return w;
            Check("a stick is not fed to the pup", Mouth(pup).Empty && Hotbar(a, stick).StackSize == 1);

            int[] menu = { bones, redmeat, bushmeat, poultry };
            for (int n = 1; n <= portions && pup.Alive; n++)
            {
                int slot = menu[(n - 1) % 4];
                if (Hotbar(a, slot).Empty) slot = menu.First(s => !Hotbar(a, s).Empty);
                string food = Code(Hotbar(a, slot));
                foreach (var w in FeedOnce(a, pup, slot, n, n <= 4 ? "feeding " + food : null)) yield return w;
                if (n <= 4 || n == portions - 1) Check("portion " + n + " counted after eating " + food, !pup.Alive || Saturation(pup) >= n, Saturation(pup).ToString());
                if (n == portions - 1)
                {
                    Check("pup is still a pup one portion short", pup.Alive && sapi.World.GetEntityById(pupId) != null, Saturation(pup).ToString());
                }
                cal.Add(2f);      // the pup takes a break of 1 to 1.5 in-game hours between meals
                yield return Wait.Ms(200);
            }

            yield return Wait.For("fed pup was replaced (vanilla grow, fed path)", () => sapi.World.GetEntityById(pupId) == null, 12000);
            double hoursTaken = cal.TotalHours - hoursAtSpawn;
            Check("fed growth happened long before the 336 h timer", hoursTaken < 100, hoursTaken.ToString("0.0") + " h");
            Entity fedDog = sapi.World.GetEntitiesAround(home, 40, 10, e => e.Code.Domain == "wolftaming" && e.Code.Path.StartsWith("dog-wolf-") && !e.Code.Path.EndsWith("pup")).FirstOrDefault();
            Check("fed male pup became wolftaming:dog-wolf-male", Code(fedDog) == "wolftaming:dog-wolf-male", Code(fedDog));
            if (fedDog != null)
            {
                Check("the new wolfdog is unclaimed", OwnerUid(fedDog) == null && Record(a, DogGroup) == null);
                Check("the new wolfdog can be claimed (has the dog ownership group)", fedDog.GetBehavior<EntityBehaviorOwnable>()?.Group == DogGroup, fedDog.GetBehavior<EntityBehaviorOwnable>()?.Group);
                Note("fedDog", new { code = Code(fedDog), fed = fedDog.Attributes.GetBool("wasFedToAdulthood"), generation = fedDog.WatchedAttributes.GetInt("generation"), hoursTaken });
                fedDog.Die(EnumDespawnReason.Removed);
            }
            Check("no wild adult wolf appeared from the fed pup", sapi.World.GetEntitiesAround(home, 40, 10, e => e.Code.Path.StartsWith("wolf-eurasian-adult")).Length == 0);

            // ---------------------------------------------------------------- 1b. a fed pup without room waits, and wastes no food
            Vec3d pit = Ground(home.X - 6, home.Z + 8);
            Block stone = sapi.World.GetBlock(new AssetLocation("game:rock-granite"));
            var pitWalls = new List<BlockPos>();
            int px = (int)pit.X, py = (int)pit.Y, pz = (int)pit.Z;
            foreach (var off in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
            {
                for (int h = 0; h < 3; h++)      // pups step up one block, so the pen is three high
                {
                    var bp = new BlockPos(px + off[0], py + h, pz + off[1], 0);
                    sapi.World.BlockAccessor.SetBlock(stone.Id, bp);
                    pitWalls.Add(bp);
                }
            }
            Entity pitPup = Spawn("game:wolf-eurasian-baby-female", new Vec3d(px + 0.5, py, pz + 0.5), "pitpup");
            long pitPupId = pitPup.EntityId;
            yield return Wait.Ms(1200);
            int extra = Give(a, "game:redmeat-raw", 16);
            for (int n = 1; n <= portions && pitPup.Alive; n++)
            {
                foreach (var w in FeedOnce(a, pitPup, extra, n, null)) yield return w;
                cal.Add(2f);
                yield return Wait.Ms(200);
            }
            yield return Wait.Ms(4500);
            Check("a fully fed pup that has no room for an adult stays a pup for now", sapi.World.GetEntityById(pitPupId) != null && Saturation(pitPup) >= portions, Saturation(pitPup).ToString());
            int extraBefore = Hotbar(a, extra).StackSize;
            foreach (var w in Hold(a, extra)) yield return w;
            foreach (var w in StandNextTo(a, pitPup)) yield return w;
            foreach (var w in Click(a, pitPup)) yield return w;
            yield return Wait.Ms(400);
            Check("more food offered to a fully fed pup is not taken", Hotbar(a, extra).StackSize == extraBefore && Mouth(pitPup).Empty);
            foreach (var bp in pitWalls) sapi.World.BlockAccessor.SetBlock(0, bp);
            yield return Wait.For("once it has room the fully fed pup grows up", () => sapi.World.GetEntityById(pitPupId) == null, 12000);
            var pitDog = sapi.World.GetEntitiesAround(pit, 12, 6, e => e.Code.ToString() == "wolftaming:dog-wolf-female").FirstOrDefault();
            Check("a fed female pup becomes wolftaming:dog-wolf-female", pitDog != null);
            pitDog?.Die(EnumDespawnReason.Removed);
            ClearHotbar(a);
            bones = Give(a, "game:bone", 8); redmeat = Give(a, "game:redmeat-raw", 4); bushmeat = Give(a, "game:bushmeat-raw", 3); poultry = Give(a, "game:poultry-raw", 3);
            menu = new[] { bones, redmeat, bushmeat, poultry };

            // ---------------------------------------------------------------- 2. unfed and under-fed wild pups grow into wild wolves;
            //                                                                     dog pups grow into adults of their own breed
            Entity partial = Spawn("game:wolf-eurasian-baby-female", Ground(home.X + 3, home.Z + 2), "partialpup");
            yield return Wait.Ms(1200);
            for (int n = 1; n <= 3; n++)
            {
                int slot = menu.First(s => !Hotbar(a, s).Empty);
                foreach (var w in FeedOnce(a, partial, slot, n, null)) yield return w;
                cal.Add(2f);
                yield return Wait.Ms(200);
            }
            Check("under-fed pup ate 3 portions and is still a pup", partial.Alive && Saturation(partial) >= 3 && Saturation(partial) < portions, Saturation(partial).ToString());

            Entity unfed = Spawn("game:wolf-eurasian-baby-male", Ground(home.X - 18, home.Z), "unfedpup");
            string[] breeds = { "wolf", "hunting", "shepherd", "corgi", "peach" };
            var dogPups = new Dictionary<string, Entity>();
            for (int i = 0; i < breeds.Length; i++)
            {
                dogPups[breeds[i]] = Spawn("wolftaming:dog-" + breeds[i] + "-pup", Ground(home.X + 14 + i * 3, home.Z + 14), "pup-" + breeds[i]);
            }
            // a pup as the vanilla multiply behavior creates it: generation = mother + 1
            Entity bredPup = Spawn("wolftaming:dog-hunting-pup", Ground(home.X + 14, home.Z + 20), "bredpup");
            bredPup.WatchedAttributes.SetInt("generation", 1);
            yield return Wait.Ms(1500);

            Check("dog pups have no ownership, gear or combat parts",
                dogPups.Values.All(p => p.GetBehavior<EntityBehaviorOwnable>() == null && p.GetBehavior<EntityBehaviorAttachable>() == null
                    && !(Tasks(p)?.AllTasks.Any(t => t.GetType().Name.StartsWith("AiTaskDog") || t is AiTaskMeleeAttack || t is AiTaskSeekEntity) ?? false)));
            var pupGrow = dogPups["corgi"].Properties.Server.BehaviorsAsJsonObj.FirstOrDefault(b => b["code"].AsString() == "grow");
            Note("dogPupGrowConfig", pupGrow?.ToString());

            // get the bot out of the way of the wild wolves that are about to grow up
            Console("/gamemode " + a.Name + " creative");
            yield return Wait.Ms(300);

            long partialId = partial.EntityId, unfedId = unfed.EntityId;
            var pupIds = dogPups.ToDictionary(k => k.Key, k => k.Value.EntityId);
            long bredId = bredPup.EntityId;
            cal.Add(340f);
            yield return Wait.For("all pups grew up after 340 h", () =>
                sapi.World.GetEntityById(partialId) == null && sapi.World.GetEntityById(unfedId) == null
                && sapi.World.GetEntityById(bredId) == null && pupIds.Values.All(id => sapi.World.GetEntityById(id) == null), 15000);

            var around = sapi.World.GetEntitiesAround(home, 80, 20, e => !(e is EntityPlayer) && e is EntityAgent);
            Note("entitiesAfterGrowth", around.Select(e => Code(e) + "@" + P(e.Pos)).ToArray());

            var wildAdults = around.Where(e => e.Code.Path.StartsWith("wolf-eurasian-adult")).ToArray();
            Check("under-fed female pup became a wild wolf (female)", wildAdults.Any(e => e.Code.Path == "wolf-eurasian-adult-female"));
            Check("unfed male pup became a wild wolf (male)", wildAdults.Any(e => e.Code.Path == "wolf-eurasian-adult-male"));
            Check("exactly two wild adults, and no wolfdog came from unfed pups", wildAdults.Length == 2, wildAdults.Length.ToString());
            foreach (var w in wildAdults) w.Die(EnumDespawnReason.Removed);

            foreach (string breed in breeds)
            {
                // the wolf breed gets one from its own pup only (the fed wild pup's dog was removed above)
                int expected = breed == "hunting" ? 2 : 1;
                var adults = around.Where(e => e.Alive && e.Code.Domain == "wolftaming" && (e.Code.Path == "dog-" + breed + "-male" || e.Code.Path == "dog-" + breed + "-female")).ToArray();
                Check("dog pup(s) of breed '" + breed + "' matured into " + expected + " adult(s) of the same breed", adults.Length == expected, string.Join(",", adults.Select(Code)));
                Check("grown '" + breed + "' dogs are unclaimed", adults.All(d => OwnerUid(d) == null));
            }
            var bredAdult = around.FirstOrDefault(e => e.Alive && e.Code.Path.StartsWith("dog-hunting-") && e.WatchedAttributes.GetInt("generation") == 1);
            Check("bred pup kept its generation when it matured", bredAdult != null, Code(bredAdult));
            Check("no pup is left", !around.Any(e => e.Alive && e.Code.Path.EndsWith("-pup") && sapi.World.GetEntityById(e.EntityId) != null && e.Code.Domain == "wolftaming"));

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
