// Check 6: the Aggressive stance. What a dog hunts on its own and what it spares, how far it goes from its
// owner or from the spot where it was told to stay, when it gives up, and what comes before a hunt.
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace WolfTamingTest
{
    public partial class HarnessSystem
    {
        const string HuntPostAttr = "wolftamingHuntPost";

        /// <summary>What the dog's own target policy says about an entity right now: None, Hunt, SelfDefense, ...</summary>
        static string Reason(Entity dog, Entity e)
        {
            EntityBehavior companion = dog.SidedProperties.Behaviors.First(bh => bh.PropertyName() == "wolftamingdogcompanion");
            return companion.GetType().GetMethod("GetTargetReason").Invoke(companion, new object[] { e }).ToString();
        }

        /// <summary>Whether the dog's own rules let it hunt at this moment (Aggressive, no pause after a call, no rope).</summary>
        static bool MayHunt(Entity dog)
        {
            EntityBehavior companion = dog.SidedProperties.Behaviors.First(bh => bh.PropertyName() == "wolftamingdogcompanion");
            return (bool)companion.GetType().GetProperty("MayHuntNow").GetValue(companion);
        }

        /// <summary>First entity type of the running game whose code fits the pattern, so the test does not hang on one variant name.</summary>
        string AnyCode(string pattern)
        {
            EntityProperties type = sapi.World.EntityTypes.FirstOrDefault(t => WildcardUtil.Match(pattern, t.Code.ToString()));
            if (type == null) throw new Exception("no entity type fits " + pattern);
            return type.Code.ToString();
        }

        /// <summary>
        /// Test staging: creatures that stand where they are put. All their own AI tasks are held back, so they
        /// neither run away nor fight back, and every check looks at the dog's decision alone.
        /// </summary>
        IEnumerable<Wait> Still(params Entity[] creatures)
        {
            yield return Wait.Ms(400);       // spawning takes a tick; only then do the behaviors exist
            foreach (Entity c in creatures)
            {
                AiTaskManager tasks = c.SidedProperties == null ? null : Tasks(c);
                if (tasks == null) continue;
                tasks.OnShouldExecuteTask += t => false;
                tasks.StopTasks();
                c.GetBehavior<EntityBehaviorTaskAI>()?.PathTraverser?.Stop();
            }
        }

        static bool Harmed(Entity e, float before) => !e.Alive || Health(e) < before;

        static void Remove(params Entity[] entities)
        {
            foreach (Entity e in entities) e?.Die(EnumDespawnReason.Removed);
        }

        IEnumerator<Wait> Scenario_hunt()
        {
            var a = Join("WttA"); var b = Join("WttB");
            foreach (var w in JoinSurvival(a, b)) yield return w;
            if (!a.Playing || !b.Playing) yield break;
            server.Config.AllowPvP = true;

            Vec3d home = Ground(Spawnpoint.X + 10, Spawnpoint.Z + 10);
            Vec3d bHome = Ground(home.X, home.Z + 80);
            foreach (var w in MoveTo(a, home)) yield return w;
            foreach (var w in MoveTo(b, bHome)) yield return w;

            Entity dog = Spawn("wolftaming:dog-shepherd-male", Ground(home.X + 2, home.Z), "dogA");
            Entity dogB = Spawn("wolftaming:dog-wolf-female", Ground(bHome.X + 2, bHome.Z), "dogB");
            foreach (var w in WaitForBoxes(dog)) yield return w;
            foreach (var w in WaitForBoxes(dogB)) yield return w;
            foreach (var w in Equip(a, dog, Collar1, "CollarAP")) yield return w;
            foreach (var w in Equip(b, dogB, Collar2, "CollarAP")) yield return w;
            ClearHotbar(a); ClearHotbar(b);
            int fa = Give(a, DogFlute), fb = Give(b, DogFlute);
            foreach (var w in MoveTo(a, home)) yield return w;
            Check("both players own a dog", OwnerUid(dog) == a.Uid && OwnerUid(dogB) == b.Uid);
            Note("dogcompanionConfig", dog.Properties.Server.BehaviorsAsJsonObj.FirstOrDefault(j => j["code"].AsString() == "dogcompanion")?.ToString());

            bool fought = false; float loss = 0;
            System.Func<double, double, Vec3d> near = (dx, dz) => Ground(home.X + dx, home.Z + dz);
            string boarCode = AnyCode("game:pig-eurasian-adult-male");
            System.Func<Vec3d, Entity> boar = pos => Spawn(boarCode, pos);
            System.Func<double> toOwner = () => dog.Pos.DistanceTo(a.Entity.Pos);

            // ================================================================ 1. Protective leaves it alone, Aggressive attacks
            foreach (var w in SetStance(a, fa, dog, 2)) yield return w;
            Entity boar1 = boar(near(10, 0));
            foreach (var w in Still(boar1)) yield return w;
            float boar1Before = Health(boar1);
            foreach (var w in Observe(dog, boar1, 6000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("Protective: a wild boar that did nothing is left alone", !fought && loss <= 0 && Reason(dog, boar1) == "None", "fought=" + fought + " reason=" + Reason(dog, boar1));
            foreach (var w in SetStance(a, fa, dog, 3)) yield return w;
            Check("Aggressive: the same boar is now quarry for the dog's target policy", Reason(dog, boar1) == "Hunt", Reason(dog, boar1));
            yield return Wait.For("Aggressive: the dog attacks a wild boar on its own (a species the old hunt list never had)", () => Harmed(boar1, boar1Before), 25000);
            yield return Wait.Until_(() => !boar1.Alive, 25000);
            Check("the dog kills what it hunts", !boar1.Alive, "boar health " + Health(boar1));
            Remove(boar1);

            // ================================================================ 2. the policy on real creatures of every kind
            // Staging: the dog's pursuit and bite are kept from starting for this round, so nothing gets hurt
            // while the policy is asked about each creature. (Its search for quarry still runs.) The creatures
            // stand in a ring around the owner.
            ActionBoolReturn<IAiTask> holdFights = t => t.GetType().Name != "AiTaskDogSeekEntity" && t.GetType().Name != "AiTaskDogMeleeAttack";
            Tasks(dog).OnShouldExecuteTask += holdFights;
            Tasks(dog).StopTasks();

            var huntedPatterns = new[]
            {
                "game:pig-eurasian-adult-female", "game:wolf-*-adult-male", "game:bear-brown-adult-*", "game:hare-*-adult-male", "game:chicken-hen",
                "game:chicken-rooster", "game:deer-whitetail-adult-*", "game:deer-elk-adult-*", "game:fox-red-adult-*", "game:raccoon-*-adult-*", "game:goat-*-adult-male",
                "game:sheep-*-adult-female", "game:gazelle-*-adult-*", "game:hyena-*-adult-*", "game:pig-eurasian-baby-*", "game:hare-*-baby-*"
            };
            var monsterPatterns = new[] { "game:drifter-normal", "game:drifter-deep", "game:shiver-surface", "game:bowtorn-surface", "game:locust-bronze", "game:locust-corrupt" };
            var sparedPatterns = new[]
            {
                "game:strawdummy", "game:wolf-*-baby-male", "game:wolf-*-baby-female", "game:deer-elk-baby-*", "wolftaming:dog-hunting-female", "wolftaming:dog-corgi-male",
                "wolftaming:dog-shepherd-pup", "game:tameddeer-elk-male-adult", "game:semitameddeer-elk-female-adult", "game:trader-*-survivalgoods-*",
                "game:fish-freshwater-*", "game:earthworm", "game:grub", "game:locust-bronze-hacked", "game:bellmini-*"
            };

            foreach (var batch in new[] { (patterns: huntedPatterns, expect: "Hunt", what: "wild and farm animals born in the wild"), (patterns: monsterPatterns, expect: "Hunt", what: "monsters"), (patterns: sparedPatterns, expect: "None", what: "creatures an Aggressive dog must not hunt") })
            {
                var spawned = new List<Entity>();
                for (int i = 0; i < batch.patterns.Length; i++)
                {
                    double angle = i * Math.PI * 2 / batch.patterns.Length;
                    spawned.Add(Spawn(AnyCode(batch.patterns[i]), near(Math.Cos(angle) * 13, Math.Sin(angle) * 13)));
                }
                foreach (var w in Still(spawned.ToArray())) yield return w;
                var verdicts = spawned.Select(e => Code(e) + "=" + (e.Alive ? Reason(dog, e) : "dead")).ToArray();
                var wrong = spawned.Where(e => !e.Alive || Reason(dog, e) != batch.expect).Select(e => Code(e) + "=" + (e.Alive ? Reason(dog, e) : "dead")).ToArray();
                Check("policy, " + batch.what + ": " + batch.expect + " for each of " + spawned.Count + " kinds", wrong.Length == 0, wrong.Length == 0 ? string.Join(", ", spawned.Select(e => e.Code.Path)) : "wrong: " + string.Join(", ", wrong));
                Note("policy-" + batch.expect + "-" + batch.what.Split(' ')[0], verdicts);
                Remove(spawned.ToArray());
                yield return Wait.Ms(300);
            }

            // the same pig: wild, then born in captivity
            Entity pig = boar(near(9, 5));
            foreach (var w in Still(pig)) yield return w;
            string wildVerdict = Reason(dog, pig);
            pig.WatchedAttributes.SetInt("generation", 1);
            string bredVerdict = Reason(dog, pig);
            Check("policy: a pig is quarry while wild (generation 0) and spared once it counts as bred (generation 1)", wildVerdict == "Hunt" && bredVerdict == "None", wildVerdict + " / " + bredVerdict);
            Remove(pig);

            // the leash, asked directly: the same kind of animal 35 and 45 blocks from the owner
            Entity at35 = boar(near(-35, 0)), at45 = boar(near(-45, 0));
            foreach (var w in Still(at35, at45)) yield return w;
            Check("policy: quarry 35 blocks from the owner counts, quarry 45 blocks away does not (40 block leash)", Reason(dog, at35) == "Hunt" && Reason(dog, at45) == "None", Reason(dog, at35) + " / " + Reason(dog, at45));
            Remove(at35, at45);

            // other players and what is theirs, with PvP on
            foreach (var w in MoveTo(b, near(-6, 5))) yield return w;
            PutAt(dogB, near(-7, 7));
            yield return Wait.Ms(800);
            Check("policy, PvP on: another player and their collared dog are not quarry", Reason(dog, b.Entity) == "None" && Reason(dog, dogB) == "None" && Reason(dog, a.Entity) == "None",
                "B " + Reason(dog, b.Entity) + ", B's dog " + Reason(dog, dogB) + ", owner " + Reason(dog, a.Entity));

            Tasks(dog).OnShouldExecuteTask -= holdFights;

            // ================================================================ 3. spared creatures next to a hunting dog, for real
            Entity dummy = Dummy(near(5, -4));
            Entity wolfPup = Spawn(AnyCode("game:wolf-*-baby-male"), near(6, 3));
            Entity elkCalf = Spawn(AnyCode("game:deer-elk-baby-*"), near(-5, -5));
            Entity stray = Spawn("wolftaming:dog-hunting-female", near(4, 6));
            Entity dogPup = Spawn("wolftaming:dog-shepherd-pup", near(-4, 3));
            Entity tameElk = Spawn("game:tameddeer-elk-male-adult", near(0, -7));
            // a pig that counts as bred from the moment it exists, so the dog's search never saw it as wild
            pig = boar(near(9, 5));
            pig.WatchedAttributes.SetInt("generation", 1);
            var spared = new[] { dummy, wolfPup, elkCalf, stray, dogPup, tameElk, pig, dogB, (Entity)b.Entity };
            foreach (var w in Still(dummy, wolfPup, elkCalf, stray, dogPup, tameElk, pig)) yield return w;
            float[] sparedBefore = spared.Select(Health).ToArray();
            fought = false;
            long sparedWatch = sapi.Event.RegisterGameTickListener(dt => fought |= Fighting(dog), 30);
            yield return Wait.Ms(13000);
            sapi.Event.UnregisterGameTickListener(sparedWatch);
            var hurtOnes = spared.Where((e, i) => Harmed(e, sparedBefore[i])).Select(e => Code(e)).ToArray();
            Check("for 13 seconds an Aggressive dog stands among a straw dummy, a wolf pup, an elk calf, a dog without a collar, a dog pup, a tame elk without a medallion, a bred pig, another player and that player's dog: it attacks none of them",
                !fought && hurtOnes.Length == 0 && Stance(dog) == 3, "fought=" + fought + " hurt: " + string.Join(", ", hurtOnes));
            Remove(dummy, wolfPup, elkCalf, stray, dogPup, tameElk);
            foreach (var w in MoveTo(b, bHome)) yield return w;
            PutAt(dogB, Ground(bHome.X + 2, bHome.Z));

            float pigBefore = Health(pig);
            pig.WatchedAttributes.SetInt("generation", 0);
            yield return Wait.For("the pig that was spared as bred is hunted as soon as it counts as wild again", () => Harmed(pig, pigBefore), 25000);
            Remove(pig);

            // ================================================================ 4. real fights with several kinds, one at a time
            foreach (string pattern in new[] { "game:wolf-*-adult-male", "game:bear-brown-adult-*", "game:hare-*-adult-male", "game:chicken-hen", "game:deer-whitetail-adult-*", "game:drifter-normal", "game:locust-bronze" })
            {
                yield return Wait.Until_(() => toOwner() < 10, 15000);
                Entity prey = Spawn(AnyCode(pattern), near(9, -3));
                foreach (var w in Still(prey)) yield return w;
                float preyBefore = Health(prey);
                yield return Wait.For("Aggressive: the dog attacks a " + prey.Code.Path + " on its own", () => Harmed(prey, preyBefore), 25000);
                Remove(prey);
                yield return Wait.Ms(500);
            }
            HealFully(dog);

            // a long fight: every bite gives the dog another 20 seconds, so it does not walk away from a tough
            // animal. Staging: a bear that is held still and healed all the time.
            yield return Wait.Until_(() => toOwner() < 10, 15000);
            Entity tough = Spawn(AnyCode("game:bear-brown-adult-*"), near(9, -3));
            foreach (var w in Still(tough)) yield return w;
            HealFully(tough);
            float toughFull = Health(tough);
            long firstBiteMs = 0, lastBiteMs = 0; int bitesSeen = 0;
            long healer = sapi.Event.RegisterGameTickListener(dt =>
            {
                if (!tough.Alive || Health(tough) >= toughFull) return;
                lastBiteMs = sapi.World.ElapsedMilliseconds;
                if (firstBiteMs == 0) firstBiteMs = lastBiteMs;
                bitesSeen++;
                HealFully(tough);
            }, 30);
            yield return Wait.Until_(() => firstBiteMs != 0, 20000);
            yield return Wait.Ms(27000);
            sapi.Event.UnregisterGameTickListener(healer);
            long toughNowMs = sapi.World.ElapsedMilliseconds;
            Check("a fight that keeps bringing bites goes on past the 20 seconds a fruitless hunt gets",
                tough.Alive && firstBiteMs != 0 && toughNowMs - firstBiteMs > 26000 && toughNowMs - lastBiteMs < 5000 && Reason(dog, tough) == "Hunt",
                bitesSeen + " bites in " + ((toughNowMs - firstBiteMs) / 1000.0).ToString("0.0") + " s, last one " + ((toughNowMs - lastBiteMs) / 1000.0).ToString("0.0") + " s ago, now " + Reason(dog, tough));
            Remove(tough);
            HealFully(dog);

            // ================================================================ 5. the leash on the owner ends a chase
            yield return Wait.Until_(() => toOwner() < 8, 15000);
            Entity runaway = boar(near(26, 0));
            foreach (var w in Still(runaway)) yield return w;
            float runawayBefore = Health(runaway);
            yield return Wait.For("the dog starts after a boar 26 blocks from its owner", () => TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == runaway, 12000);
            yield return Wait.Until_(() => dog.Pos.X - home.X > 14, 10000);
            double dogOut = dog.Pos.X - home.X;
            PutAt(runaway, near(42, 0));          // now 42 blocks from the owner, still well inside the pursuit's own range
            yield return Wait.Until_(() => runaway.Pos.X - home.X > 41, 3000);
            double chaseGap = dog.Pos.DistanceTo(runaway.Pos);
            yield return Wait.Ms(400);
            Check("the chase ends as soon as the quarry is more than 40 blocks from the owner", !Fighting(dog) && Reason(dog, runaway) == "None",
                "dog was " + dogOut.ToString("0.0") + " blocks out and " + chaseGap.ToString("0.0") + " from the boar; tasks " + string.Join(",", ActiveTasks(dog)));
            foreach (var w in Observe(dog, runaway, 6000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("the boar beyond the leash is not chased again", !fought && !Harmed(runaway, runawayBefore));
            yield return Wait.For("and the dog comes back to its owner", () => toOwner() < 12, 20000);
            Remove(runaway);

            // ================================================================ 6. whoever attacks the owner comes before a hunt
            yield return Wait.Until_(() => toOwner() < 8, 15000);
            Entity farBoar = boar(near(24, -8));
            foreach (var w in Still(farBoar)) yield return w;
            yield return Wait.Until_(() => TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == farBoar && toOwner() > 6, 12000);
            bool wasHunting = CombatTarget(dog) == farBoar;
            Entity attacker = Dummy(near(-3, 3));
            yield return Wait.Ms(300);
            float attackerBefore = Health(attacker);
            Hurt(a.Entity, attacker, 0.5f);
            yield return Wait.For("in the middle of a hunt the dog turns at once on whoever attacks its owner", () => CombatTarget(dog) == attacker, 3000);
            Check("the dog was on a hunt when its owner was attacked", wasHunting);
            yield return Wait.For("and bites that attacker", () => Harmed(attacker, attackerBefore), 15000);
            Remove(attacker, farBoar);
            HealFully(a.Entity);

            // ================================================================ 6b. Call off from a fight taken up in defence
            // The dog must not be on a hunt for this animal already, so hunting is paused first (Call off) and
            // the animal hurts the owner within that pause.
            yield return Wait.Until_(() => toOwner() < 8, 15000);
            foreach (var w in CallOff(a, fa)) yield return w;
            Entity defendedFrom = Spawn(AnyCode("game:bear-brown-adult-*"), near(7, 4));
            foreach (var w in Still(defendedFrom)) yield return w;
            float defendedBefore = Health(defendedFrom);
            Hurt(a.Entity, defendedFrom, 0.5f);
            yield return Wait.For("hunting paused by Call off: the dog still goes for a bear that hurts its owner", () => Harmed(defendedFrom, defendedBefore), 9000);
            foreach (var w in CallOff(a, fa)) yield return w;
            yield return Wait.Ms(600);
            float defendedAfter = Health(defendedFrom);
            foreach (var w in Observe(dog, defendedFrom, 16000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("an animal the dog was called off from in a defensive fight is not hunted afterwards either, also after the 10 second hunting pause",
                defendedFrom.Alive && !fought && !Harmed(defendedFrom, defendedAfter) && Reason(dog, defendedFrom) == "None",
                "fought=" + fought + " reason=" + Reason(dog, defendedFrom));
            Remove(defendedFrom);
            HealFully(a.Entity);

            // ================================================================ 7. Call off: that animal is left alone, another is hunted
            yield return Wait.Until_(() => toOwner() < 8, 15000);
            Entity calledOff = boar(near(22, 6));
            foreach (var w in Still(calledOff)) yield return w;
            float calledOffBefore = Health(calledOff);
            yield return Wait.For("the dog hunts a boar 23 blocks away", () => TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == calledOff, 15000);
            foreach (var w in CallOff(a, fa)) yield return w;
            long calledOffAtMs = sapi.World.ElapsedMilliseconds;
            Check("Call off stops the hunt", !Fighting(dog));
            foreach (var w in Observe(dog, calledOff, 16000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("the animal the dog was called off from is left alone, also after the 10 second hunting pause", !fought && !Harmed(calledOff, calledOffBefore) && Reason(dog, calledOff) == "None",
                "fought=" + fought + " reason=" + Reason(dog, calledOff));
            Entity another = boar(near(-12, 6));
            foreach (var w in Still(another)) yield return w;
            float anotherBefore = Health(another);
            yield return Wait.For("another animal is hunted as usual", () => Harmed(another, anotherBefore), 25000);
            Check("while the called-off one still stands untouched", !Harmed(calledOff, calledOffBefore));
            Remove(another);
            // kept for the very end of this scenario (hunted again once the two minutes are over); until then
            // it stands more than 60 blocks from every place the owner or the dog's post will be
            Vec3d parked = near(-40, 50);
            calledOff.TeleportToDouble(parked.X, parked.Y, parked.Z);

            // ================================================================ 8. a flute call during a hunt
            yield return Wait.Until_(() => toOwner() < 8, 15000);
            Entity recalledFrom = boar(near(25, 0));
            foreach (var w in Still(recalledFrom)) yield return w;
            float recalledBefore = Health(recalledFrom);
            foreach (var w in Hold(a, fa)) yield return w;
            yield return Wait.Until_(() => TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == recalledFrom, 15000);
            long recalledHuntStartMs = sapi.World.ElapsedMilliseconds;
            yield return Wait.Until_(() => CombatTarget(dog) != recalledFrom || toOwner() > 8, 1500);
            bool huntingWhenCalled = CombatTarget(dog) == recalledFrom;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("flute during a hunt: the dog breaks off and comes", () => Recalling(dog) && !Fighting(dog), 3000);
            yield return Wait.For("the called dog arrives at its owner", () => toOwner() < 6, 40000);
            yield return Wait.Until_(() => !Recalling(dog), 15000);
            bool foughtAfterCall = false;
            // The call pauses hunting for 10 seconds. Right after that pause, and before the 20 seconds of a
            // hunt without a bite are over, only the call itself can be the reason the boar is left alone.
            foreach (var w in Observe(dog, recalledFrom, 10000, (f, l) => { foughtAfterCall |= f; })) yield return w;
            yield return Wait.Until_(() => MayHunt(dog), 3000);
            double sinceHuntBegan = (sapi.World.ElapsedMilliseconds - recalledHuntStartMs) / 1000.0;
            string afterPause = Reason(dog, recalledFrom);
            Check("when the pause after the call is over, the dog may hunt again but leaves that animal alone (asked before the 20 second rule could be the reason)",
                MayHunt(dog) && afterPause == "None" && sinceHuntBegan < 19, "may hunt: " + MayHunt(dog) + ", that boar: " + afterPause + ", " + sinceHuntBegan.ToString("0.0") + " s after the hunt began");
            foreach (var w in Observe(dog, recalledFrom, 6000, (f, l) => { foughtAfterCall |= f; })) yield return w;
            Check("after the call the dog does not run after the same animal again", huntingWhenCalled && !foughtAfterCall && !Harmed(recalledFrom, recalledBefore), "hunting when called: " + huntingWhenCalled + ", fought=" + foughtAfterCall);
            Remove(recalledFrom);

            // ================================================================ 9. quarry it cannot reach does not hold the dog
            yield return Wait.Until_(() => toOwner() < 8, 15000);
            Vec3d penAt = near(-11, -9);
            var pen = BuildPen(penAt, 1);
            Entity penned = boar(new Vec3d(Math.Floor(penAt.X) + 0.5, penAt.Y, Math.Floor(penAt.Z) + 0.5));
            Entity behind = boar(near(-19, -12));
            long pennedAtMs = sapi.World.ElapsedMilliseconds, pennedGivenUpMs = 0; bool pennedWasQuarry = false, wentForPenned = false;
            long penWatch = sapi.Event.RegisterGameTickListener(dt =>
            {
                if (pennedGivenUpMs != 0 || penned.SidedProperties == null) return;
                wentForPenned |= CombatTarget(dog) == penned;
                if (Reason(dog, penned) == "Hunt") pennedWasQuarry = true;
                else if (pennedWasQuarry) pennedGivenUpMs = sapi.World.ElapsedMilliseconds;
            }, 30);
            foreach (var w in Still(penned, behind)) yield return w;
            float pennedBefore = Health(penned), behindBefore = Health(behind);
            Check("the penned boar is the nearer one", dog.Pos.DistanceTo(penned.Pos) < dog.Pos.DistanceTo(behind.Pos) - 5,
                dog.Pos.DistanceTo(penned.Pos).ToString("0.0") + " against " + dog.Pos.DistanceTo(behind.Pos).ToString("0.0"));
            yield return Wait.For("the nearest animal stands in a closed stone pen: the dog gives up on it and takes the one behind", () => Harmed(behind, behindBefore), 45000);
            sapi.Event.UnregisterGameTickListener(penWatch);
            Check("the penned animal is unharmed and no longer quarry", !Harmed(penned, pennedBefore) && Reason(dog, penned) == "None", Reason(dog, penned));
            double penSeconds = (pennedGivenUpMs - pennedAtMs) / 1000.0;
            Check("the dog went for the penned animal, found no way to it and gave it up within seconds, not after the 20 seconds of a fruitless chase",
                wentForPenned && pennedGivenUpMs != 0 && penSeconds < 10, "went for it: " + wentForPenned + ", given up " + (pennedGivenUpMs == 0 ? "never" : penSeconds.ToString("0.0") + " s after it appeared"));
            Remove(behind);
            yield return Wait.Ms(2500);
            foreach (var w in Observe(dog, penned, 9000, (f, l) => { fought = f; })) yield return w;
            Check("the dog does not keep trying at the pen", !fought && !Harmed(penned, pennedBefore));
            foreach (var w in MoveTo(a, near(20, 22))) yield return w;
            yield return Wait.For("it follows its owner away from the pen", () => toOwner() < 10, 30000);
            foreach (var w in MoveTo(a, home)) yield return w;
            Remove(penned);
            RemoveBlocks(pen);

            // ================================================================ 10. quarry it cannot catch
            // Staging: a boar that is moved to the far side whenever the dog gets within 6 blocks, 15 blocks east
            // or west of the owner, so it stays inside the leash and inside the pursuit's own range all the time.
            yield return Wait.Until_(() => toOwner() < 8, 20000);
            Vec3d east = near(15, 0), west = near(-15, 0);
            Entity uncatchable = boar(east);
            foreach (var w in Still(uncatchable)) yield return w;
            float uncatchableBefore = Health(uncatchable);
            bool atEast = true; int jumps = 0; long chaseStartMs = 0, chaseEndMs = 0, lastFightMs = 0;
            long mover = sapi.Event.RegisterGameTickListener(dt =>
            {
                long now = sapi.World.ElapsedMilliseconds;
                bool chasing = TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == uncatchable;
                if (chasing)
                {
                    if (chaseStartMs == 0) chaseStartMs = now;
                    lastFightMs = now;
                }
                else if (chaseStartMs != 0 && chaseEndMs == 0 && now - lastFightMs > 5000) chaseEndMs = lastFightMs;

                if (dog.Pos.DistanceTo(uncatchable.Pos) < 6)
                {
                    atEast = !atEast; jumps++;
                    Vec3d to = atEast ? east : west;
                    uncatchable.TeleportToDouble(to.X, to.Y, to.Z);
                }
            }, 50);
            yield return Wait.Until_(() => chaseEndMs != 0, 60000);
            sapi.Event.UnregisterGameTickListener(mover);
            double chaseSeconds = (chaseEndMs - chaseStartMs) / 1000.0;
            Note("uncatchable", new { chaseSeconds, jumps });
            Check("a hunt that brings no bite is given up after about 20 seconds", chaseStartMs != 0 && chaseEndMs != 0 && chaseSeconds > 15 && chaseSeconds < 27 && jumps >= 2 && !Harmed(uncatchable, uncatchableBefore),
                chaseSeconds.ToString("0.0") + " s, moved away " + jumps + " times");
            Check("and that animal is then left alone", Reason(dog, uncatchable) == "None" && !Fighting(dog), Reason(dog, uncatchable));
            Remove(uncatchable);

            // ================================================================ 11. Stay: the dog hunts around its post only
            foreach (var w in MoveTo(a, home)) yield return w;
            yield return Wait.Until_(() => toOwner() < 6, 25000);
            Check("a following dog has no post", !dog.Attributes.HasAttribute(HuntPostAttr));
            foreach (var w in Hold(a, fa)) yield return w;
            a.SetToolMode(ToolStay);
            yield return Wait.Until_(() => !Follows(dog), 3000);
            Vec3d post = dog.Pos.XYZ;
            Check("Stay makes the spot the dog's post", !Follows(dog) && dog.Attributes.HasAttribute(HuntPostAttr));
            foreach (var w in MoveTo(a, Ground(post.X, post.Z - 60))) yield return w;      // the owner leaves
            Entity nearPost = boar(Ground(post.X + 14, post.Z));
            foreach (var w in Still(nearPost)) yield return w;
            float nearPostBefore = Health(nearPost);
            yield return Wait.For("a dog that stays, its owner 60 blocks away, hunts what comes within 20 blocks of its post", () => Harmed(nearPost, nearPostBefore), 30000);
            Remove(nearPost);
            yield return Wait.Ms(1500);
            double dogFromPost = dog.Pos.XYZ.DistanceTo(post);
            Entity beyondPost = boar(Ground(post.X + 32, post.Z));
            foreach (var w in Still(beyondPost)) yield return w;
            float beyondBefore = Health(beyondPost);
            double dogToBeyond = dog.Pos.DistanceTo(beyondPost.Pos);
            foreach (var w in Observe(dog, beyondPost, 9000, (f, l) => { fought = f; })) yield return w;
            Check("an animal 32 blocks from the post is left alone although it is within the dog's own reach", !fought && !Harmed(beyondPost, beyondBefore) && Reason(dog, beyondPost) == "None" && dogToBeyond < 30,
                "dog " + dogFromPost.ToString("0.0") + " from its post and " + dogToBeyond.ToString("0.0") + " from the boar, fought=" + fought);
            Check("the staying dog is still within 20 blocks of its post", dog.Pos.XYZ.DistanceTo(post) <= 20.5, dog.Pos.XYZ.DistanceTo(post).ToString("0.0"));

            // a flute call takes the staying dog 60 blocks away: it stays there, and that is its post from then on
            System.Func<Vec3d> postNow = () =>
            {
                var tree = dog.Attributes.GetTreeAttribute(HuntPostAttr);
                return tree == null ? null : new Vec3d(tree.GetDouble("x"), tree.GetDouble("y"), tree.GetDouble("z"));
            };
            foreach (var w in Hold(a, fa)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("a staying dog comes when it is called from 60 blocks away", () => toOwner() < 6, 120000);
            yield return Wait.Until_(() => !Recalling(dog), 15000);
            yield return Wait.Ms(500);
            Vec3d movedPost = postNow();
            Check("after the call the dog still stays, and its post is where the call took it",
                !Follows(dog) && movedPost != null && movedPost.DistanceTo(dog.Pos.XYZ) < 4 && movedPost.DistanceTo(post) > 40,
                movedPost == null ? "no post" : movedPost.DistanceTo(dog.Pos.XYZ).ToString("0.0") + " blocks from the dog, " + movedPost.DistanceTo(post).ToString("0.0") + " from the old post");
            // both animals appear during the 10 second pause after the call, so neither is touched before the policy is asked
            Entity atOldPost = boar(Ground(post.X + 6, post.Z + 6));
            Entity atNewPost = boar(Ground(dog.Pos.X + 12, dog.Pos.Z));
            foreach (var w in Still(atOldPost, atNewPost)) yield return w;
            float atOldBefore = Health(atOldPost), atNewBefore = Health(atNewPost);
            yield return Wait.Until_(() => MayHunt(dog), 15000);
            Check("the dog may hunt again: an animal 12 blocks from the new post is quarry, one 8 blocks from the old post is not",
                MayHunt(dog) && Reason(dog, atNewPost) == "Hunt" && Reason(dog, atOldPost) == "None", "new: " + Reason(dog, atNewPost) + ", old: " + Reason(dog, atOldPost));
            yield return Wait.For("and the dog hunts around its new post", () => Harmed(atNewPost, atNewBefore), 40000);
            Check("the animal at the old post was not touched", !Harmed(atOldPost, atOldBefore));
            Remove(atNewPost, atOldPost);

            foreach (var w in Hold(a, fa)) yield return w;
            a.SetToolMode(ToolFollow);
            yield return Wait.Until_(() => Follows(dog), 3000);
            yield return Wait.For("Follow ends the post and the dog comes to its owner", () => toOwner() < 10 && !dog.Attributes.HasAttribute(HuntPostAttr), 60000);
            Check("the boar far from the owner was not touched", !Harmed(beyondPost, beyondBefore));
            Remove(beyondPost);

            // ================================================================ 12. two minutes after the call-off that boar is quarry again
            yield return Wait.Until_(() => sapi.World.ElapsedMilliseconds - calledOffAtMs > 122000, 130000);
            yield return Wait.Until_(() => toOwner() < 8 && MayHunt(dog), 20000);
            Vec3d backAt = Ground(a.Entity.Pos.X + 12, a.Entity.Pos.Z + 4);
            calledOff.TeleportToDouble(backAt.X, backAt.Y, backAt.Z);
            yield return Wait.Ms(400);
            calledOffBefore = Health(calledOff);
            Check("two minutes after the call-off the same boar counts as quarry again", calledOff.Alive && Reason(dog, calledOff) == "Hunt",
                Reason(dog, calledOff) + ", " + ((sapi.World.ElapsedMilliseconds - calledOffAtMs) / 1000.0).ToString("0.0") + " s after the call-off");
            yield return Wait.For("and the dog hunts it", () => Harmed(calledOff, calledOffBefore), 30000);
            Remove(calledOff);

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
