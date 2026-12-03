// Check 2: a collar makes a dog yours the way a medallion makes an elk yours. One dog per player, the newest
// collar counts, also while the first dog is unloaded; the earlier dog keeps collar and gear but has no owner.
// Scarves never claim. Ownership survives chunk reloads and server restarts. Elks run through the same steps.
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
        const string Collar1 = "wolftaming:dogcollar-basic-copper";
        const string Collar2 = "wolftaming:dogcollar-spiked-iron";
        const string Collar3 = "wolftaming:dogcollar-chipped-gold";
        const string Scarf = "wolftaming:dogscarf-red";
        const string Armor = "wolftaming:dogarmor-basic";
        const string Helmet = "wolftaming:doghelmet-basic";
        const string Backpack = "wolftaming:dogbackpack";
        const string DogFlute = "wolftaming:dogboneflute";
        const string ElkFlute = "game:instrument-flute1";
        const string Medallion = "game:hoovedwearables-face-face1";

        /// <summary>Bot takes a new item into the hand, walks up to the animal and Ctrl + right clicks the given gear slot.</summary>
        IEnumerable<Wait> Equip(Bot b, Entity e, string itemCode, string apCode)
        {
            int slot = HotbarSlotOf(b, itemCode.Split(':')[1]);
            if (slot < 0) slot = Give(b, itemCode);
            foreach (var w in Hold(b, slot)) yield return w;
            foreach (var w in StandNextTo(b, e)) yield return w;
            foreach (var w in CtrlClick(b, e, apCode)) yield return w;
        }

        /// <summary>Bot walks up with an empty hand and Ctrl + right clicks the given gear slot (take the piece off).</summary>
        IEnumerable<Wait> Strip(Bot b, Entity e, string apCode)
        {
            foreach (var w in HoldEmpty(b)) yield return w;
            foreach (var w in StandNextTo(b, e)) yield return w;
            foreach (var w in CtrlClick(b, e, apCode)) yield return w;
        }

        IEnumerator<Wait> Scenario_ownership()
        {
            var a = Join("WttA"); var b = Join("WttB"); var c = Join("WttC"); var d = Join("WttD"); var f = Join("WttF");
            foreach (var w in JoinSurvival(a, b, c, d, f)) yield return w;
            if (!a.Playing || !b.Playing || !c.Playing || !d.Playing || !f.Playing) yield break;

            Vec3d home = Ground(Spawnpoint.X + 6, Spawnpoint.Z + 6);
            foreach (var bot in new[] { a, b, c, d, f }) foreach (var w in MoveTo(bot, home)) yield return w;

            Entity d1 = Spawn("wolftaming:dog-hunting-male", Ground(home.X + 3, home.Z), "d1");
            Entity d2 = Spawn("wolftaming:dog-wolf-female", Ground(home.X + 3, home.Z + 4), "d2");
            Entity d3 = Spawn("wolftaming:dog-shepherd-male", Ground(home.X - 3, home.Z + 4), "d3");
            Entity d4 = Spawn("wolftaming:dog-peach-female", Ground(home.X - 3, home.Z - 4), "d4");
            Entity d5 = Spawn("wolftaming:dog-wolf-male", Ground(home.X + 6, home.Z - 4), "d5");
            Entity corgi = Spawn("wolftaming:dog-corgi-female", Ground(home.X, home.Z - 6), "corgi");
            foreach (var e in new[] { d1, d2, d3, d4, d5, corgi }) foreach (var w in WaitForBoxes(e)) yield return w;
            Note("gearSlots", new { dog = BoxCodes(d1), corgi = BoxCodes(corgi) });
            Check("non-corgi breeds have backpack, armor, helmet and collar slots", BoxCodes(d1).SequenceEqual(new[] { "BackPackAP", "ArmorAP", "HelmetAP", "CollarAP" }), string.Join(",", BoxCodes(d1)));
            Check("corgi has the collar slot only", BoxCodes(corgi).SequenceEqual(new[] { "CollarAP" }), string.Join(",", BoxCodes(corgi)));

            // ---------------------------------------------------------------- a scarf alone confers no ownership
            foreach (var w in Equip(a, d1, Scarf, "CollarAP")) yield return w;
            Check("scarf goes into the collar slot", GearCode(d1, "CollarAP") == Scarf, GearCode(d1, "CollarAP"));
            Check("a scarf alone does not claim the dog", OwnerUid(d1) == null && Record(a, DogGroup) == null);

            // ---------------------------------------------------------------- like an elk nobody owns, an unclaimed dog takes gear from anyone
            foreach (var w in Equip(a, d1, Armor, "ArmorAP")) yield return w;
            Check("armor goes onto an unclaimed dog, as on an elk nobody owns", GearCode(d1, "ArmorAP") == Armor, GearCode(d1, "ArmorAP"));
            Check("armor alone does not claim the dog", OwnerUid(d1) == null && Record(a, DogGroup) == null);
            foreach (var w in Strip(a, d1, "ArmorAP")) yield return w;
            Check("the armor comes off an unclaimed dog again", GearSlot(d1, "ArmorAP").Empty && HotbarSlotOf(a, "dogarmor") >= 0);

            // ---------------------------------------------------------------- an actual collar claims (here: swapped in for the scarf)
            foreach (var w in Equip(a, d1, Collar1, "CollarAP")) yield return w;
            Check("collar replaces the scarf in one step", GearCode(d1, "CollarAP") == Collar1 && HotbarSlotOf(a, "dogscarf") >= 0, GearCode(d1, "CollarAP"));
            Check("collar claims the dog for A (entity attribute)", OwnerUid(d1) == a.Uid, OwnerUid(d1));
            Check("collar claims the dog for A (ownership registry, dog group)", Record(a, DogGroup)?.EntityId == d1.EntityId);
            Check("a newly claimed dog is Neutral", Stance(d1) == 1, Stance(d1).ToString());

            // ---------------------------------------------------------------- a second collar works like a second medallion: the newest claim wins
            foreach (var w in Equip(a, d2, Collar2, "CollarAP")) yield return w;
            Check("second collar: it goes on and the second dog is now A's", GearCode(d2, "CollarAP") == Collar2 && OwnerUid(d2) == a.Uid && Record(a, DogGroup)?.EntityId == d2.EntityId,
                "d2 wears " + GearCode(d2, "CollarAP") + ", owner " + OwnerUid(d2));
            Check("second collar: the first dog has no owner any more but keeps its collar", OwnerUid(d1) == null && GearCode(d1, "CollarAP") == Collar1, "d1 owner " + OwnerUid(d1) + ", wears " + GearCode(d1, "CollarAP"));
            Check("second collar: nothing is refused", !SawMessage(a, "[ingameerror]"));
            foreach (var w in Strip(b, d1, "CollarAP")) yield return w;
            Check("the collar of the dog that lost its owner can be taken by anyone", GearSlot(d1, "CollarAP").Empty && HotbarSlotOf(b, "dogcollar-basic-copper") >= 0);

            // back to one dog each for the rest of the scenario
            foreach (var w in Strip(a, d2, "CollarAP")) yield return w;
            Check("taking the collar off the second dog releases it", OwnerUid(d2) == null && Record(a, DogGroup) == null && HotbarSlotOf(a, "dogcollar-spiked-iron") >= 0);
            foreach (var w in Equip(a, d1, Collar1, "CollarAP")) yield return w;
            Check("A collars the first dog again", OwnerUid(d1) == a.Uid && Record(a, DogGroup)?.EntityId == d1.EntityId && GearCode(d1, "CollarAP") == Collar1);

            // ---------------------------------------------------------------- a second player owns a dog of their own
            foreach (var w in Equip(b, d2, Collar1, "CollarAP")) yield return w;
            Check("B claims the second dog", OwnerUid(d2) == b.Uid && Record(b, DogGroup)?.EntityId == d2.EntityId);
            Check("two players each own one dog", OwnerUid(d1) == a.Uid && OwnerUid(d2) == b.Uid);

            // ---------------------------------------------------------------- another player cannot strip or equip someone else's dog
            foreach (var w in Strip(b, d1, "CollarAP")) yield return w;
            Check("non-owner cannot take the collar off", GearCode(d1, "CollarAP") == Collar1 && OwnerUid(d1) == a.Uid && HotbarSlotOf(b, "dogcollar") < 0);
            Check("non-owner is told it is not their dog", SawMessage(b, "wolftaming-notyourdog"));
            foreach (var w in Equip(b, d1, Armor, "ArmorAP")) yield return w;
            Check("non-owner cannot put armor on", GearSlot(d1, "ArmorAP").Empty && HotbarSlotOf(b, "dogarmor") >= 0);
            foreach (var w in Equip(b, d1, Collar3, "CollarAP")) yield return w;
            Check("non-owner cannot swap the collar", GearCode(d1, "CollarAP") == Collar1 && OwnerUid(d1) == a.Uid && HotbarSlotOf(b, "dogcollar-chipped-gold") >= 0);

            // ---------------------------------------------------------------- the owner can equip, and can swap one collar for another
            foreach (var w in Equip(a, d1, Armor, "ArmorAP")) yield return w;
            Check("owner puts armor on", GearCode(d1, "ArmorAP") == Armor, GearCode(d1, "ArmorAP"));
            int flute = Give(a, DogFlute);
            foreach (var w in Hold(a, flute)) yield return w;
            a.SetToolMode(2);
            yield return Wait.For("owner sets the stance to Protective with the flute's tool mode", () => Stance(d1) == 2, 3000);
            int claimedMessages = MessageCount(a, "now yours"), releasedMessages = MessageCount(a, "released");
            foreach (var w in Equip(a, d1, Collar2, "CollarAP")) yield return w;
            Check("owner swaps collars: new collar worn, old one back in the inventory", GearCode(d1, "CollarAP") == Collar2 && HotbarSlotOf(a, "dogcollar-basic-copper") >= 0, GearCode(d1, "CollarAP"));
            Check("collar swap keeps the dog owned without a gap", OwnerUid(d1) == a.Uid && Record(a, DogGroup)?.EntityId == d1.EntityId && MessageCount(a, "now yours") == claimedMessages && MessageCount(a, "released") == releasedMessages);
            Check("collar swap keeps the stance", Stance(d1) == 2, Stance(d1).ToString());

            // ---------------------------------------------------------------- a dog and an elk at the same time
            Entity elk = Spawn("game:tameddeer-elk-male-adult", Ground(home.X + 8, home.Z + 6), "elk");
            foreach (var w in WaitForBoxes(elk)) yield return w;
            foreach (var w in Equip(a, elk, Medallion, "FaceAP")) yield return w;
            Check("A owns an elk and a dog at the same time (separate groups)",
                Record(a, ElkGroup)?.EntityId == elk.EntityId && Record(a, DogGroup)?.EntityId == d1.EntityId && OwnerUid(elk) == a.Uid && OwnerUid(d1) == a.Uid);
            Note("ownershipsOfA", Ownership.OwnerShipsByPlayerUid[a.Uid].ToDictionary(k => k.Key, k => k.Value.EntityId));

            // ---------------------------------------------------------------- simultaneous interactions
            // two players collar the same dog in the same server tick
            int cc = Give(c, Collar1), dc = Give(d, Collar3);
            foreach (var w in Hold(c, cc)) yield return w;
            foreach (var w in Hold(d, dc)) yield return w;
            foreach (var w in StandNextTo(c, d3)) yield return w;
            foreach (var w in StandNextTo(d, d3, -1.6)) yield return w;
            c.Key(EnumEntityAction.CtrlKey, true); d.Key(EnumEntityAction.CtrlKey, true);
            yield return Wait.Ms(150);
            int box3 = BoxIndexFor(d3, "CollarAP");
            c.EntityInteraction(d3, 1, box3); d.EntityInteraction(d3, 1, box3);
            yield return Wait.Ms(500);
            c.Key(EnumEntityAction.CtrlKey, false); d.Key(EnumEntityAction.CtrlKey, false);
            string owner3 = OwnerUid(d3);
            Bot winner = owner3 == c.Uid ? c : d, loser = owner3 == c.Uid ? d : c;
            Check("two players, one dog, same tick: exactly one becomes the owner", owner3 == c.Uid || owner3 == d.Uid, owner3);
            Check("same tick: the loser keeps their collar and owns nothing", HotbarSlotOf(loser, "dogcollar") >= 0 && Record(loser, DogGroup) == null && Record(winner, DogGroup)?.EntityId == d3.EntityId && HotbarSlotOf(winner, "dogcollar") < 0);

            // one player collars two dogs in the same server tick
            ClearHotbar(loser);
            int l1 = Give(loser, Collar1), l2 = Give(loser, Collar2);
            foreach (var w in Hold(loser, l1)) yield return w;
            foreach (var w in MoveTo(loser, new Vec3d((d4.Pos.X + d5.Pos.X) / 2, d4.Pos.Y, (d4.Pos.Z + d5.Pos.Z) / 2))) yield return w;
            loser.Key(EnumEntityAction.CtrlKey, true);
            yield return Wait.Ms(150);
            loser.EntityInteraction(d4, 1, BoxIndexFor(d4, "CollarAP"));
            loser.SelectHotbarSlot(l2);
            loser.EntityInteraction(d5, 1, BoxIndexFor(d5, "CollarAP"));
            yield return Wait.Ms(500);
            loser.Key(EnumEntityAction.CtrlKey, false);
            Check("one player, two dogs, same tick: both collars go on and the later one counts, as with two medallions",
                OwnerUid(d5) == loser.Uid && OwnerUid(d4) == null && GearCode(d4, "CollarAP") == Collar1 && GearCode(d5, "CollarAP") == Collar2 && Record(loser, DogGroup)?.EntityId == d5.EntityId,
                "d4=" + OwnerUid(d4) + " d5=" + OwnerUid(d5));

            // ---------------------------------------------------------------- removing the collar releases the dog and allows a new claim
            foreach (var w in Strip(loser, d5, "CollarAP")) yield return w;
            Check("taking the collar off releases the dog", OwnerUid(d5) == null && Record(loser, DogGroup) == null && GearSlot(d5, "CollarAP").Empty && HotbarSlotOf(loser, "dogcollar-spiked-iron") >= 0);
            foreach (var w in Strip(loser, d4, "CollarAP")) yield return w;
            Check("the collar of the other dog, which lost its owner, comes off too", GearSlot(d4, "CollarAP").Empty && OwnerUid(d4) == null);
            foreach (var w in Equip(loser, d5, Collar2, "CollarAP")) yield return w;
            Check("after the release the same player can claim a dog again", OwnerUid(d5) == loser.Uid && Record(loser, DogGroup)?.EntityId == d5.EntityId);

            // ---------------------------------------------------------------- the first animal is unloaded: dog and elk side by side
            Vec3d far = new Vec3d(Spawnpoint.X + 480, 3, Spawnpoint.Z);
            foreach (var w in MoveTo(f, far)) yield return w;
            yield return Wait.Until_(() => sapi.WorldManager.GetChunk((int)far.X / 32, 0, (int)far.Z / 32) != null, 15000);
            Entity farDog = Spawn("wolftaming:dog-hunting-female", Ground(far.X + 2, far.Z + 2), "fardog");
            Entity farElk = Spawn("game:tameddeer-elk-female-adult", Ground(far.X - 3, far.Z + 2), "farelk");
            long farId = farDog.EntityId, farElkId = farElk.EntityId;
            foreach (var w in WaitForBoxes(farDog)) yield return w;
            foreach (var w in WaitForBoxes(farElk)) yield return w;
            foreach (var w in Equip(f, farDog, Collar1, "CollarAP")) yield return w;
            foreach (var w in Equip(f, farElk, Medallion, "FaceAP")) yield return w;
            Check("F claims a dog and an elk far from spawn", OwnerUid(farDog) == f.Uid && Record(f, DogGroup)?.EntityId == farId && OwnerUid(farElk) == f.Uid && Record(f, ElkGroup)?.EntityId == farElkId);
            foreach (var w in MoveTo(f, home)) yield return w;
            yield return Wait.For("F's far dog and elk are unloaded with their chunk", () => sapi.World.GetEntityById(farId) == null && sapi.World.GetEntityById(farElkId) == null, 90000);
            Check("while unloaded, both are still on record as F's", Record(f, DogGroup)?.EntityId == farId && Record(f, ElkGroup)?.EntityId == farElkId);

            yield return Wait.Ms(9000);     // give the unloaded chunk time to be written before it is loaded again
            foreach (var w in MoveTo(f, far)) yield return w;
            Entity farAgain = null, farElkAgain = null;
            yield return Wait.For("far dog and elk load again", () => (farAgain = sapi.World.GetEntityById(farId)) != null && (farElkAgain = sapi.World.GetEntityById(farElkId)) != null, 40000);
            if (farAgain != null && farElkAgain != null)
            {
                foreach (var w in WaitForBoxes(farAgain)) yield return w;
                foreach (var w in WaitForBoxes(farElkAgain)) yield return w;
                Check("ownership of the dog survives the chunk unload and reload, as the elk's does",
                    OwnerUid(farAgain) == f.Uid && Record(f, DogGroup)?.EntityId == farId && GearCode(farAgain, "CollarAP") == Collar1 && OwnerUid(farElkAgain) == f.Uid && Record(f, ElkGroup)?.EntityId == farElkId);
            }
            foreach (var w in MoveTo(f, home)) yield return w;
            yield return Wait.For("the far dog and elk are unloaded again", () => sapi.World.GetEntityById(farId) == null && sapi.World.GetEntityById(farElkId) == null, 90000);

            // a second medallion and a second collar while the first animals are far away and not loaded
            Entity homeElk = Spawn("game:tameddeer-elk-male-adult", Ground(home.X - 8, home.Z + 6), "homeelk");
            foreach (var w in WaitForBoxes(homeElk)) yield return w;
            foreach (var w in Equip(f, homeElk, Medallion, "FaceAP")) yield return w;
            foreach (var w in Equip(f, d4, Collar3, "CollarAP")) yield return w;
            Check("first elk unloaded: a second medallion makes the elk at home F's (vanilla)", OwnerUid(homeElk) == f.Uid && Record(f, ElkGroup)?.EntityId == homeElk.EntityId);
            Check("first dog unloaded: a second collar makes the dog at home F's, exactly like the medallion",
                OwnerUid(d4) == f.Uid && Record(f, DogGroup)?.EntityId == d4.EntityId && GearCode(d4, "CollarAP") == Collar3 && !SawMessage(f, "[ingameerror]"),
                "d4 owner " + OwnerUid(d4) + ", wears " + GearCode(d4, "CollarAP"));

            yield return Wait.Ms(9000);
            foreach (var w in MoveTo(f, far)) yield return w;
            farAgain = null; farElkAgain = null;
            yield return Wait.For("far dog and elk load once more", () => (farAgain = sapi.World.GetEntityById(farId)) != null && (farElkAgain = sapi.World.GetEntityById(farElkId)) != null, 40000);
            if (farAgain != null && farElkAgain != null)
            {
                foreach (var w in WaitForBoxes(farAgain)) yield return w;
                foreach (var w in WaitForBoxes(farElkAgain)) yield return w;
                Check("the earlier elk comes back without an owner and still wears its medallion (vanilla)", OwnerUid(farElkAgain) == null && GearCode(farElkAgain, "FaceAP") == Medallion, OwnerUid(farElkAgain) + " / " + GearCode(farElkAgain, "FaceAP"));
                Check("the earlier dog comes back without an owner and still wears its collar, exactly like the elk", OwnerUid(farAgain) == null && GearCode(farAgain, "CollarAP") == Collar1, OwnerUid(farAgain) + " / " + GearCode(farAgain, "CollarAP"));
                Check("F still owns the dog and the elk at home", Record(f, DogGroup)?.EntityId == d4.EntityId && Record(f, ElkGroup)?.EntityId == homeElk.EntityId);
            }
            foreach (var w in MoveTo(f, home)) yield return w;
            Check("back home, F's dog is still F's", OwnerUid(d4) == f.Uid && Record(f, DogGroup)?.EntityId == d4.EntityId);

            // ---------------------------------------------------------------- a killed dog is simply dead
            foreach (var w in Equip(b, d2, Helmet, "HelmetAP")) yield return w;
            Check("B's dog wears a helmet", GearCode(d2, "HelmetAP") == Helmet);
            d2.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Injury }, 9999);
            yield return Wait.Ms(500);
            Check("lethal damage kills a dog at once: there is no downed state to heal it from",
                !d2.Alive && d2.GetBehavior<EntityBehaviorMortallyWoundable>() == null && d2.WatchedAttributes.GetInt("healthState") == 0);
            Check("a dead dog no longer counts as owned", OwnerUid(d2) == null && Record(b, DogGroup) == null);
            foreach (var w in Strip(a, d2, "HelmetAP")) yield return w;
            Check("as with an elk, the body's gear is not reserved for anyone", GearSlot(d2, "HelmetAP").Empty && HotbarSlotOf(a, "doghelmet") >= 0);
            foreach (var w in Equip(b, corgi, Collar3, "CollarAP")) yield return w;
            Check("after their dog died, B can claim a new one (the corgi)", OwnerUid(corgi) == b.Uid && Record(b, DogGroup)?.EntityId == corgi.EntityId);

            // ---------------------------------------------------------------- there is no release command any more
            winner.Chat("/wolftaming release");
            yield return Wait.Ms(600);
            Check("the chat command '/wolftaming release' no longer exists", Record(winner, DogGroup)?.EntityId == d3.EntityId && OwnerUid(d3) == winner.Uid);

            // Test staging: a dog that wears a collar but has no owner, which is how a collared dog from a
            // 5.0.1 world loads. Produced here by removing the vanilla ownership record directly.
            Ownership.RemoveOwnership(d3);
            yield return Wait.Ms(300);
            Check("staged: a collared dog without an owner", GearSlot(d3, "CollarAP") != null && !GearSlot(d3, "CollarAP").Empty && OwnerUid(d3) == null && Record(winner, DogGroup) == null);

            // ---------------------------------------------------------------- Stay is remembered (checked again after the restart)
            ClearHotbar(a);
            int stayFlute = Give(a, DogFlute);
            foreach (var w in Hold(a, stayFlute)) yield return w;
            a.SetToolMode(ToolStay);
            yield return Wait.For("owner tells the dog to stay with the flute's menu", () => !Follows(d1), 3000);
            ClearHotbar(a);

            // Stage what an older version left on a dog that was lying mortally wounded when the world was saved.
            d4.WatchedAttributes.SetInt("healthState", 2);
            d4.WatchedAttributes.SetDouble("mortallyWoundedTotalHours", sapi.World.Calendar.TotalHours);
            d4.WatchedAttributes.SetFloat("regenSpeed", 0);

            Note("ownersAtEnd", new { d1 = OwnerUid(d1), d3 = OwnerUid(d3), d4 = OwnerUid(d4), d5 = OwnerUid(d5), corgi = OwnerUid(corgi), elk = OwnerUid(elk) });
            Note("registryAtEnd", Ownership.OwnerShipsByPlayerUid.ToDictionary(k => k.Key, k => k.Value.ToDictionary(g => g.Key, g => g.Value.EntityId)));
            foreach (var w in LeaveAll()) yield return w;
        }

        /// <summary>Second boot on the same world: everything about ownership must have survived the restart.</summary>
        IEnumerator<Wait> Scenario_ownership2()
        {
            var a = Join("WttA"); var b = Join("WttB"); var f = Join("WttF");
            foreach (var w in JoinSurvival(a, b, f)) yield return w;
            if (!a.Playing || !b.Playing || !f.Playing) yield break;

            Entity d1 = null, d3 = null, d4 = null, corgi = null, elk = null;
            yield return Wait.For("tagged animals loaded after the restart",
                () => (d1 = FindTagged("d1")) != null && (d3 = FindTagged("d3")) != null && (d4 = FindTagged("d4")) != null && (corgi = FindTagged("corgi")) != null && (elk = FindTagged("elk")) != null, 30000);
            if (d1 == null || d3 == null || d4 == null || corgi == null || elk == null) yield break;
            foreach (var e in new[] { d1, d3, d4, corgi, elk }) foreach (var w in WaitForBoxes(e)) yield return w;

            Check("restart: A still owns the first dog (entity attribute and registry)", OwnerUid(d1) == a.Uid && Record(a, DogGroup)?.EntityId == d1.EntityId);
            Check("restart: the dog still wears its collar and armor", GearCode(d1, "CollarAP") == Collar2 && GearCode(d1, "ArmorAP") == Armor, GearCode(d1, "CollarAP") + " / " + GearCode(d1, "ArmorAP"));
            Check("restart: the stance is still Protective", Stance(d1) == 2, Stance(d1).ToString());
            Check("restart: the dog is still told to stay", !Follows(d1));
            Check("restart: A still owns the elk too", OwnerUid(elk) == a.Uid && Record(a, ElkGroup)?.EntityId == elk.EntityId);
            Check("restart: F still owns their dog, B the corgi", OwnerUid(d4) == f.Uid && Record(f, DogGroup)?.EntityId == d4.EntityId && OwnerUid(corgi) == b.Uid && Record(b, DogGroup)?.EntityId == corgi.EntityId);
            Check("restart: a dog saved in the old mortally wounded state regenerates again (leftover state removed)",
                !d4.WatchedAttributes.HasAttribute("healthState") && !d4.WatchedAttributes.HasAttribute("mortallyWoundedTotalHours") && d4.WatchedAttributes.GetFloat("regenSpeed", 1) == 1 && d4.Alive);
            Check("restart: the collared dog without an owner is still a stray wearing its collar", OwnerUid(d3) == null && GearSlot(d3, "CollarAP") != null && !GearSlot(d3, "CollarAP").Empty);

            // a player without a dog claims the stray by swapping its collar
            string strayCollar = GearCode(d3, "CollarAP");
            var g = Join("WttG");
            foreach (var w in JoinSurvival(g)) yield return w;
            // ... but not by merely touching the stray's other gear slots
            foreach (var w in Strip(g, d3, "ArmorAP")) yield return w;
            int stickSlot = Give(g, "game:stick");
            foreach (var w in Hold(g, stickSlot)) yield return w;
            foreach (var w in CtrlClick(g, d3, "HelmetAP")) yield return w;
            foreach (var w in CtrlClick(g, d3, "CollarAP")) yield return w;
            Check("a stray wearing a collar is not claimed by Ctrl-clicking its gear without a collar in hand", OwnerUid(d3) == null && Record(g, DogGroup) == null && GearCode(d3, "CollarAP") == strayCollar);
            ClearHotbar(g);
            foreach (var w in Equip(g, d3, Collar2, "CollarAP")) yield return w;
            Check("a stray wearing a collar is claimed by putting a collar on it", OwnerUid(d3) == g.Uid && Record(g, DogGroup)?.EntityId == d3.EntityId && GearCode(d3, "CollarAP") == Collar2 && Code(Active(g)) == strayCollar,
                OwnerUid(d3) + " wears " + GearCode(d3, "CollarAP") + ", hand " + Code(Active(g)));

            // still owner-only after the restart
            foreach (var w in Strip(b, d1, "ArmorAP")) yield return w;
            Check("restart: a second player still cannot strip gear", GearCode(d1, "ArmorAP") == Armor);

            // the newest collar still replaces the earlier dog after the restart, as the newest medallion replaces the earlier elk
            Entity d6 = Spawn("wolftaming:dog-wolf-male", Ground(d1.Pos.X + 4, d1.Pos.Z + 3), "d6");
            Entity elk2 = Spawn("game:tameddeer-elk-female-adult", Ground(elk.Pos.X + 4, elk.Pos.Z + 3), "elk2");
            foreach (var w in WaitForBoxes(d6)) yield return w;
            foreach (var w in WaitForBoxes(elk2)) yield return w;
            foreach (var w in Equip(a, elk2, Medallion, "FaceAP")) yield return w;
            Check("restart: a second medallion moves A's ownership to the new elk; the earlier elk keeps its medallion (vanilla)",
                OwnerUid(elk2) == a.Uid && Record(a, ElkGroup)?.EntityId == elk2.EntityId && OwnerUid(elk) == null && GearCode(elk, "FaceAP") == Medallion, OwnerUid(elk) + " / " + GearCode(elk, "FaceAP"));
            foreach (var w in Equip(a, d6, Collar1, "CollarAP")) yield return w;
            Check("restart: a second collar moves A's ownership to the new dog; the earlier dog keeps its collar and armor, exactly like the elk",
                OwnerUid(d6) == a.Uid && Record(a, DogGroup)?.EntityId == d6.EntityId && OwnerUid(d1) == null && GearCode(d1, "CollarAP") == Collar2 && GearCode(d1, "ArmorAP") == Armor,
                OwnerUid(d1) + " / " + GearCode(d1, "CollarAP") + " / " + GearCode(d1, "ArmorAP"));
            Check("the earlier dog dropped its stance and its stay order with its owner", Stance(d1) == 1 && Follows(d1), "stance " + Stance(d1) + ", follows " + Follows(d1));
            foreach (var w in Strip(b, d1, "ArmorAP")) yield return w;
            Check("the earlier dog's gear is no longer reserved for anyone", GearSlot(d1, "ArmorAP").Empty && HotbarSlotOf(b, "dogarmor") >= 0);

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
