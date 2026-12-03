// Check 3: armor reduces damage, the backpack keeps its 8 slots of contents, and another player can
// neither equip, strip, open the bag nor command someone else's dog.
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace WolfTamingTest
{
    public partial class HarnessSystem
    {
        static void HealFully(Entity e)
        {
            var hb = e.GetBehavior<EntityBehaviorHealth>();
            hb.Health = hb.MaxHealth;
        }

        float Reduction(string itemCode) => sapi.World.GetItem(new AssetLocation(itemCode)).Attributes["damageReduction"].AsFloat(0);

        float LossFromHit(Entity dog, Entity attacker, float damage)
        {
            HealFully(dog);
            float before = Health(dog);
            Hurt(dog, attacker, damage);
            float loss = before - Health(dog);
            HealFully(dog);
            return loss;
        }

        string BagInvId(Entity dog, int slotIndex) => "mountedbaginv-" + slotIndex + "-" + dog.EntityId;

        ItemStack[] BagContents(Entity dog)
        {
            ItemStack bag = GearSlot(dog, "BackPackAP")?.Itemstack;
            return bag?.Collectible.GetCollectibleInterface<IHeldBag>()?.GetContents(bag, sapi.World) ?? Array.Empty<ItemStack>();
        }

        string DescribeBag(Entity dog) => string.Join(" | ", BagContents(dog).Select((s, i) => s == null ? null : i + ":" + s.StackSize + "x" + s.Collectible.Code).Where(s => s != null));

        /// <summary>Opens the worn backpack the way the client GUI does and returns the server-side inventory.</summary>
        IEnumerable<Wait> OpenBag(Bot b, Entity dog, Action<IInventory> result)
        {
            int slotIndex = dog.GetBehavior<EntityBehaviorAttachable>().GetSlotIndexFromSelectionBoxIndex(BoxIndexFor(dog, "BackPackAP") - 1);
            foreach (var w in StandNextTo(b, dog)) yield return w;
            foreach (var w in Click(b, dog, "BackPackAP", 100)) yield return w;
            b.EntityPacket(dog, 1001 + (slotIndex << 11));
            InventoryBase inv = null;
            yield return Wait.Until_(() => b.Player.InventoryManager.GetInventory(BagInvId(dog, slotIndex), out inv) && inv != null && inv.HasOpened(b.Player), 1500);
            bool opened = inv != null && inv.HasOpened(b.Player);
            result(opened ? inv : null);
        }

        /// <summary>
        /// A plain left click on a slot of a creature dialog, as GuiDialogCreatureContents sends it: an entity packet whose
        /// id is 7 plus the dialog's offset (the gear slot index shifted by 11 for a bag, 0 for the carcass dialog).
        /// </summary>
        void DialogClick(Bot b, Entity dog, int packetIdOffset, IInventory inv, int slot)
        {
            var click = new Packet_Client
            {
                Id = Packet_ClientIdEnum.ActivateInventorySlot,
                ActivateInventorySlot = new Packet_ActivateInventorySlot
                {
                    MouseButton = (int)EnumMouseButton.Left, TargetInventoryId = inv.InventoryID, TargetSlot = slot,
                    TargetLastChanged = ((InventoryBase)inv).LastChanged, Modifiers = 0, Priority = (int)EnumMergePriority.AutoMerge
                }
            };
            b.EntityPacket(dog, 7 + packetIdOffset, Packet_ClientSerializer.SerializeToBytes(click));
        }

        void BagMove(Bot b, Entity dog, IInventory from, int fromSlot, IInventory to, int toSlot, int quantity)
        {
            int slotIndex = dog.GetBehavior<EntityBehaviorAttachable>().GetSlotIndexFromSelectionBoxIndex(BoxIndexFor(dog, "BackPackAP") - 1);
            b.EntityPacket(dog, 8 + (slotIndex << 11), Packet_ClientSerializer.SerializeToBytes(b.MoveItemPacket(from, fromSlot, to, toSlot, quantity)));
        }

        IEnumerator<Wait> Scenario_gear()
        {
            var a = Join("WttA"); var b = Join("WttB");
            foreach (var w in JoinSurvival(a, b)) yield return w;
            if (!a.Playing || !b.Playing) yield break;

            Vec3d home = Ground(Spawnpoint.X + 6, Spawnpoint.Z + 6);
            foreach (var w in MoveTo(a, home)) yield return w;
            foreach (var w in MoveTo(b, home)) yield return w;

            Entity dog = Spawn("wolftaming:dog-wolf-male", Ground(home.X + 3, home.Z), "geardog");
            Entity corgi = Spawn("wolftaming:dog-corgi-male", Ground(home.X - 3, home.Z), "gearcorgi");
            foreach (var w in WaitForBoxes(dog)) yield return w;
            foreach (var w in WaitForBoxes(corgi)) yield return w;

            foreach (var w in Equip(a, dog, Collar1, "CollarAP")) yield return w;
            Check("A owns the test dog", OwnerUid(dog) == a.Uid);
            int flute = Give(a, DogFlute);
            foreach (var w in Hold(a, flute)) yield return w;
            a.SetToolMode(0);
            yield return Wait.For("dog set to Passive so it stays put while it is hit", () => Stance(dog) == 0, 3000);

            // ---------------------------------------------------------------- armor and helmet reduce damage
            const float hit = 4f;
            yield return Wait.Ms(1200);
            float bare = LossFromHit(dog, b.Entity, hit);
            Check("unarmored dog takes the full hit", Math.Abs(bare - hit) < 0.01f, bare.ToString("0.###"));

            float ra = Reduction(Armor), rh = Reduction(Helmet);
            foreach (var w in Equip(a, dog, Armor, "ArmorAP")) yield return w;
            yield return Wait.Ms(1200);
            float withArmor = LossFromHit(dog, b.Entity, hit);
            Check("pelt armor reduces damage by its damageReduction (" + ra + ")", GearCode(dog, "ArmorAP") == Armor && Math.Abs(withArmor - hit * (1 - ra)) < 0.01f, withArmor.ToString("0.###"));

            foreach (var w in Equip(a, dog, Helmet, "HelmetAP")) yield return w;
            yield return Wait.Ms(1200);
            float withBoth = LossFromHit(dog, b.Entity, hit);
            Check("pelt helmet reduces it further (" + rh + ")", GearCode(dog, "HelmetAP") == Helmet && Math.Abs(withBoth - hit * (1 - ra) * (1 - rh)) < 0.01f, withBoth.ToString("0.###"));

            foreach (var w in Strip(a, dog, "ArmorAP")) yield return w;
            foreach (var w in Strip(a, dog, "HelmetAP")) yield return w;
            Check("owner takes armor and helmet off again", GearSlot(dog, "ArmorAP").Empty && GearSlot(dog, "HelmetAP").Empty && HotbarSlotOf(a, "dogarmor-basic") >= 0 && HotbarSlotOf(a, "doghelmet-basic") >= 0);
            ClearHotbar(a);
            flute = Give(a, DogFlute);

            const string ironArmor = "wolftaming:dogarmor-iron", ironHelmet = "wolftaming:doghelmet-iron";
            float ria = Reduction(ironArmor), rih = Reduction(ironHelmet);
            foreach (var w in Equip(a, dog, ironArmor, "ArmorAP")) yield return w;
            foreach (var w in Equip(a, dog, ironHelmet, "HelmetAP")) yield return w;
            yield return Wait.Ms(1200);
            float withIron = LossFromHit(dog, b.Entity, hit);
            Check("iron armor (" + ria + ") and iron helmet (" + rih + ") reduce the hit accordingly", Math.Abs(withIron - hit * (1 - ria) * (1 - rih)) < 0.01f, withIron.ToString("0.###"));
            Note("armor", new { hit, bare, withArmor, withBoth, withIron, reductions = new { peltArmor = ra, peltHelmet = rh, ironArmor = ria, ironHelmet = rih } });

            // a real sword hit from the second player, with and without the iron set
            int falx = Give(b, "game:blade-falx-copper");
            foreach (var w in Hold(b, falx)) yield return w;
            foreach (var w in StandNextTo(b, dog, -1.4)) yield return w;
            yield return Wait.Ms(1200);
            HealFully(dog);
            float h0 = Health(dog);
            b.EntityInteraction(dog, 0, 0);
            yield return Wait.Until_(() => Health(dog) < h0, 3000);
            float swordArmored = h0 - Health(dog);
            foreach (var w in Strip(a, dog, "ArmorAP")) yield return w;
            foreach (var w in Strip(a, dog, "HelmetAP")) yield return w;
            yield return Wait.Ms(1200);
            HealFully(dog);
            foreach (var w in StandNextTo(b, dog, -1.4)) yield return w;
            h0 = Health(dog);
            b.EntityInteraction(dog, 0, 0);
            yield return Wait.Until_(() => Health(dog) < h0, 3000);
            float swordBare = h0 - Health(dog);
            HealFully(dog);
            Check("a real sword hit hurts the armored dog less than the bare dog", swordArmored > 0 && swordBare > swordArmored * 2, "armored " + swordArmored.ToString("0.###") + " vs bare " + swordBare.ToString("0.###"));
            Check("a passive dog does not bite back at the player who hit it", !Fighting(dog));

            // ---------------------------------------------------------------- dogs cannot be healed (a vanilla elk can)
            Entity elk = Spawn("game:tameddeer-elk-male-adult", Ground(home.X + 7, home.Z + 6), "gearelk");
            yield return Wait.Ms(1200);
            var dogHealth = dog.GetBehavior<EntityBehaviorHealth>();
            var elkHealth = elk.GetBehavior<EntityBehaviorHealth>();
            HealFully(dog); HealFully(elk);
            Hurt(dog, b.Entity, 8f); Hurt(elk, b.Entity, 8f);
            a.Entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Injury }, 6f);
            yield return Wait.Ms(300);
            Check("the game's own test for healing items: a hurt elk is healable, a hurt dog is not",
                elkHealth.IsHealable(a.Entity) && !dogHealth.IsHealable(a.Entity) && dogHealth.Health < dogHealth.MaxHealth,
                "elk " + elkHealth.IsHealable(a.Entity) + ", dog " + dogHealth.IsHealable(a.Entity));

            ClearHotbar(a);
            int poultice = Give(a, "game:poultice-linen-horsetail", 4);
            foreach (var w in Hold(a, poultice)) yield return w;
            float gainedOnElk = 0, gainedOnDog = 0, ownerGainWithDog = 0;
            foreach (Entity target in new[] { elk, dog })
            {
                foreach (var w in StandNextTo(a, target)) yield return w;
                a.LookAt(target.Pos.XYZ.Add(0, target.SelectionBox.Y2 * 0.5, 0));
                yield return Wait.Ms(400);
                float targetBefore = Health(target), ownerBefore = Health(a.Entity);
                int stackBefore = Hotbar(a, poultice).StackSize;
                a.Key(EnumEntityAction.CtrlKey, true);
                yield return Wait.Ms(100);
                a.HandInteraction(EnumHandInteractNw.StartHeldItemUse, EnumHandInteract.HeldItemInteract, target);
                yield return Wait.Until_(() => Hotbar(a, poultice).StackSize < stackBefore, 6000);      // applied after 3 s
                a.HandInteraction(EnumHandInteractNw.StopHeldItemUse, EnumHandInteract.HeldItemInteract, target, -1, false, 0);
                a.Key(EnumEntityAction.CtrlKey, false);
                yield return Wait.Ms(11500);             // the poultice heals over 10 s
                if (target == elk) gainedOnElk = Health(elk) - targetBefore;
                else { gainedOnDog = Health(dog) - targetBefore; ownerGainWithDog = Health(a.Entity) - ownerBefore; }
            }
            Note("poultice", new { gainedOnElk, gainedOnDog, ownerGainWithDog });
            Check("a poultice applied to the elk heals the elk", gainedOnElk > 2, gainedOnElk.ToString("0.00"));
            Check("a poultice applied to the dog does not heal the dog (it goes to the player instead, as on any animal that cannot be healed)",
                gainedOnDog < 1 && ownerGainWithDog > 2, "dog +" + gainedOnDog.ToString("0.00") + ", player +" + ownerGainWithDog.ToString("0.00"));
            elk.Die(EnumDespawnReason.Removed);
            HealFully(dog); HealFully(a.Entity);
            ClearHotbar(a);
            flute = Give(a, DogFlute);

            // ---------------------------------------------------------------- corgi: collar-only layout
            foreach (var w in Equip(a, corgi, Scarf, "CollarAP")) yield return w;
            Check("corgi accepts a scarf", GearCode(corgi, "CollarAP") == Scarf);
            Check("corgi has exactly one gear slot", corgi.GetBehavior<EntityBehaviorAttachable>().Inventory.Count == 1 && BoxIndexFor(corgi, "ArmorAP") < 0 && BoxIndexFor(corgi, "BackPackAP") < 0);
            // a client that sends a gear slot the corgi does not have must not break anything
            int arm = Give(a, Armor);
            foreach (var w in Hold(a, arm)) yield return w;
            foreach (var w in StandNextTo(a, corgi)) yield return w;
            a.Key(EnumEntityAction.CtrlKey, true);
            a.EntityInteraction(corgi, 1, 2); a.EntityInteraction(corgi, 1, 7);
            yield return Wait.Ms(400);
            a.Key(EnumEntityAction.CtrlKey, false);
            Check("armor cannot be put on a corgi, even with a made-up slot index", HotbarSlotOf(a, "dogarmor-basic") >= 0 && a.Playing && corgi.GetBehavior<EntityBehaviorAttachable>().Inventory.Count == 1);
            ClearHotbar(a);
            flute = Give(a, DogFlute);

            // The vanilla selectionboxes behavior names the gear spot under the crosshair in the look-at text with
            // this key, and shows the raw key when no translation matches.
            string[] unnamed = sapi.World.EntityTypes
                .Where(t => t.Code.Domain == "wolftaming" && t.Code.Path.StartsWith("dog-") && !t.Code.Path.EndsWith("-pup"))
                .SelectMany(t => new[] { "BackPackAP", "ArmorAP", "HelmetAP", "CollarAP" }.Select(ap => "creature-" + t.Code.ToShortString() + "-selectionbox-" + ap))
                .Where(key => Lang.GetMatching(key) == key).ToArray();
            Check("every gear spot of every breed has a name for the look-at text", unnamed.Length == 0 && Lang.GetMatching("creature-" + dog.Code.ToShortString() + "-selectionbox-CollarAP") == "Collar spot", string.Join(", ", unnamed.Take(3)));

            // ---------------------------------------------------------------- backpack
            foreach (var w in Equip(a, dog, Backpack, "BackPackAP")) yield return w;
            Check("owner attaches the backpack", GearCode(dog, "BackPackAP") == Backpack);
            IInventory bag = null;
            foreach (var w in OpenBag(a, dog, r => bag = r)) yield return w;
            Check("owner opens the backpack", bag != null);
            if (bag == null) yield break;
            Check("the backpack has its 8 slots", bag.Count == 8, bag.Count.ToString());

            int s1 = Give(a, "game:bone", 5), s2 = Give(a, "game:flint", 3), s3 = Give(a, "game:stick", 7);
            var hot = a.Player.InventoryManager.GetHotbarInventory();
            BagMove(a, dog, hot, s1, bag, 0, 5);
            BagMove(a, dog, hot, s2, bag, 3, 3);
            BagMove(a, dog, hot, s3, bag, 7, 7);
            yield return Wait.For("items stored in bag slots 0, 3 and 7", () => Code(bag[0]) == "game:bone" && bag[0].StackSize == 5 && Code(bag[3]) == "game:flint" && bag[3].StackSize == 3 && Code(bag[7]) == "game:stick" && bag[7].StackSize == 7, 3000);
            int slotIndex = dog.GetBehavior<EntityBehaviorAttachable>().GetSlotIndexFromSelectionBoxIndex(BoxIndexFor(dog, "BackPackAP") - 1);
            a.InvOpenClose(BagInvId(dog, slotIndex), false);
            yield return Wait.Until_(() => !bag.HasOpened(a.Player), 3000);
            string stored = DescribeBag(dog);
            Note("bagContents", stored);
            Check("contents are held by the backpack item on the dog", stored == "0:5xgame:bone | 3:3xgame:flint | 7:7xgame:stick", stored);

            // another player cannot get at the bag
            ClearHotbar(b);
            IInventory bagForB = null;
            foreach (var w in OpenBag(b, dog, r => bagForB = r)) yield return w;
            Check("second player cannot open the backpack", bagForB == null && !bag.HasOpened(b.Player));
            Check("second player is told it is not their dog", SawMessage(b, "wolftaming-notyourdog"));
            BagMove(b, dog, bag, 0, b.Player.InventoryManager.GetHotbarInventory(), 0, 5);
            yield return Wait.Ms(500);
            Check("second player cannot take items out with a forged packet", DescribeBag(dog) == stored && Enumerable.Range(0, 10).All(i => Hotbar(b, i).Empty), DescribeBag(dog));
            foreach (var w in Strip(b, dog, "BackPackAP")) yield return w;
            Check("second player cannot strip the backpack", GearCode(dog, "BackPackAP") == Backpack && Enumerable.Range(0, 10).All(i => Hotbar(b, i).Empty));

            // a filled backpack stays on (vanilla rule), and the player is told why
            foreach (var w in Strip(a, dog, "BackPackAP")) yield return w;
            Check("a filled backpack cannot be taken off, nothing is lost", GearCode(dog, "BackPackAP") == Backpack && DescribeBag(dog) == stored);
            Check("owner is told to empty it first", SawMessage(a, "wolftaming-bagnotempty"));

            // releasing and re-claiming the dog does not touch the contents
            foreach (var w in Strip(a, dog, "CollarAP")) yield return w;
            Check("collar off: dog released, backpack and contents untouched", OwnerUid(dog) == null && DescribeBag(dog) == stored);
            // while it is unowned anybody may look into the bag; that session must end when the dog is claimed
            IInventory strayBag = null;
            foreach (var w in OpenBag(b, dog, r => strayBag = r)) yield return w;
            Check("an unowned dog's backpack can be opened by anyone", strayBag != null);
            foreach (var w in Equip(a, dog, Collar1, "CollarAP")) yield return w;
            Check("collar back on: A owns the dog again", OwnerUid(dog) == a.Uid);
            Check("claiming the dog closes the bag for a player who still had it open", strayBag != null && !strayBag.HasOpened(b.Player));
            if (strayBag != null)
            {
                // a plain inventory packet (not wrapped as an entity packet) for the inventory id the client still knows
                b.Send(b.MoveItemPacket(strayBag, 0, b.Player.InventoryManager.GetHotbarInventory(), 0, 5));
                yield return Wait.Ms(500);
                Check("the stale bag session cannot be used to take items", DescribeBag(dog) == stored && Enumerable.Range(0, 10).All(i => Hotbar(b, i).Empty), DescribeBag(dog));
            }

            // ---------------------------------------------------------------- another player cannot command the dog
            foreach (var w in Hold(a, flute)) yield return w;
            a.SetToolMode(2);
            yield return Wait.For("owner sets Protective after re-claiming", () => Stance(dog) == 2, 3000);
            int bFlute = Give(b, DogFlute);
            foreach (var w in Hold(b, bFlute)) yield return w;
            b.SetToolMode(3); b.SetToolMode(0); b.SetToolMode(ToolStay); b.SetToolMode(ToolCallOff); b.SetToolMode(ToolAttack);
            yield return Wait.Ms(500);
            Check("second player's flute does not change the dog's stance or make it stay", Stance(dog) == 2 && Follows(dog), Stance(dog).ToString());
            Check("second player is told they have no dog", SawMessage(b, "wolftaming-nodog"));
            // forged tool mode values are ignored
            foreach (var w in Hold(a, flute)) yield return w;
            a.SetToolMode(99); a.SetToolMode(-5);
            yield return Wait.Ms(300);
            Check("out-of-range tool modes are ignored", Stance(dog) == 2 && a.Playing);

            dog.WatchedAttributes.SetString("wttBag", stored);
            foreach (var w in LeaveAll()) yield return w;
        }

        /// <summary>Second boot: gear and bag contents survived; the owner can now empty and remove the bag.</summary>
        IEnumerator<Wait> Scenario_gear2()
        {
            var a = Join("WttA"); var b = Join("WttB");
            foreach (var w in JoinSurvival(a, b)) yield return w;
            if (!a.Playing || !b.Playing) yield break;

            Entity dog = null;
            yield return Wait.For("dog loaded after the restart", () => (dog = FindTagged("geardog")) != null, 30000);
            if (dog == null) yield break;
            foreach (var w in WaitForBoxes(dog)) yield return w;

            string stored = dog.WatchedAttributes.GetString("wttBag");
            Check("restart: backpack still attached", GearCode(dog, "BackPackAP") == Backpack);
            Check("restart: backpack contents are exactly as stored", DescribeBag(dog) == stored, DescribeBag(dog));
            Check("restart: dog still owned by A, stance still Protective", OwnerUid(dog) == a.Uid && Stance(dog) == 2);

            IInventory bagForB = null;
            foreach (var w in OpenBag(b, dog, r => bagForB = r)) yield return w;
            Check("restart: second player still cannot open the backpack", bagForB == null);

            IInventory bag = null;
            foreach (var w in OpenBag(a, dog, r => bag = r)) yield return w;
            Check("restart: owner opens the backpack and sees the items", bag != null && bag.Count == 8 && Code(bag[0]) == "game:bone" && bag[0].StackSize == 5 && Code(bag[7]) == "game:stick" && bag[7].StackSize == 7);
            if (bag == null) yield break;

            ClearHotbar(a);
            var hot = a.Player.InventoryManager.GetHotbarInventory();
            BagMove(a, dog, bag, 0, hot, 0, 5);
            BagMove(a, dog, bag, 3, hot, 1, 3);
            BagMove(a, dog, bag, 7, hot, 2, 7);
            yield return Wait.For("owner takes everything out again", () => Code(hot[0]) == "game:bone" && hot[0].StackSize == 5 && Code(hot[1]) == "game:flint" && hot[1].StackSize == 3 && Code(hot[2]) == "game:stick" && hot[2].StackSize == 7, 3000);
            int slotIndex = dog.GetBehavior<EntityBehaviorAttachable>().GetSlotIndexFromSelectionBoxIndex(BoxIndexFor(dog, "BackPackAP") - 1);
            a.InvOpenClose(BagInvId(dog, slotIndex), false);
            yield return Wait.Ms(300);
            foreach (var w in Strip(a, dog, "BackPackAP")) yield return w;
            Check("the emptied backpack comes off", GearSlot(dog, "BackPackAP").Empty && HotbarSlotOf(a, "dogbackpack") >= 0);

            // ---------------------------------------------------------------- a dead, harvested dog that still wears a filled backpack
            // The backpack is gear slot 0, so the clicks in its dialog carry the same packet ids as the clicks in the
            // carcass dialog of the same animal (an elk's bags sit in later slots and get an id offset).
            foreach (var w in Equip(a, dog, Backpack, "BackPackAP")) yield return w;
            foreach (var w in OpenBag(a, dog, r => bag = r)) yield return w;
            if (bag == null) { Check("backpack back on for the carcass test", false); yield break; }
            ClearHotbar(a);
            int flints = Give(a, "game:flint", 4);
            BagMove(a, dog, hot, flints, bag, 0, 4);
            yield return Wait.Until_(() => Code(bag[0]) == "game:flint", 3000);
            a.InvOpenClose(BagInvId(dog, slotIndex), false);
            yield return Wait.Until_(() => !bag.HasOpened(a.Player), 3000);

            Hurt(dog, b.Entity, 9999);
            yield return Wait.Until_(() => !dog.Alive, 3000);
            var carcass = dog.GetBehavior<EntityBehaviorHarvestable>();
            carcass.SetHarvested(a.Player);   // test staging: stands in for cutting the body up with a knife
            IInventory meat = carcass.Inventory;
            int meatSlot = Enumerable.Range(0, meat.Count).Where(i => !meat[i].Empty).DefaultIfEmpty(-1).First();
            Check("the dog is dead, harvested, and still wears the filled backpack", !dog.Alive && carcass.IsHarvested && meatSlot >= 0 && DescribeBag(dog) == "0:4xgame:flint", DescribeBag(dog));
            if (meatSlot < 0) yield break;
            string meatCode = Code(meat[meatSlot]); int meatCount = meat[meatSlot].StackSize;

            foreach (var w in StandNextTo(a, dog)) yield return w;
            foreach (var w in Click(a, dog)) yield return w;                       // right click on the body: the carcass dialog
            foreach (var w in OpenBag(a, dog, r => bag = r)) yield return w;       // right click on the backpack: its dialog as well
            Check("carcass and backpack of the dead dog are open at the same time", bag != null && ((InventoryBase)meat).HasOpened(a.Player) && bag.HasOpened(a.Player));
            if (bag == null) yield break;
            ItemSlot mouse = a.Player.InventoryManager.MouseItemSlot;

            DialogClick(a, dog, slotIndex << 11, bag, 0);
            yield return Wait.Until_(() => !mouse.Empty, 2000);
            Check("a click in the backpack dialog takes the item out of the backpack, not out of the carcass",
                Code(mouse) == "game:flint" && mouse.StackSize == 4 && bag[0].Empty && Code(meat[meatSlot]) == meatCode && meat[meatSlot].StackSize == meatCount,
                "mouse " + (mouse.Empty ? "empty" : mouse.StackSize + "x" + Code(mouse)) + "; bag " + DescribeBag(dog) + "; carcass slot " + (meat[meatSlot].Empty ? "empty" : meat[meatSlot].StackSize + "x" + Code(meat[meatSlot])));
            DialogClick(a, dog, slotIndex << 11, bag, 5);
            yield return Wait.Until_(() => mouse.Empty, 2000);
            Check("a second click puts it into another backpack slot", mouse.Empty && Code(bag[5]) == "game:flint" && bag[5].StackSize == 4 && DescribeBag(dog) == "5:4xgame:flint", DescribeBag(dog));

            DialogClick(a, dog, 0, meat, meatSlot);
            yield return Wait.Until_(() => !mouse.Empty, 2000);
            Check("a click in the carcass dialog takes from the carcass, not from the backpack",
                Code(mouse) == meatCode && mouse.StackSize == meatCount && meat[meatSlot].Empty && DescribeBag(dog) == "5:4xgame:flint",
                "mouse " + (mouse.Empty ? "empty" : mouse.StackSize + "x" + Code(mouse)) + "; bag " + DescribeBag(dog));
            DialogClick(a, dog, 0, meat, meatSlot);
            yield return Wait.Until_(() => mouse.Empty, 2000);

            BagMove(a, dog, bag, 5, hot, 0, 4);
            yield return Wait.Until_(() => Code(hot[0]) == "game:flint", 3000);
            a.InvOpenClose(BagInvId(dog, slotIndex), false);
            a.InvOpenClose(meat.InventoryID, false);
            yield return Wait.Ms(300);
            foreach (var w in Strip(a, dog, "BackPackAP")) yield return w;
            Check("the backpack of the dead dog can be emptied and taken off", Code(hot[0]) == "game:flint" && hot[0].StackSize == 4 && GearSlot(dog, "BackPackAP").Empty && HotbarSlotOf(a, "dogbackpack") >= 0);

            foreach (var w in LeaveAll()) yield return w;
        }
    }
}
