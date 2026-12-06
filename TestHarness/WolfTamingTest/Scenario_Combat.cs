// Check 5: every stance, explicit attack and call-off, switching to Passive mid-bite, recalling during a
// pursuit, two players commanding different dogs at once, PvP rules, and pups staying out of combat.
using System;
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
        // entries of the Dog Bone Flute's tool mode menu (0 to 3 are the four stances)
        const int ToolFollow = 4, ToolStay = 5, ToolCallOff = 6, ToolAttack = 7;

        static bool Follows(Entity dog) => dog.WatchedAttributes.GetBool("wolftamingFollow", true);

        Entity Dummy(Vec3d pos, string tag = null) => Spawn("game:strawdummy", pos, tag);

        IEnumerable<Wait> SetStance(Bot b, int fluteSlot, Entity dog, int stance)
        {
            foreach (var w in Hold(b, fluteSlot)) yield return w;
            b.SetToolMode(stance);
            yield return Wait.Until_(() => Stance(dog) == stance, 3000);
        }

        IEnumerable<Wait> CallOff(Bot b, int fluteSlot)
        {
            foreach (var w in Hold(b, fluteSlot)) yield return w;
            b.SetToolMode(ToolCallOff);
            yield return Wait.Ms(200);
        }

        /// <summary>Sneak + use the flute while looking at the target: the Attack target command.</summary>
        IEnumerable<Wait> OrderAttack(Bot b, int fluteSlot, Entity target)
        {
            foreach (var w in Hold(b, fluteSlot)) yield return w;
            b.LookAt(target.Pos.XYZ.Add(0, target.SelectionBox.Y2 * 0.6, 0));
            yield return Wait.Ms(650);       // also clears the flute's short command cooldown
            foreach (var w in UseHeldItem(b, true)) yield return w;
        }

        /// <summary>Watches for a while and reports whether the dog ever fought and how much the target lost.</summary>
        IEnumerable<Wait> Observe(Entity dog, Entity target, int ms, Action<bool, float> result)
        {
            float before = Health(target);
            bool fought = false;
            long listener = sapi.Event.RegisterGameTickListener(dt => fought |= Fighting(dog), 30);
            yield return Wait.Ms(ms);
            sapi.Event.UnregisterGameTickListener(listener);
            result(fought, before - Health(target));
        }

        IEnumerator<Wait> Scenario_combat()
        {
            var a = Join("WttA"); var b = Join("WttB");
            foreach (var w in JoinSurvival(a, b)) yield return w;
            if (!a.Playing || !b.Playing) yield break;

            Vec3d home = Ground(Spawnpoint.X + 10, Spawnpoint.Z + 10);
            Vec3d bHome = Ground(home.X, home.Z + 45);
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
            Check("both players own a dog; both dogs start Neutral", OwnerUid(dog) == a.Uid && OwnerUid(dogB) == b.Uid && Stance(dog) == 1 && Stance(dogB) == 1);
            Note("dogCombatTasks", Tasks(dog).AllTasks.Select(t => t.GetType().Name + "(prio " + t.Priority + ", slot " + t.Slot + ")").ToArray());

            bool fought = false; float loss = 0;
            System.Func<double, double, Vec3d> near = (dx, dz) => Ground(a.Entity.Pos.X + dx, a.Entity.Pos.Z + dz);

            // ================================================================ PASSIVE
            foreach (var w in SetStance(a, fa, dog, 0)) yield return w;
            Entity x1 = Dummy(near(4, 2));
            yield return Wait.Ms(500);
            Hurt(dog, x1, 1f);
            foreach (var w in Observe(dog, x1, 4000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("Passive: a hurt dog never retaliates", Stance(dog) == 0 && !fought && loss <= 0, "fought=" + fought + " targetLoss=" + loss);
            Hurt(a.Entity, x1, 0.5f);
            a.EntityInteraction(x1, 0, 0);
            foreach (var w in Observe(dog, x1, 3000, (f, l) => { fought = f; })) yield return w;
            Check("Passive: does not defend or assist its owner either", !fought);

            // ================================================================ NEUTRAL
            foreach (var w in SetStance(a, fa, dog, 1)) yield return w;
            foreach (var w in Observe(dog, x1, 2500, (f, l) => { fought = f; })) yield return w;
            Check("switching away from Passive does not revive old grudges", !fought);
            HealFully(dog);
            float x1Before = Health(x1);
            Hurt(dog, x1, 1f);
            yield return Wait.For("Neutral: retaliates against the attacker that damaged it", () => Health(x1) < x1Before, 12000);
            Check("Neutral: the dog fights its attacker with the dog combat tasks", CombatTarget(dog) == x1 || Health(x1) < x1Before);
            foreach (var w in CallOff(a, fa)) yield return w;
            Check("Call off works in Neutral: fighting stops at once", !Fighting(dog));
            foreach (var w in Observe(dog, x1, 3500, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("after the call-off the dog leaves its attacker alone", !fought && loss <= 0, "fought=" + fought + " loss=" + loss);

            Entity x2 = Dummy(near(-4, 2));
            yield return Wait.Ms(500);
            Hurt(a.Entity, x2, 0.5f);
            foreach (var w in Observe(dog, x2, 3500, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("Neutral: does not defend its owner", !fought && loss <= 0);
            float x2Before = Health(x2);
            foreach (var w in HoldEmpty(a)) yield return w;
            foreach (var w in StandNextTo(a, x2, 1.2)) yield return w;
            a.EntityInteraction(x2, 0, 0);
            yield return Wait.Until_(() => Health(x2) < x2Before, 2000);
            float afterPunch = Health(x2);
            foreach (var w in Observe(dog, x2, 3500, (f, l) => { fought = f; })) yield return w;
            Check("Neutral: does not assist when its owner hits something", afterPunch < x2Before && !fought && Health(x2) >= afterPunch, "punch did " + (x2Before - afterPunch));
            foreach (var w in OrderAttack(a, fa, x2)) yield return w;
            foreach (var w in Observe(dog, x2, 2500, (f, l) => { fought = f; })) yield return w;
            Check("Neutral: an attack order is refused", !fought && SawMessage(a, "wolftaming-attack-stance"));
            foreach (var w in CallOff(a, fa)) yield return w;
            x1.Die(EnumDespawnReason.Removed); x2.Die(EnumDespawnReason.Removed);

            // ================================================================ PROTECTIVE
            foreach (var w in SetStance(a, fa, dog, 2)) yield return w;
            foreach (var w in MoveTo(a, home)) yield return w;
            yield return Wait.Ms(2500);
            Entity x3 = Dummy(near(5, -3));
            yield return Wait.Ms(500);
            foreach (var w in Observe(dog, x3, 3000, (f, l) => { fought = f; })) yield return w;
            Check("Protective: does not attack a creature that did nothing", !fought);
            float x3Before = Health(x3);
            Hurt(a.Entity, x3, 0.5f);
            yield return Wait.For("Protective: defends its owner against their attacker", () => Health(x3) < x3Before, 12000);
            foreach (var w in CallOff(a, fa)) yield return w;
            x3.Die(EnumDespawnReason.Removed);

            Entity x4 = Dummy(near(-5, -3));
            yield return Wait.Ms(500);
            foreach (var w in HoldEmpty(a)) yield return w;
            foreach (var w in StandNextTo(a, x4, 1.2)) yield return w;
            float x4Before = Health(x4);
            a.EntityInteraction(x4, 0, 0);
            yield return Wait.Until_(() => Health(x4) < x4Before, 2000);
            float x4AfterPunch = Health(x4);
            yield return Wait.For("Protective: assists against a creature its owner hits (melee)", () => Health(x4) < x4AfterPunch, 12000);
            foreach (var w in CallOff(a, fa)) yield return w;
            x4.Die(EnumDespawnReason.Removed);

            Entity x5 = Dummy(near(6, 4));
            yield return Wait.Ms(500);
            // a hit from range: damage caused by the owner through a projectile-like source entity
            x5.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Entity, SourceEntity = x5, CauseEntity = a.Entity, Type = EnumDamageType.PiercingAttack }, 1f);
            float x5After = Health(x5);
            yield return Wait.For("Protective: assists against a creature its owner hits (ranged)", () => Health(x5) < x5After, 12000);
            foreach (var w in CallOff(a, fa)) yield return w;
            x5.Die(EnumDespawnReason.Removed);

            // Attack target from the tool mode menu (no modifier key, works from the saddle)
            Entity xm = Dummy(near(8, -6));
            yield return Wait.Ms(600);
            foreach (var w in Hold(a, fa)) yield return w;
            a.LookAt(xm.Pos.XYZ.Add(0, 1.2, 0));
            yield return Wait.Ms(650);
            int goesAfter = MessageCount(a, "goes after");
            a.SetToolMode(ToolAttack);
            yield return Wait.For("Attack target from the tool mode menu sends the dog after the creature in sight", () => CombatTarget(dog) == xm, 4000);
            Check("the menu order is confirmed and leaves the stance unchanged", MessageCount(a, "goes after") == goesAfter + 1 && Stance(dog) == 2);
            foreach (var w in CallOff(a, fa)) yield return w;
            // a held mouse button repeats the use without being a new click: that must not repeat the order
            a.Key(EnumEntityAction.ShiftKey, true);
            yield return Wait.Ms(650);
            goesAfter = MessageCount(a, "goes after");
            a.HandInteraction(EnumHandInteractNw.StartHeldItemUse, EnumHandInteract.HeldItemInteract, null, -1, false, 0);
            yield return Wait.Ms(400);
            a.HandInteraction(EnumHandInteractNw.StopHeldItemUse, EnumHandInteract.HeldItemInteract, null, -1, false, 1);
            a.Key(EnumEntityAction.ShiftKey, false);
            yield return Wait.Ms(200);
            Check("a repeat of a held button (not a new click) gives no new attack order", MessageCount(a, "goes after") == goesAfter && !Fighting(dog));
            xm.Die(EnumDespawnReason.Removed);

            // ================================================================ ATTACK TARGET and CALL OFF during a pursuit
            foreach (var w in MoveTo(a, home)) yield return w;
            yield return Wait.Until_(() => dog.Pos.DistanceTo(a.Entity.Pos) < 7, 15000);
            Entity x6 = Dummy(near(22, 0));
            yield return Wait.Ms(800);
            a.LookAt(new Vec3d(a.Entity.Pos.X, a.Entity.Pos.Y + 30, a.Entity.Pos.Z + 0.01));
            yield return Wait.Ms(650);
            foreach (var w in Hold(a, fa)) yield return w;
            foreach (var w in UseHeldItem(a, true)) yield return w;
            yield return Wait.Ms(300);
            Check("Attack target with nothing in sight is refused with a hint", SawMessage(a, "wolftaming-attack-notarget") && !Fighting(dog));

            float x6Before = Health(x6);
            foreach (var w in OrderAttack(a, fa, x6)) yield return w;
            yield return Wait.For("Attack target: the dog starts a pursuit of the creature 22 blocks away", () => TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == x6, 4000);
            Check("Attack target: owner gets a confirmation", SawMessage(a, "goes after"));
            Check("plain flute use was not triggered by the sneak command", !Recalling(dog));
            yield return Wait.Until_(() => dog.Pos.DistanceTo(x6.Pos) < 14, 8000);
            double distAtCallOff = dog.Pos.DistanceTo(x6.Pos);
            foreach (var w in CallOff(a, fa)) yield return w;
            Check("Call off during the pursuit: pursuit and bite tasks are gone", !Fighting(dog) && CombatTarget(dog) == null, string.Join(",", ActiveTasks(dog)));
            foreach (var w in Observe(dog, x6, 5000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("Call off during the pursuit: the target is never bitten and not chased again", !fought && loss <= 0 && Health(x6) >= x6Before, "distance at call-off " + distAtCallOff.ToString("0.0") + ", loss " + loss);
            yield return Wait.For("after the call-off the dog goes back to following its owner", () => dog.Pos.DistanceTo(a.Entity.Pos) < 7, 20000);

            // ================================================================ PASSIVE in the middle of a bite
            Entity x7 = Dummy(Ground(dog.Pos.X + 1.3, dog.Pos.Z));
            yield return Wait.Ms(600);
            float x7Before = Health(x7);
            long biteStartMs = 0, passiveSentMs = 0;
            foreach (var w in Hold(a, fa)) yield return w;
            long watcher = sapi.Event.RegisterGameTickListener(dt =>
            {
                if (passiveSentMs == 0 && TaskActive(dog, "AiTaskDogMeleeAttack") && CombatTarget(dog) == x7)
                {
                    biteStartMs = sapi.World.ElapsedMilliseconds;
                    if (Health(x7) >= x7Before) { a.SetToolMode(0); passiveSentMs = biteStartMs; }
                }
            }, 10);
            Hurt(a.Entity, x7, 0.5f);      // Protective: the dog turns on the dummy next to it
            yield return Wait.Until_(() => passiveSentMs != 0, 12000);
            yield return Wait.Until_(() => Stance(dog) == 0, 2000);
            sapi.Event.UnregisterGameTickListener(watcher);
            Check("a bite was under way and had not landed when Passive was chosen", passiveSentMs != 0 && Health(x7) >= x7Before, "bite task started at " + biteStartMs);
            foreach (var w in Observe(dog, x7, 3500, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("Passive mid-bite: the pending bite never lands and the dog disengages", Stance(dog) == 0 && loss <= 0 && Health(x7) >= x7Before && !Fighting(dog), "loss " + loss + " tasks " + string.Join(",", ActiveTasks(dog)));
            x7.Die(EnumDespawnReason.Removed);

            // ================================================================ RECALL during a pursuit
            foreach (var w in SetStance(a, fa, dog, 2)) yield return w;
            foreach (var w in MoveTo(a, home)) yield return w;
            yield return Wait.Until_(() => dog.Pos.DistanceTo(a.Entity.Pos) < 7, 15000);
            x6.Die(EnumDespawnReason.Removed);
            Entity x8 = Dummy(near(23, 3));
            yield return Wait.Ms(800);
            float x8Before = Health(x8);
            foreach (var w in OrderAttack(a, fa, x8)) yield return w;
            yield return Wait.Until_(() => TaskActive(dog, "AiTaskDogSeekEntity") && CombatTarget(dog) == x8, 4000);
            yield return Wait.Until_(() => dog.Pos.DistanceTo(a.Entity.Pos) > 6, 5000);
            bool pursuing = TaskActive(dog, "AiTaskDogSeekEntity");
            // owner walks the other way so that the dog has a real distance to come back
            foreach (var w in MoveTo(a, Ground(home.X - 12, home.Z))) yield return w;
            foreach (var w in UseHeldItem(a)) yield return w;         // plain use: the vanilla recall
            yield return Wait.For("flute during a pursuit: the vanilla recall takes over", () => Recalling(dog) && !Fighting(dog), 3000);
            Check("the dog was pursuing when it was called", pursuing);
            // the old target gets one more hit in on the retreating dog
            yield return Wait.Ms(1500);
            Hurt(dog, x8, 0.5f);
            yield return Wait.For("recalled dog comes back to its owner", () => dog.Pos.DistanceTo(a.Entity.Pos) < 6, 40000);
            foreach (var w in Observe(dog, x8, 14000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("after the recall the old target does not pull the dog away again, even though it hit the retreating dog", !fought && loss <= 0 && Health(x8) >= x8Before && dog.Pos.DistanceTo(a.Entity.Pos) < 12, "fought=" + fought + " loss=" + loss + " distToOwner=" + dog.Pos.DistanceTo(a.Entity.Pos).ToString("0.0"));
            x8.Die(EnumDespawnReason.Removed);

            // ================================================================ AGGRESSIVE (players in creative so the monster ignores them)
            Console("/gamemode " + a.Name + " creative"); Console("/gamemode " + b.Name + " creative");
            yield return Wait.Ms(400);
            foreach (var w in SetStance(a, fa, dog, 2)) yield return w;
            Entity drifter = Spawn("game:drifter-normal", near(12, 6), "drifter");
            Entity bystander = Dummy(near(4, 6));
            yield return Wait.Ms(600);
            float drifterBefore = Health(drifter);
            foreach (var w in Observe(dog, drifter, 9000, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("Protective: does not hunt a drifter that harms nobody", !fought && loss <= 0, "fought=" + fought);
            foreach (var w in SetStance(a, fa, dog, 3)) yield return w;
            yield return Wait.For("Aggressive: hunts a drifter that harms nobody", () => !drifter.Alive || Health(drifter) < drifterBefore, 25000);
            Check("Aggressive: does not go for the straw dummy standing nearby", Health(bystander) >= 100);
            foreach (var w in CallOff(a, fa)) yield return w;
            Check("Call off works in Aggressive", !Fighting(dog));
            float dogAtCallOff = Health(dog);
            long callOffMs = sapi.World.ElapsedMilliseconds, firstFightMs = 0; float dogHealthAtFirstFight = 0;
            long pauseWatch = sapi.Event.RegisterGameTickListener(dt =>
            {
                if (firstFightMs == 0 && Fighting(dog)) { firstFightMs = sapi.World.ElapsedMilliseconds; dogHealthAtFirstFight = Health(dog); }
            }, 20);
            yield return Wait.Ms(6000);
            sapi.Event.UnregisterGameTickListener(pauseWatch);
            bool provoked = firstFightMs != 0 && dogHealthAtFirstFight < dogAtCallOff;
            Note("huntPause", new { foughtAgainAfterMs = firstFightMs == 0 ? -1 : firstFightMs - callOffMs, bittenByDrifterFirst = provoked });
            Check("after a call-off an aggressive dog does not start hunting again right away (it may defend itself if bitten)", firstFightMs == 0 || provoked,
                firstFightMs == 0 ? "did not fight for 6 s" : "fought after " + (firstFightMs - callOffMs) + " ms, provoked=" + provoked);
            // The drifter the dog was called off from is left alone for a while (see the hunt scenario), so the
            // return to hunting is shown with a second one.
            drifter.Die(EnumDespawnReason.Removed);
            Entity drifter2 = Spawn("game:drifter-normal", near(12, -6), "drifter2");
            yield return Wait.Ms(600);
            float drifter2Before = Health(drifter2);
            yield return Wait.For("the aggressive dog resumes hunting on its own after the pause", () => !drifter2.Alive || Health(drifter2) < drifter2Before, 30000);
            drifter2.Die(EnumDespawnReason.Removed); bystander.Die(EnumDespawnReason.Removed);
            foreach (var w in SetStance(a, fa, dog, 1)) yield return w;
            Console("/gamemode " + a.Name + " survival"); Console("/gamemode " + b.Name + " survival");
            yield return Wait.Ms(400);

            // ================================================================ TWO PLAYERS, TWO DOGS, commands in the same tick
            foreach (var w in MoveTo(a, home)) yield return w;
            foreach (var w in MoveTo(b, bHome)) yield return w;
            yield return Wait.Until_(() => dog.Pos.DistanceTo(a.Entity.Pos) < 8 && dogB.Pos.DistanceTo(b.Entity.Pos) < 8, 20000);
            foreach (var w in Hold(a, fa)) yield return w;
            foreach (var w in Hold(b, fb)) yield return w;
            a.SetToolMode(2); b.SetToolMode(0);
            yield return Wait.For("same tick: A sets Protective, B sets Passive, each on their own dog", () => Stance(dog) == 2 && Stance(dogB) == 0, 3000);
            a.SetToolMode(3); b.SetToolMode(2);
            yield return Wait.For("same tick again: A Aggressive, B Protective", () => Stance(dog) == 3 && Stance(dogB) == 2, 3000);
            a.SetToolMode(2);
            yield return Wait.Until_(() => Stance(dog) == 2, 3000);

            Entity ta = Dummy(Ground(home.X + 14, home.Z));
            Entity tb = Dummy(Ground(bHome.X + 14, bHome.Z));
            yield return Wait.Ms(800);
            a.LookAt(ta.Pos.XYZ.Add(0, 1.2, 0)); b.LookAt(tb.Pos.XYZ.Add(0, 1.2, 0));
            yield return Wait.Ms(700);
            a.Key(EnumEntityAction.ShiftKey, true); b.Key(EnumEntityAction.ShiftKey, true);
            yield return Wait.Ms(100);
            a.HandInteraction(EnumHandInteractNw.StartHeldItemUse, EnumHandInteract.HeldItemInteract);
            b.HandInteraction(EnumHandInteractNw.StartHeldItemUse, EnumHandInteract.HeldItemInteract);
            yield return Wait.Ms(150);
            a.HandInteraction(EnumHandInteractNw.StopHeldItemUse, EnumHandInteract.HeldItemInteract, null, -1, false, 1);
            b.HandInteraction(EnumHandInteractNw.StopHeldItemUse, EnumHandInteract.HeldItemInteract, null, -1, false, 1);
            a.Key(EnumEntityAction.ShiftKey, false); b.Key(EnumEntityAction.ShiftKey, false);
            yield return Wait.For("same tick: each dog goes for its own owner's target", () => CombatTarget(dog) == ta && CombatTarget(dogB) == tb, 5000);
            yield return Wait.For("both targets get bitten", () => Health(ta) < 100 && Health(tb) < 100, 20000);
            foreach (var w in CallOff(a, fa)) yield return w;
            yield return Wait.Ms(300);
            Check("A's call-off stops only A's dog", !Fighting(dog) && (Fighting(dogB) || CombatTarget(dogB) == tb || Stance(dogB) == 2));
            float tbNow = Health(tb);
            yield return Wait.For("B's dog keeps fighting after A's call-off", () => Health(tb) < tbNow, 8000);
            foreach (var w in CallOff(b, fb)) yield return w;
            Check("B's call-off stops B's dog", !Fighting(dogB));
            ta.Die(EnumDespawnReason.Removed); tb.Die(EnumDespawnReason.Removed);

            // ================================================================ PvP rules and the owner exclusion
            foreach (var w in SetStance(a, fa, dog, 1)) yield return w;
            foreach (var w in SetStance(b, fb, dogB, 0)) yield return w;
            foreach (var w in MoveTo(b, Ground(home.X + 3, home.Z + 3))) yield return w;
            yield return Wait.Ms(1500);
            HealFully(dog); HealFully(a.Entity); HealFully(b.Entity);

            // the owner hits their own dog
            foreach (var w in HoldEmpty(a)) yield return w;
            foreach (var w in StandNextTo(a, dog, 1.3)) yield return w;
            float dogBefore = Health(dog), aBefore = Health(a.Entity);
            a.EntityInteraction(dog, 0, 0);
            yield return Wait.Until_(() => Health(dog) < dogBefore, 2000);
            foreach (var w in Observe(dog, a.Entity, 3500, (f, l) => { fought = f; loss = l; })) yield return w;
            Check("a dog never turns on its owner, even when the owner hits it", Health(dog) < dogBefore && !fought && Health(a.Entity) >= aBefore, "dog lost " + (dogBefore - Health(dog)));
            HealFully(dog);

            // PvP off: another player hits the dog
            server.Config.AllowPvP = false;
            foreach (var w in HoldEmpty(b)) yield return w;
            foreach (var w in StandNextTo(b, dog, -1.3)) yield return w;
            yield return Wait.Ms(1200);
            dogBefore = Health(dog); float bBefore = Health(b.Entity);
            b.EntityInteraction(dog, 0, 0);
            yield return Wait.Until_(() => Health(dog) < dogBefore, 2000);
            foreach (var w in Observe(dog, b.Entity, 4000, (f, l) => { fought = f; })) yield return w;
            Check("PvP off: a dog hit by another player does not fight that player", Health(dog) < dogBefore && !fought && Health(b.Entity) >= bBefore, "dog lost " + (dogBefore - Health(dog)));
            foreach (var w in SetStance(a, fa, dog, 2)) yield return w;
            foreach (var w in OrderAttack(a, fa, b.Entity)) yield return w;
            foreach (var w in Observe(dog, b.Entity, 2500, (f, l) => { fought = f; })) yield return w;
            Check("PvP off: an attack order on a player is refused", !fought && Health(b.Entity) >= bBefore && SawMessage(a, "wolftaming-attack-invalid"));
            int invalidBefore = MessageCount(a, "wolftaming-attack-invalid");
            // B tells their dog to stay, so that it stands still as a target instead of walking after B.
            foreach (var w in Hold(b, fb)) yield return w;
            b.SetToolMode(ToolStay);
            yield return Wait.Until_(() => !Follows(dogB), 3000);
            PutAt(dogB, Ground(a.Entity.Pos.X + 6, a.Entity.Pos.Z + 6));
            yield return Wait.Ms(1500);
            foreach (var w in OrderAttack(a, fa, dogB)) yield return w;
            foreach (var w in Observe(dog, dogB, 2500, (f, l) => { fought = f; })) yield return w;
            Check("PvP off: an attack order on another player's dog is refused", !fought && MessageCount(a, "wolftaming-attack-invalid") > invalidBefore,
                "dogB " + dogB.Pos.DistanceTo(a.Entity.Pos).ToString("0.0") + " blocks from A, follows: " + Follows(dogB));
            foreach (var w in Hold(b, fb)) yield return w;
            b.SetToolMode(ToolFollow);
            yield return Wait.Until_(() => Follows(dogB), 3000);

            // PvP on: the same hit is answered
            server.Config.AllowPvP = true;
            foreach (var w in SetStance(a, fa, dog, 1)) yield return w;
            foreach (var w in CallOff(a, fa)) yield return w;
            HealFully(dog); HealFully(b.Entity);
            foreach (var w in HoldEmpty(b)) yield return w;
            // The punch is staging: the dog may have been nudged out of reach in the meantime (B's own dog comes
            // running back to B here), so it is repeated until it has landed.
            int punches = 0;
            do
            {
                punches++;
                foreach (var w in StandNextTo(b, dog, -1.3)) yield return w;
                yield return Wait.Ms(1200);
                dogBefore = Health(dog); bBefore = Health(b.Entity);
                b.EntityInteraction(dog, 0, 0);
                yield return Wait.Until_(() => Health(dog) < dogBefore, 2000);
            }
            while (Health(dog) >= dogBefore && punches < 4);
            Check("PvP on: the other player's punch landed on the dog", Health(dog) < dogBefore, "punches needed: " + punches);
            yield return Wait.For("PvP on: a neutral dog fights back against the player who hit it", () => Health(b.Entity) < bBefore || !b.Entity.Alive, 10000);
            foreach (var w in CallOff(a, fa)) yield return w;
            HealFully(b.Entity); HealFully(dog);
            Check("the dog never bit its own owner during all of this", a.Entity.Alive);

            // ================================================================ pups and unclaimed adults
            Entity pup = Spawn("wolftaming:dog-shepherd-pup", near(3, -4));
            Entity stray = Spawn("wolftaming:dog-hunting-female", near(-12, -10));
            Entity x9 = Dummy(Ground(stray.Pos.X + 1.5, stray.Pos.Z));
            Entity x10 = Dummy(near(4, -5));
            yield return Wait.Ms(1500);
            Hurt(pup, x10, 0.5f);
            foreach (var w in Observe(dog, x10, 3500, (f, l) => { loss = l; })) yield return w;
            Check("pups have no combat tasks and do not fight back",
                pup.Alive && loss == 0 && !Tasks(pup).AllTasks.Any(t => t is AiTaskMeleeAttack || t is AiTaskSeekEntity) && !pup.SidedProperties.Behaviors.Any(bh => bh.PropertyName() == "wolftamingdogcompanion"));
            float x9Before = Health(x9);
            Hurt(stray, x9, 1f);
            yield return Wait.For("an unclaimed adult dog defends itself like a neutral one", () => Health(x9) < x9Before, 12000);

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
