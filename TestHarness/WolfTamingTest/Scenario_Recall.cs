// Check 4: one player owns an elk and a dog; each flute calls only its own animal; the dog's recall is
// the vanilla recall with the tamed elk's settings. Matched elk/dog runs: clear path, obstacle, distance
// limits, unloaded animal. Plus ordinary following without teleports.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace WolfTamingTest
{
    public partial class HarnessSystem
    {
        static AiTaskComeToOwner RecallTask(Entity e) => Tasks(e)?.AllTasks.FirstOrDefault(t => t is AiTaskComeToOwner) as AiTaskComeToOwner;
        static bool Recalling(Entity e) => Tasks(e)?.ActiveTasksBySlot.Any(t => t is AiTaskComeToOwner) == true;

        static object Field(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return "<missing>";
        }

        Dictionary<string, string> RecallSettings(Entity e)
        {
            AiTaskComeToOwner t = RecallTask(e);
            var d = new Dictionary<string, string>();
            d["taskClass"] = t.GetType().FullName;
            d["priority"] = t.Priority.ToString();
            d["priorityForCancel"] = t.PriorityForCancel.ToString();
            d["slot"] = t.Slot.ToString();
            foreach (string f in new[] { "moveSpeed", "range", "maxDistance", "minSeekSeconds", "allowTeleport", "teleportAfterRange", "teleportToRange", "TeleportMaxRange", "onlyIfLowerId", "ExecutionChance" })
            {
                d[f] = Convert.ToString(Field(t, f), System.Globalization.CultureInfo.InvariantCulture);
            }
            return d;
        }

        void PutAt(Entity e, Vec3d pos)
        {
            Tasks(e)?.StopTasks();
            e.GetBehavior<EntityBehaviorTaskAI>()?.PathTraverser?.Stop();
            e.TeleportToDouble(pos.X, pos.Y, pos.Z);
        }

        /// <summary>
        /// Test staging only: moves an animal back to its pen and closes the vanilla recall task's re-run
        /// window (after every start the vanilla task may start again on its own for 20 seconds), so the
        /// next step starts from the same state as an animal that was never called.
        /// </summary>
        void ResetRecall(Entity e, Vec3d pen)
        {
            AiTaskComeToOwner task = RecallTask(e);
            typeof(AiTaskComeToOwner).GetField("lastExecutedMs", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(task, -99999L);
            task.allowTeleportCount = 0;
            PutAt(e, pen);
        }

        long FluteStamp(Bot b, int slot) => Hotbar(b, slot).Itemstack?.Attributes.GetLong("lastPlayerMs", -1) ?? -1;

        /// <summary>What one flute call did to one animal: how long it took, and whether vanilla moved the animal to its owner.</summary>
        class RecallRun
        {
            public double Seconds, BiggestStep;
            public bool Started, Stuck, StuckBeforeJump;
            public bool Teleported => BiggestStep > 5;
        }

        /// <summary>
        /// Watches one animal in every tick. Vanilla sets the recall task's 'stuck' flag and may teleport and end the
        /// task within one tick, and the flag keeps its value until the task starts again, so it is read once the
        /// recall has started and before the jump test.
        /// </summary>
        long WatchRecall(Entity e, RecallRun run)
        {
            Vec3d last = e.Pos.XYZ;
            return sapi.Event.RegisterGameTickListener(dt =>
            {
                run.Started |= Recalling(e);
                if (run.Started) run.Stuck |= (bool)Field(RecallTask(e), "stuck");
                double step = e.Pos.XYZ.DistanceTo(last);
                if (step > 5 && run.BiggestStep <= 5) run.StuckBeforeJump = run.Stuck;
                run.BiggestStep = Math.Max(run.BiggestStep, step);
                last = e.Pos.XYZ;
            }, 30);
        }

        IEnumerable<Wait> TimedRecall(Bot a, Entity animal, int fluteSlot, RecallRun run)
        {
            foreach (var w in Hold(a, fluteSlot)) yield return w;
            long watch = WatchRecall(animal, run);
            long t0 = sapi.World.ElapsedMilliseconds;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.Until_(() => animal.Pos.DistanceTo(a.Entity.Pos) < 6, 120000);
            run.Seconds = (sapi.World.ElapsedMilliseconds - t0) / 1000.0;
            sapi.Event.UnregisterGameTickListener(watch);
        }

        IEnumerator<Wait> Scenario_recall()
        {
            var a = Join("WttA"); var b = Join("WttB");
            foreach (var w in JoinSurvival(a, b)) yield return w;
            if (!a.Playing || !b.Playing) yield break;

            // a camp that is not inside the always-loaded spawn area
            Vec3d camp = Ground(Spawnpoint.X + 600, Spawnpoint.Z);
            foreach (var w in MoveTo(a, camp)) yield return w;
            foreach (var w in MoveTo(b, Ground(camp.X + 2, camp.Z + 2))) yield return w;
            yield return Wait.Until_(() => sapi.WorldManager.GetChunk((int)camp.X / 32, 0, (int)camp.Z / 32) != null, 15000);

            Vec3d elkPen = Ground(camp.X + 5, camp.Z + 3), dogPen = Ground(camp.X + 5, camp.Z - 3);
            Entity elk = Spawn("game:tameddeer-elk-male-adult", elkPen, "elk");
            Entity dog = Spawn("wolftaming:dog-shepherd-male", dogPen, "dog");
            foreach (var w in WaitForBoxes(elk)) yield return w;
            foreach (var w in WaitForBoxes(dog)) yield return w;
            foreach (var w in Equip(a, elk, Medallion, "FaceAP")) yield return w;
            foreach (var w in Equip(a, dog, Collar1, "CollarAP")) yield return w;
            Check("A owns an elk (medallion) and a dog (collar)", Record(a, ElkGroup)?.EntityId == elk.EntityId && Record(a, DogGroup)?.EntityId == dog.EntityId);
            int elkFlute = Give(a, ElkFlute), dogFlute = Give(a, DogFlute);

            // Test staging: a collared dog walks after its owner on its own (that is the 'follow' scenario).
            // To compare the flute recall with the elk's in isolation, ordinary following is held back here
            // through the task manager's public veto event. Nothing else about the dog is changed.
            Tasks(dog).OnShouldExecuteTask += t => t.GetType().Name != "AiTaskDogFollowOwner";

            // ---------------------------------------------------------------- configuration and conditions
            var es = RecallSettings(elk); var ds = RecallSettings(dog);
            Note("recallSettingsElk", es);
            Note("recallSettingsDog", ds);
            Note("recallJsonElk", TaskConfig(elk, "cometoowner")?.ToString());
            Note("recallJsonDog", TaskConfig(dog, "cometoowner")?.ToString());
            var differing = es.Keys.Where(k => es[k] != ds[k]).ToArray();
            Check("dog recall task is the vanilla class with the elk's settings (class, priority, slot, speed, ranges, teleport rules)", differing.Length == 0, "differs: " + string.Join(",", differing));
            Check("dog flute is the vanilla flute class pointed at the dog group",
                sapi.World.GetItem(new AssetLocation(DogFlute)) is ItemFlute && (string)Field(sapi.World.GetItem(new AssetLocation(DogFlute)), "GroupCode") == DogGroup
                && (string)Field(sapi.World.GetItem(new AssetLocation(ElkFlute)), "GroupCode") == ElkGroup);
            Check("elk has no follow task, dog follow task never teleports",
                !Tasks(elk).AllTasks.Any(t => t.GetType().Name == "AiTaskDogFollowOwner")
                && Tasks(dog).AllTasks.Where(t => t.GetType().Name == "AiTaskDogFollowOwner").All(t => !(bool)Field(t, "allowTeleport") && (int)Field(t, "allowTeleportCount") == 0));

            // ---------------------------------------------------------------- clear path; each flute calls only its own animal
            Vec3d spot = Ground(camp.X + 65, camp.Z);
            foreach (var w in MoveTo(a, spot)) yield return w;
            yield return Wait.Ms(3000);
            Check("before any flute is played both animals are 60 blocks away and not being recalled", dog.Pos.DistanceTo(a.Entity.Pos) > 50 && elk.Pos.DistanceTo(a.Entity.Pos) > 50 && !Recalling(dog) && !Recalling(elk), dog.Pos.DistanceTo(a.Entity.Pos).ToString("0.0"));

            var elkRun = new RecallRun(); var dogRun = new RecallRun();
            foreach (var w in Hold(a, elkFlute)) yield return w;
            long watch = WatchRecall(elk, elkRun);
            long t0 = sapi.World.ElapsedMilliseconds;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("bone flute starts the elk's recall", () => Recalling(elk), 3000);
            yield return Wait.Ms(3000);
            Check("bone flute does not call the dog", !Recalling(dog) && dog.Pos.DistanceTo(dogPen) < 20, "dog moved " + dog.Pos.DistanceTo(dogPen).ToString("0.0"));
            yield return Wait.For("elk reaches its owner over a clear path", () => elk.Pos.DistanceTo(a.Entity.Pos) < 6, 120000);
            elkRun.Seconds = (sapi.World.ElapsedMilliseconds - t0) / 1000.0;
            sapi.Event.UnregisterGameTickListener(watch);

            foreach (var w in Hold(a, dogFlute)) yield return w;
            watch = WatchRecall(dog, dogRun);
            t0 = sapi.World.ElapsedMilliseconds;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("dog bone flute starts the dog's recall", () => Recalling(dog), 3000);
            // cooldown: a second use right away is ignored exactly like on the vanilla flute
            long stamp = FluteStamp(a, dogFlute);
            foreach (var w in UseHeldItem(a)) yield return w;
            Check("dog flute has the vanilla 4 second cooldown", FluteStamp(a, dogFlute) == stamp && stamp > 0, stamp.ToString());
            yield return Wait.For("dog reaches its owner over a clear path", () => dog.Pos.DistanceTo(a.Entity.Pos) < 6, 120000);
            dogRun.Seconds = (sapi.World.ElapsedMilliseconds - t0) / 1000.0;
            sapi.Event.UnregisterGameTickListener(watch);

            // Vanilla moves a called animal to its owner once its path reports 'stuck', and that also happens now and
            // then on open ground. Such a round says nothing about the walking pace, so the timing is taken again
            // (at most twice) until both animals walked the whole way.
            var rounds = new List<object>();
            bool movedOnlyWhenStuck = true;
            for (int round = 1; ; round++)
            {
                rounds.Add(new { round, elkSeconds = elkRun.Seconds, elkTeleported = elkRun.Teleported, elkPathReportedStuck = elkRun.Stuck, dogSeconds = dogRun.Seconds, dogTeleported = dogRun.Teleported, dogPathReportedStuck = dogRun.Stuck });
                movedOnlyWhenStuck &= (!elkRun.Teleported || elkRun.StuckBeforeJump) && (!dogRun.Teleported || dogRun.StuckBeforeJump);
                if ((!elkRun.Teleported && !dogRun.Teleported) || round == 3) break;
                ResetRecall(elk, elkPen); ResetRecall(dog, dogPen);
                yield return Wait.Ms(5000);
                elkRun = new RecallRun(); dogRun = new RecallRun();
                foreach (var w in TimedRecall(a, elk, elkFlute, elkRun)) yield return w;
                foreach (var w in TimedRecall(a, dog, dogFlute, dogRun)) yield return w;
            }
            double elkClearSeconds = elkRun.Seconds, dogClearSeconds = dogRun.Seconds;
            Note("clearPath60Blocks", new { elkSeconds = elkClearSeconds, dogSeconds = dogClearSeconds, bothWalked = !elkRun.Teleported && !dogRun.Teleported, rounds });
            Check("clear path: an animal is only moved to its owner after its path reported 'stuck' (the vanilla condition), elk and dog alike", movedOnlyWhenStuck);
            Check("dog and elk take a similar time when both walk the same clear path",
                !elkRun.Teleported && !dogRun.Teleported && dogClearSeconds < elkClearSeconds * 1.6 + 5 && elkClearSeconds < dogClearSeconds * 1.6 + 5,
                elkClearSeconds.ToString("0.0") + " s vs " + dogClearSeconds.ToString("0.0") + " s, timing round " + rounds.Count);

            // second round, the other way around: the dog flute must not call the elk
            ResetRecall(elk, elkPen); ResetRecall(dog, dogPen);
            yield return Wait.Ms(5000);
            Check("back in the pen, neither animal moves on its own", !Recalling(elk) && !Recalling(dog) && dog.Pos.DistanceTo(dogPen) < 12 && elk.Pos.DistanceTo(elkPen) < 12 && dog.Pos.DistanceTo(a.Entity.Pos) > 50);
            foreach (var w in Hold(a, dogFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("dog bone flute calls the dog again", () => Recalling(dog), 3000);
            yield return Wait.Ms(4000);
            Check("dog bone flute does not call the elk", !Recalling(elk) && elk.Pos.DistanceTo(elkPen) < 12, "elk moved " + elk.Pos.DistanceTo(elkPen).ToString("0.0"));
            yield return Wait.Until_(() => dog.Pos.DistanceTo(a.Entity.Pos) < 6, 120000);

            // ---------------------------------------------------------------- obstacle: the owner stands inside a closed stone room
            ResetRecall(elk, elkPen); ResetRecall(dog, dogPen);
            Vec3d cell = Ground(camp.X + 65, camp.Z + 40);
            foreach (var w in MoveTo(a, cell)) yield return w;
            Block wall = sapi.World.GetBlock(new AssetLocation("game:rock-granite"));
            var placed = new List<BlockPos>();
            int cx = (int)cell.X, cy = (int)cell.Y, cz = (int)cell.Z;
            const int R = 6;
            for (int dx = -R; dx <= R; dx++) for (int dz = -R; dz <= R; dz++) for (int dy = 0; dy <= 4; dy++)
            {
                bool shell = Math.Abs(dx) == R || Math.Abs(dz) == R || dy == 4;
                if (!shell) continue;
                var bp = new BlockPos(cx + dx, cy + dy, cz + dz, 0);
                sapi.World.BlockAccessor.SetBlock(wall.Id, bp);
                placed.Add(bp);
            }
            yield return Wait.Ms(3000);
            var jumps = new Dictionary<string, double> { { "elk", 0 }, { "dog", 0 } };
            var minDist = new Dictionary<string, double> { { "elk", 9999 }, { "dog", 9999 } };
            var stuckBeforeJump = new Dictionary<string, bool> { { "elk", false }, { "dog", false } };
            var stuckSeen = new Dictionary<string, bool> { { "elk", false }, { "dog", false } };
            var started = new Dictionary<string, bool> { { "elk", false }, { "dog", false } };
            var lastPos = new Dictionary<string, Vec3d> { { "elk", elk.Pos.XYZ }, { "dog", dog.Pos.XYZ } };
            var animals = new Dictionary<string, Entity> { { "elk", elk }, { "dog", dog } };
            long listener = sapi.Event.RegisterGameTickListener(dt =>
            {
                foreach (var kv in animals)
                {
                    Entity e = kv.Value; string k = kv.Key;
                    // Vanilla sets the flag and may teleport and end the task within one tick, and the flag keeps its value
                    // until the task starts again. So it is read in every tick once the recall has started, before the jump test.
                    started[k] |= Recalling(e);
                    if (started[k]) stuckSeen[k] |= (bool)Field(RecallTask(e), "stuck");
                    double step = e.Pos.XYZ.DistanceTo(lastPos[k]);
                    if (step > 5 && jumps[k] <= 5) stuckBeforeJump[k] = stuckSeen[k];
                    jumps[k] = Math.Max(jumps[k], step);
                    lastPos[k] = e.Pos.XYZ;
                    minDist[k] = Math.Min(minDist[k], e.Pos.DistanceTo(a.Entity.Pos));
                }
            }, 30);
            foreach (var w in Hold(a, elkFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            foreach (var w in Hold(a, dogFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.Until_(() => started["elk"] && started["dog"], 3000);
            Check("walled-in owner: both recalls start", started["elk"] && started["dog"]);
            yield return Wait.Until_(() => minDist["elk"] < 5 && minDist["dog"] < 5, 75000);
            yield return Wait.Ms(1500);
            sapi.Event.UnregisterGameTickListener(listener);
            Note("obstacle", new
            {
                room = "13x13 stone room, 4 high, owner in the middle, animals 77 blocks away outside",
                elk = new { closest = minDist["elk"], biggestStep = jumps["elk"], teleported = jumps["elk"] > 5, pathReportedStuck = stuckSeen["elk"] },
                dog = new { closest = minDist["dog"], biggestStep = jumps["dog"], teleported = jumps["dog"] > 5, pathReportedStuck = stuckSeen["dog"] }
            });
            Check("walled-in owner: an animal is only teleported after its path reported 'stuck' (the vanilla condition), elk and dog alike",
                (jumps["elk"] <= 5 || stuckBeforeJump["elk"]) && (jumps["dog"] <= 5 || stuckBeforeJump["dog"]),
                "elk teleported=" + (jumps["elk"] > 5) + " stuck=" + stuckSeen["elk"] + "; dog teleported=" + (jumps["dog"] > 5) + " stuck=" + stuckSeen["dog"]);
            Check("walled-in owner: an animal whose path never reported 'stuck' was not teleported",
                (stuckSeen["elk"] || jumps["elk"] <= 5) && (stuckSeen["dog"] || jumps["dog"] <= 5));
            foreach (var bp in placed) sapi.World.BlockAccessor.SetBlock(0, bp);

            // ---------------------------------------------------------------- distance: beyond 200 blocks the animal is brought over
            ResetRecall(elk, elkPen); ResetRecall(dog, dogPen);
            Vec3d far300 = Ground(camp.X + 300, camp.Z);
            foreach (var w in MoveTo(a, far300)) yield return w;
            yield return Wait.Ms(3000);
            Check("animals stay loaded at camp next to the second player", sapi.World.GetEntityById(elk.EntityId) != null && sapi.World.GetEntityById(dog.EntityId) != null && dog.Pos.DistanceTo(a.Entity.Pos) > 250 && !Recalling(dog) && !Recalling(elk));
            foreach (var w in Hold(a, elkFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            foreach (var w in Hold(a, dogFlute)) yield return w;
            t0 = sapi.World.ElapsedMilliseconds;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("290 blocks away: the elk is brought to its owner", () => elk.Pos.DistanceTo(a.Entity.Pos) < 12, 90000);
            yield return Wait.For("290 blocks away: the dog is brought to its owner", () => dog.Pos.DistanceTo(a.Entity.Pos) < 12, 90000);
            Note("beyond200", new { seconds = (sapi.World.ElapsedMilliseconds - t0) / 1000.0, elkDist = elk.Pos.DistanceTo(a.Entity.Pos), dogDist = dog.Pos.DistanceTo(a.Entity.Pos) });

            // ---------------------------------------------------------------- distance: beyond 1000 blocks nothing happens
            yield return Wait.Ms(1000);
            ResetRecall(elk, elkPen); ResetRecall(dog, dogPen);
            yield return Wait.Until_(() => elk.Pos.DistanceTo(elkPen) < 3 && dog.Pos.DistanceTo(dogPen) < 3, 10000);
            Vec3d far1100 = Ground(camp.X + 1100, camp.Z);
            foreach (var w in MoveTo(a, far1100)) yield return w;
            yield return Wait.Ms(3000);
            bool stillLoaded = sapi.World.GetEntityById(elk.EntityId) != null && sapi.World.GetEntityById(dog.EntityId) != null;
            Vec3d elkBefore = elk.Pos.XYZ, dogBefore = dog.Pos.XYZ;
            double ownerDist = dog.Pos.DistanceTo(a.Entity.Pos);
            long elkStamp = FluteStamp(a, elkFlute), dogStamp = FluteStamp(a, dogFlute);
            foreach (var w in Hold(a, elkFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            foreach (var w in Hold(a, dogFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.Ms(8000);
            Check("beyond 1000 blocks both flutes were played (cooldown stamp set)", FluteStamp(a, elkFlute) != elkStamp && FluteStamp(a, dogFlute) != dogStamp);
            Check("beyond 1000 blocks neither flute does anything (animals loaded, tasks not started)",
                stillLoaded && ownerDist > 1000 && !Recalling(elk) && !Recalling(dog) && elk.Pos.XYZ.DistanceTo(elkBefore) < 8 && dog.Pos.XYZ.DistanceTo(dogBefore) < 8,
                "loaded=" + stillLoaded + " ownerDist=" + ownerDist.ToString("0") + " elkMoved=" + elk.Pos.XYZ.DistanceTo(elkBefore).ToString("0.0") + " dogMoved=" + dog.Pos.XYZ.DistanceTo(dogBefore).ToString("0.0"));

            // ---------------------------------------------------------------- taking the collar off ends a call that is under way
            ResetRecall(elk, elkPen); ResetRecall(dog, dogPen);
            foreach (var w in MoveTo(a, Ground(dogPen.X + 12, dogPen.Z))) yield return w;
            yield return Wait.Ms(3000);
            foreach (var w in Hold(a, dogFlute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.Until_(() => Recalling(dog), 3000);
            bool wasRecalling = Recalling(dog);
            // the collar slot can be reached from here, so the collar comes off while the dog is still on its way
            foreach (var w in HoldEmpty(a)) yield return w;
            foreach (var w in CtrlClick(a, dog, "CollarAP")) yield return w;
            Check("taking the collar off stops the recall at once", wasRecalling && OwnerUid(dog) == null && !Recalling(dog) && Record(a, DogGroup) == null);
            // A dog without owner may wander, so what is checked is the call itself: it never runs again, and the
            // dog is not moved to the player (no teleport allowance left, no jump).
            Vec3d whereReleased = dog.Pos.XYZ;
            var afterRelease = new RecallRun();
            long releaseWatch = WatchRecall(dog, afterRelease);
            yield return Wait.Ms(5000);
            sapi.Event.UnregisterGameTickListener(releaseWatch);
            Check("the released dog does not keep coming to its former owner", !afterRelease.Started && !afterRelease.Teleported && RecallTask(dog).allowTeleportCount == 0,
                "recall ran again: " + afterRelease.Started + ", biggest step " + afterRelease.BiggestStep.ToString("0.00") + ", moved " + dog.Pos.XYZ.DistanceTo(whereReleased).ToString("0.0"));
            foreach (var w in Equip(a, dog, Collar1, "CollarAP")) yield return w;
            Check("the owner claims the dog again for the remaining checks", OwnerUid(dog) == a.Uid);
            ClearHotbar(a);
            elkFlute = Give(a, ElkFlute); dogFlute = Give(a, DogFlute);
            foreach (var w in MoveTo(a, spot)) yield return w;

            // ---------------------------------------------------------------- unloaded animals: nothing happens, nothing breaks
            if (elk.Alive && dog.Alive)
            {
                long elkId = elk.EntityId, dogId = dog.EntityId;
                foreach (var w in MoveTo(a, far300)) yield return w;
                foreach (var w in MoveTo(b, Ground(far300.X + 2, far300.Z + 2))) yield return w;
                yield return Wait.For("with nobody at camp, elk and dog are unloaded", () => sapi.World.GetEntityById(elkId) == null && sapi.World.GetEntityById(dogId) == null, 90000);
                foreach (var w in Hold(a, elkFlute)) yield return w;
                foreach (var w in UseHeldItem(a)) yield return w;
                foreach (var w in Hold(a, dogFlute)) yield return w;
                foreach (var w in UseHeldItem(a)) yield return w;
                yield return Wait.Ms(6000);
                Check("flutes on unloaded animals: nothing arrives, nobody is kicked, ownership intact",
                    a.Playing && sapi.World.GetEntityById(elkId) == null && sapi.World.GetEntityById(dogId) == null
                    && Record(a, ElkGroup)?.EntityId == elkId && Record(a, DogGroup)?.EntityId == dogId
                    && sapi.World.GetEntitiesAround(a.Entity.Pos.XYZ, 30, 30, e => e.EntityId == elkId || e.EntityId == dogId).Length == 0);
                yield return Wait.Ms(4000);
                foreach (var w in MoveTo(a, camp)) yield return w;
                Entity elk2 = null, dog2 = null;
                yield return Wait.For("back at camp both animals load again, still owned", () =>
                    (elk2 = sapi.World.GetEntityById(elkId)) != null && (dog2 = sapi.World.GetEntityById(dogId)) != null && OwnerUid(elk2) == a.Uid && OwnerUid(dog2) == a.Uid, 40000);

                // ------------------------------------------------------------ death: where the dog differs from the elk on purpose
                if (elk2 != null && dog2 != null)
                {
                    yield return Wait.Ms(1500);
                    foreach (Entity e in new[] { elk2, dog2 })
                    {
                        e.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Injury }, 9999);
                    }
                    yield return Wait.Ms(600);
                    Note("lethalDamage", new { elkAlive = elk2.Alive, elkHealthState = elk2.WatchedAttributes.GetInt("healthState"), dogAlive = dog2.Alive, dogHealthState = dog2.WatchedAttributes.GetInt("healthState") });
                    Check("lethal damage: the dog is dead at once and its owner is free again", !dog2.Alive && Record(a, DogGroup) == null);
                    Check("for comparison, the vanilla elk goes down mortally wounded instead of dying", elk2.Alive && elk2.WatchedAttributes.GetInt("healthState") != 0);
                    foreach (var w in Hold(a, dogFlute)) yield return w;
                    foreach (var w in UseHeldItem(a)) yield return w;
                    yield return Wait.Ms(2000);
                    Check("playing the flute after the dog died does nothing and breaks nothing", a.Playing && !Recalling(dog2));
                }
            }

            foreach (var w in LeaveAll()) yield return w;
        }

        static bool HoldFollow(IAiTask t) => t.GetType().Name != "AiTaskDogFollowOwner";

        /// <summary>Ordinary travel: the dog follows its owner on foot, without teleports, and only its owner.</summary>
        IEnumerator<Wait> Scenario_follow()
        {
            var a = Join("WttA"); var b = Join("WttB");
            foreach (var w in JoinSurvival(a, b)) yield return w;
            if (!a.Playing || !b.Playing) yield break;

            Vec3d home = Ground(Spawnpoint.X + 6, Spawnpoint.Z + 6);
            foreach (var w in MoveTo(a, home)) yield return w;
            foreach (var w in MoveTo(b, Ground(home.X, home.Z + 3))) yield return w;
            Entity dog = Spawn("wolftaming:dog-hunting-male", Ground(home.X + 3, home.Z), "followdog");
            foreach (var w in WaitForBoxes(dog)) yield return w;

            // unclaimed: no following
            for (int i = 1; i <= 30; i++) { a.SendPosition(home.X + i, home.Y, home.Z); yield return Wait.Ms(120); }
            yield return Wait.Ms(4000);
            Check("an unclaimed dog does not follow anyone", !TaskActive(dog, "AiTaskDogFollowOwner") && dog.Pos.DistanceTo(a.Entity.Pos) > 15, dog.Pos.DistanceTo(a.Entity.Pos).ToString("0.0"));
            foreach (var w in MoveTo(a, home)) yield return w;

            foreach (var w in Equip(a, dog, Collar1, "CollarAP")) yield return w;
            Check("A collars the dog", OwnerUid(dog) == a.Uid);

            double biggestStep = 0, farthest = 0; Vec3d last = dog.Pos.XYZ;
            bool recallSeen = false;
            long listener = sapi.Event.RegisterGameTickListener(dt =>
            {
                biggestStep = Math.Max(biggestStep, dog.Pos.XYZ.DistanceTo(last)); last = dog.Pos.XYZ;
                farthest = Math.Max(farthest, dog.Pos.DistanceTo(a.Entity.Pos));
                recallSeen |= Recalling(dog);
            }, 50);

            // walk 80 blocks at walking pace (4 blocks per second), then turn a corner and walk 40 more
            for (int i = 1; i <= 80; i++) { a.SendPosition(home.X + i, home.Y, home.Z); yield return Wait.Ms(250); }
            for (int i = 1; i <= 40; i++) { a.SendPosition(home.X + 80, home.Y, home.Z + i); yield return Wait.Ms(250); }
            yield return Wait.For("after a 120 block walk the dog is back at its owner's side", () => dog.Pos.DistanceTo(a.Entity.Pos) < 6, 30000);
            sapi.Event.UnregisterGameTickListener(listener);
            Note("follow", new { farthestBehind = farthest, biggestStepPerTick = biggestStep, recallTaskUsed = recallSeen, dogSpeedTask = "dogfollowowner" });
            Check("the dog kept up while travelling (never more than 40 blocks behind)", farthest < 40, farthest.ToString("0.0"));
            Check("following never teleports and never uses the flute recall task", biggestStep < 3 && !recallSeen, "biggest step " + biggestStep.ToString("0.00"));

            // the owner gets far ahead (faster than the dog can run): the dog still catches up on foot
            biggestStep = 0; last = dog.Pos.XYZ; recallSeen = false;
            listener = sapi.Event.RegisterGameTickListener(dt =>
            {
                biggestStep = Math.Max(biggestStep, dog.Pos.XYZ.DistanceTo(last)); last = dog.Pos.XYZ;
                recallSeen |= Recalling(dog);
            }, 50);
            Vec3d ahead = Ground(a.Entity.Pos.X + 75, a.Entity.Pos.Z);
            foreach (var w in MoveTo(a, ahead)) yield return w;
            double gap = dog.Pos.DistanceTo(a.Entity.Pos);
            yield return Wait.For("owner 75 blocks ahead: the dog catches up on foot", () => dog.Pos.DistanceTo(a.Entity.Pos) < 6, 60000);
            sapi.Event.UnregisterGameTickListener(listener);
            Check("catching up from 75 blocks used no teleport and no recall", gap > 60 && biggestStep < 3 && !recallSeen, "gap " + gap.ToString("0.0") + ", biggest step " + biggestStep.ToString("0.00"));

            // it follows its owner, not somebody else
            Vec3d here = a.Entity.Pos.XYZ;
            foreach (var w in MoveTo(b, new Vec3d(here.X + 2, here.Y, here.Z))) yield return w;
            for (int i = 1; i <= 30; i++) { b.SendPosition(here.X + 2, here.Y, here.Z + i); yield return Wait.Ms(150); }
            yield return Wait.Ms(3000);
            Check("the dog stays with its owner when another player walks off", dog.Pos.DistanceTo(a.Entity.Pos) < 12 && dog.Pos.DistanceTo(b.Entity.Pos) > 15, "to owner " + dog.Pos.DistanceTo(a.Entity.Pos).ToString("0.0"));

            // ---------------------------------------------------------------- Stay and Follow from the flute's menu
            int stayFlute = Give(a, DogFlute);
            foreach (var w in Hold(a, stayFlute)) yield return w;
            Check("a newly collared dog is set to follow", Follows(dog));
            // Two more dogs right next to A's: one that nobody owns and one that wears B's collar.
            // Whatever A does with the flute must reach A's own collared dog and no other dog.
            Entity stray = Spawn("wolftaming:dog-hunting-female", Ground(dog.Pos.X + 2, dog.Pos.Z + 2), "stray");
            Entity bDog = Spawn("wolftaming:dog-wolf-male", Ground(dog.Pos.X - 2, dog.Pos.Z + 2), "bdog");
            foreach (var w in WaitForBoxes(bDog)) yield return w;
            foreach (var w in Equip(b, bDog, Collar2, "CollarAP")) yield return w;
            Check("B owns the second dog, the third has no owner", OwnerUid(bDog) == b.Uid && OwnerUid(stray) == null);
            int bStayFlute = Give(b, DogFlute);
            foreach (var w in Hold(b, bStayFlute)) yield return w;
            b.SetToolMode(ToolStay);
            yield return Wait.For("B tells their own dog to stay", () => !Follows(bDog), 3000);
            Check("B's flute did not make A's dog stay", Follows(dog));
            a.SetToolMode(3);
            yield return Wait.For("A sets a stance", () => Stance(dog) == 3, 3000);
            Check("A's stance choice changed only A's dog", Stance(bDog) == 1 && Stance(stray) == 1 && !stray.WatchedAttributes.HasAttribute(StanceAttr), "bDog " + Stance(bDog) + ", stray " + Stance(stray));
            a.SetToolMode(1);
            yield return Wait.Until_(() => Stance(dog) == 1, 3000);
            a.SetToolMode(ToolStay);
            yield return Wait.For("the owner tells the dog to stay", () => !Follows(dog), 3000);
            Check("the owner is told so", SawMessage(a, "stays here"));
            Check("A's Stay did not touch the dog nobody owns", Follows(stray) && !stray.WatchedAttributes.HasAttribute("wolftamingFollow"));
            Vec3d stayedAt = dog.Pos.XYZ, stayFrom = a.Entity.Pos.XYZ;
            double strayed = 0; bool followedWhileStaying = false, wanderedWhileStaying = false;
            listener = sapi.Event.RegisterGameTickListener(dt =>
            {
                strayed = Math.Max(strayed, dog.Pos.XYZ.DistanceTo(stayedAt));
                followedWhileStaying |= TaskActive(dog, "AiTaskDogFollowOwner");
                wanderedWhileStaying |= TaskActive(dog, "AiTaskWander");
            }, 50);
            for (int i = 1; i <= 40; i++) { a.SendPosition(stayFrom.X, stayFrom.Y, stayFrom.Z + i); yield return Wait.Ms(200); }
            yield return Wait.Ms(15000);
            sapi.Event.UnregisterGameTickListener(listener);
            Check("Stay: the dog neither follows its owner nor wanders off", !followedWhileStaying && !wanderedWhileStaying && strayed < 3 && dog.Pos.DistanceTo(a.Entity.Pos) > 30,
                "moved " + strayed.ToString("0.0") + " blocks in 23 s, owner " + dog.Pos.DistanceTo(a.Entity.Pos).ToString("0.0") + " blocks away");
            Vec3d bDogAt = bDog.Pos.XYZ;
            bool othersCalled = false;
            listener = sapi.Event.RegisterGameTickListener(dt => othersCalled |= Recalling(bDog) || Recalling(stray), 50);
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("Stay: the flute still calls the dog", () => Recalling(dog), 3000);
            yield return Wait.For("Stay: the called dog comes to its owner", () => dog.Pos.DistanceTo(a.Entity.Pos) < 6, 60000);
            sapi.Event.UnregisterGameTickListener(listener);
            Check("the flute called only A's own collared dog: B's dog and the ownerless dog did not come",
                !othersCalled && bDog.Pos.XYZ.DistanceTo(bDogAt) < 3 && bDog.Pos.DistanceTo(a.Entity.Pos) > 25 && stray.Pos.DistanceTo(a.Entity.Pos) > 15,
                "B's dog moved " + bDog.Pos.XYZ.DistanceTo(bDogAt).ToString("0.0") + ", ownerless dog is " + stray.Pos.DistanceTo(a.Entity.Pos).ToString("0.0") + " blocks from A");
            Check("Stay: it is still set to stay after the call", !Follows(dog));

            // once the call has been answered the owner walks off: a staying dog must not be pulled along by
            // the vanilla recall's automatic re-runs
            yield return Wait.Until_(() => !Recalling(dog), 20000);
            Vec3d arrivedAt = dog.Pos.XYZ, leaveFrom = a.Entity.Pos.XYZ;
            bool recalledAgain = false; double movedAfterCall = 0;
            listener = sapi.Event.RegisterGameTickListener(dt =>
            {
                recalledAgain |= Recalling(dog);
                movedAfterCall = Math.Max(movedAfterCall, dog.Pos.XYZ.DistanceTo(arrivedAt));
            }, 50);
            for (int i = 1; i <= 30; i++) { a.SendPosition(leaveFrom.X - i, leaveFrom.Y, leaveFrom.Z); yield return Wait.Ms(200); }
            yield return Wait.Ms(6000);
            sapi.Event.UnregisterGameTickListener(listener);
            Check("Stay: after answering a call the dog stays where it arrived instead of trailing its owner", !recalledAgain && movedAfterCall < 3 && dog.Pos.DistanceTo(a.Entity.Pos) > 20,
                "recalled again=" + recalledAgain + ", moved " + movedAfterCall.ToString("0.0") + " blocks");

            // Stay given while the dog is on its way from a call stops it there
            a.SetToolMode(ToolFollow);
            yield return Wait.Until_(() => Follows(dog), 3000);
            Tasks(dog).OnShouldExecuteTask += HoldFollow;      // staging: only the flute moves the dog in this step
            foreach (var w in MoveTo(a, Ground(dog.Pos.X - 32, dog.Pos.Z))) yield return w;
            yield return Wait.Ms(500);
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.Until_(() => Recalling(dog), 3000);
            bool onItsWay = Recalling(dog) && dog.Pos.DistanceTo(a.Entity.Pos) > 15;
            a.SetToolMode(ToolStay);
            yield return Wait.For("Stay given during a call stops the dog on its way", () => onItsWay && !Follows(dog) && !Recalling(dog), 2000);
            Vec3d stoppedAt = dog.Pos.XYZ;
            yield return Wait.Ms(6000);
            Check("the dog stopped by Stay does not start coming again", !Recalling(dog) && dog.Pos.XYZ.DistanceTo(stoppedAt) < 3 && RecallTask(dog).allowTeleportCount == 0, "moved " + dog.Pos.XYZ.DistanceTo(stoppedAt).ToString("0.0"));
            Tasks(dog).OnShouldExecuteTask -= HoldFollow;

            a.SetToolMode(ToolFollow);
            yield return Wait.For("the owner tells the dog to follow again", () => Follows(dog), 3000);
            Vec3d againFrom = a.Entity.Pos.XYZ;
            for (int i = 1; i <= 40; i++) { a.SendPosition(againFrom.X + i, againFrom.Y, againFrom.Z); yield return Wait.Ms(250); }
            yield return Wait.For("Follow: the dog comes along again", () => dog.Pos.DistanceTo(a.Entity.Pos) < 8, 30000);
            ClearHotbar(a); ClearHotbar(b);

            // a flute call must not leave the dog stuck in the slow recall once it has arrived
            int flute = Give(a, DogFlute);
            Vec3d callFrom = Ground(a.Entity.Pos.X - 30, a.Entity.Pos.Z + 20);
            Tasks(dog).OnShouldExecuteTask += HoldFollow;
            foreach (var w in MoveTo(a, callFrom)) yield return w;
            foreach (var w in Hold(a, flute)) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.For("flute call from 36 blocks starts the recall", () => Recalling(dog), 3000);
            yield return Wait.For("the called dog arrives", () => dog.Pos.DistanceTo(a.Entity.Pos) < 5 && !Recalling(dog), 60000);
            Tasks(dog).OnShouldExecuteTask -= HoldFollow;
            bool recallAgain = false; bool followSeen = false; farthest = 0;
            listener = sapi.Event.RegisterGameTickListener(dt =>
            {
                recallAgain |= Recalling(dog); followSeen |= TaskActive(dog, "AiTaskDogFollowOwner");
                farthest = Math.Max(farthest, dog.Pos.DistanceTo(a.Entity.Pos));
            }, 50);
            Vec3d walkFrom = a.Entity.Pos.XYZ;
            for (int i = 1; i <= 60; i++) { a.SendPosition(walkFrom.X + i, walkFrom.Y, walkFrom.Z); yield return Wait.Ms(250); }
            yield return Wait.Ms(1500);
            sapi.Event.UnregisterGameTickListener(listener);
            Check("walking on right after the dog arrived: it follows at its normal pace, the recall does not start again", !recallAgain && followSeen && farthest < 25 && dog.Pos.DistanceTo(a.Entity.Pos) < 12,
                "recallAgain=" + recallAgain + " followSeen=" + followSeen + " farthest=" + farthest.ToString("0.0"));

            // collar off: following and command access end
            foreach (var w in Strip(a, dog, "CollarAP")) yield return w;
            Check("collar removed, dog released", OwnerUid(dog) == null);
            Vec3d from = a.Entity.Pos.XYZ;
            for (int i = 1; i <= 35; i++) { a.SendPosition(from.X, from.Y, from.Z - i); yield return Wait.Ms(150); }
            yield return Wait.Ms(4000);
            Check("a released dog no longer follows", dog.Pos.DistanceTo(a.Entity.Pos) > 18 && !TaskActive(dog, "AiTaskDogFollowOwner"), dog.Pos.DistanceTo(a.Entity.Pos).ToString("0.0"));
            foreach (var w in Hold(a, flute)) yield return w;
            a.SetToolMode(3);
            foreach (var w in UseHeldItem(a)) yield return w;
            yield return Wait.Ms(3000);
            Check("a released dog no longer takes commands or calls", Stance(dog) == 1 && !Recalling(dog) && SawMessage(a, "wolftaming-nodog"), "stance " + Stance(dog));

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
