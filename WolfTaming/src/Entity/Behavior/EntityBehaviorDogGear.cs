using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The dog's gear slots (collar or scarf, and on most breeds backpack, armor and helmet). It is the vanilla
    /// "attachable" behavior, so items attach, render, open as bags and save exactly as they do on an elk.
    /// On top of that it enforces the collar rules:
    ///   - a real collar in the collar slot is what makes a dog owned, and nothing else does;
    ///   - a player can own one collared dog at a time;
    ///   - only the owner may equip, strip or open the bag of an owned dog;
    ///   - armor and helmets reduce the damage the dog takes.
    /// All decisions are made on the server. The client runs the same checks only to avoid a visible misprediction.
    /// </summary>
    public class EntityBehaviorDogGear : EntityBehaviorAttachable
    {
        // The base class keeps its slot configuration internal, so this is our own copy of the same JSON.
        private WearableSlotConfig[] slotConfigs = Array.Empty<WearableSlotConfig>();

        public EntityBehaviorDogGear(Entity entity) : base(entity)
        {
        }

        public override void Initialize(EntityProperties properties, JsonObject attributes)
        {
            slotConfigs = attributes["wearableSlots"].AsObject<WearableSlotConfig[]>() ?? Array.Empty<WearableSlotConfig>();
            base.Initialize(properties, attributes);
        }

        public override void AfterInitialized(bool onFirstSpawn)
        {
            base.AfterInitialized(onFirstSpawn);
            if (entity.World.Side != EnumAppSide.Server || !entity.Alive) return;

            // Repair anything that does not match the rule "owned if and only if a collar is worn".
            string ownerUid = DogCommon.GetOwnerUid(entity);
            if (ownerUid != null && !WearsCollar)
            {
                Release(null);
                ownerUid = null;
            }

            if (ownerUid == null) entity.WatchedAttributes.RemoveAttribute(DogCommon.CollarOwnerAttribute);
            else entity.WatchedAttributes.SetString(DogCommon.CollarOwnerAttribute, ownerUid);
        }

        #region Collar and ownership

        public static bool IsClaimCollar(ItemStack stack)
        {
            return stack?.Collectible is ItemDogCollar;
        }

        private int CollarSlotIndex
        {
            get
            {
                for (int i = 0; i < slotConfigs.Length; i++)
                {
                    if (slotConfigs[i].CanHold(DogCommon.CollarCategory)) return i;
                }
                return -1;
            }
        }

        /// <summary>True while a real collar (not a scarf) sits in the collar slot.</summary>
        public bool WearsCollar
        {
            get
            {
                int index = CollarSlotIndex;
                return index >= 0 && inv != null && index < inv.Count && IsClaimCollar(inv[index].Itemstack);
            }
        }

        private ModSystemEntityOwnership Ownership => entity.Api.ModLoader.GetModSystem<ModSystemEntityOwnership>();

        private string OwnershipGroupCode => entity.GetBehavior<EntityBehaviorOwnable>()?.Group;

        /// <summary>
        /// Who may touch the gear: everybody while the dog is unowned, only the owner once it is owned,
        /// and only the last owner once it is dead.
        /// </summary>
        public bool MayAccess(EntityPlayer player)
        {
            if (player == null) return false;

            if (!entity.Alive)
            {
                string lastOwnerUid = entity.WatchedAttributes.GetString(DogCommon.CollarOwnerAttribute);
                return lastOwnerUid == null || lastOwnerUid == player.PlayerUID;
            }

            string ownerUid = DogCommon.GetOwnerUid(entity);
            return ownerUid == null || ownerUid == player.PlayerUID;
        }

        /// <summary>
        /// Checks whether the player may claim this dog right now. Returns null if so, otherwise an error code.
        /// A player who already owns a collared dog is refused, also when that dog is far away and not loaded.
        /// </summary>
        public string GetClaimError(EntityPlayer player)
        {
            if (!entity.Alive) return "claim-dead";

            string group = OwnershipGroupCode;
            if (group == null) return "claim-notclaimable";

            string ownerUid = DogCommon.GetOwnerUid(entity);
            if (ownerUid != null) return ownerUid == player.PlayerUID ? null : "notyourdog";

            ModSystemEntityOwnership ownership = Ownership;
            EntityOwnership existing = null;

            if (entity.Api.Side == EnumAppSide.Server)
            {
                if (ownership.OwnerShipsByPlayerUid == null) return "claim-notclaimable";
                if (ownership.OwnerShipsByPlayerUid.TryGetValue(player.PlayerUID, out var byGroup) && byGroup != null)
                {
                    byGroup.TryGetValue(group, out existing);
                }

                if (existing != null && existing.EntityId != entity.EntityId && IsStaleRecord(existing, player.PlayerUID))
                {
                    byGroup.Remove(group);
                    ResendOwnerships(player.Player as IServerPlayer, byGroup);
                    existing = null;
                }
            }
            else
            {
                ownership.SelfOwnerShips?.TryGetValue(group, out existing);
            }

            if (existing != null && existing.EntityId != entity.EntityId) return "claim-alreadyowndog";
            return null;
        }

        /// <summary>
        /// A record is only treated as stale when its dog is loaded and visibly no longer this player's dog.
        /// A dog that is merely far away keeps its owner.
        /// </summary>
        private bool IsStaleRecord(EntityOwnership record, string playerUid)
        {
            Entity other = entity.World.GetEntityById(record.EntityId);
            if (other == null) return false;
            return !other.Alive || DogCommon.GetOwnerUid(other) != playerUid;
        }

        private void ResendOwnerships(IServerPlayer player, System.Collections.Generic.Dictionary<string, EntityOwnership> byGroup)
        {
            if (player == null || entity.Api is not ICoreServerAPI sapi) return;
            sapi.Network.GetChannel("entityownership")?.SendPacket(new EntityOwnershipPacket() { OwnerShipByGroup = byGroup }, player);
        }

        private void Claim(EntityPlayer player)
        {
            Ownership.ClaimOwnership(entity, player);
            if (DogCommon.GetOwnerUid(entity) != player.PlayerUID) return;

            entity.WatchedAttributes.SetString(DogCommon.CollarOwnerAttribute, player.PlayerUID);
            entity.GetBehavior<EntityBehaviorDogCompanion>()?.OnClaimed();
            CloseForeignBagSessions();
            DogCommon.SendInfo(player.Player as IServerPlayer, "claimed");
        }

        /// <summary>
        /// While a dog is unowned anybody may look into its backpack. The moment it is claimed, a bag dialog
        /// that somebody else still has open is closed on the server, so it cannot be used to reach the items.
        /// </summary>
        private void CloseForeignBagSessions()
        {
            if (entity.World.Side != EnumAppSide.Server || inv == null) return;

            for (int i = 0; i < inv.Count; i++)
            {
                ItemStack stack = inv[i].Itemstack;
                InventoryGeneric bagInventory = stack?.Collectible.GetBehavior<CollectibleBehaviorHeldBag>()?.getContainerWorkspace(i, entity)?.WrapperInv;
                if (bagInventory?.openedByPlayerGUIds == null) continue;

                foreach (string uid in new System.Collections.Generic.List<string>(bagInventory.openedByPlayerGUIds))
                {
                    IPlayer other = entity.World.PlayerByUid(uid);
                    if (other == null || MayAccess(other.Entity)) continue;
                    other.InventoryManager.CloseInventoryAndSync(bagInventory);
                }
            }
        }

        private void Release(EntityPlayer byPlayer)
        {
            Ownership.RemoveOwnership(entity);
            // RemoveOwnership only acts when the registry still points at this dog. Make sure the dog itself is free either way.
            entity.WatchedAttributes.RemoveAttribute("ownedby");
            entity.WatchedAttributes.RemoveAttribute(DogCommon.CollarOwnerAttribute);
            entity.GetBehavior<EntityBehaviorDogCompanion>()?.OnReleased();
            DogCommon.SendInfo(byPlayer?.Player as IServerPlayer, "released");
        }

        /// <summary>
        /// Brings ownership in line with what the dog is wearing after the gear changed. Server side only.
        /// A claim only happens when this very interaction put a collar on (putCollarOn); a stray that
        /// already wears a collar is not claimed by touching its other gear.
        /// </summary>
        private void ReconcileOwnership(EntityPlayer byPlayer, bool putCollarOn)
        {
            if (entity.World.Side != EnumAppSide.Server || !entity.Alive) return;

            bool wearsCollar = WearsCollar;
            string ownerUid = DogCommon.GetOwnerUid(entity);

            if (wearsCollar && ownerUid == null && byPlayer != null && putCollarOn)
            {
                if (GetClaimError(byPlayer) == null) Claim(byPlayer);
            }
            else if (!wearsCollar && ownerUid != null)
            {
                Release(byPlayer);
            }
        }

        #endregion

        #region Interaction

        public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode, ref EnumHandling handled)
        {
            if (byEntity is not EntityPlayer player) return;

            int seleBox = player.EntitySelection?.SelectionBoxIndex ?? -1;
            if (seleBox <= 0) return;                               // the body itself, not a gear slot
            if (mode != EnumInteractMode.Interact) return;          // attacks are never swallowed by gear slots

            var boxes = entity.GetBehavior<EntityBehaviorSelectionBoxes>()?.selectionBoxes;
            if (boxes == null || seleBox - 1 >= boxes.Length) return;

            int slotIndex = GetSlotIndexFromSelectionBoxIndex(seleBox - 1);
            if (slotIndex < 0 || slotIndex >= slotConfigs.Length || slotIndex >= inv.Count) return;

            ItemSlot gearSlot = inv[slotIndex];
            bool server = entity.World.Side == EnumAppSide.Server;
            IServerPlayer serverPlayer = player.Player as IServerPlayer;

            EntityControls controls = byEntity.MountedOn?.Controls ?? byEntity.Controls;
            bool attachKey = UseShiftAttach ? controls.ShiftKey : controls.CtrlKey;
            bool handEmpty = itemslot == null || itemslot.Empty;
            bool collarInHandForThisSlot = false;

            // 1. An owned dog's gear belongs to its owner: no equipping, stripping or looking into the bag.
            if (!MayAccess(player))
            {
                if (attachKey || !gearSlot.Empty)
                {
                    if (server) DogCommon.SendError(serverPlayer, "notyourdog");
                    handled = EnumHandling.PreventSubsequent;
                }
                return;
            }

            if (attachKey)
            {
                if (!handEmpty)
                {
                    string category = IAttachableToEntity.FromCollectible(itemslot.Itemstack.Collectible)?.GetCategoryCode(itemslot.Itemstack);
                    bool fitsSlot = category != null && slotConfigs[slotIndex].CanHold(category);

                    if (fitsSlot)
                    {
                        if (!entity.Alive)
                        {
                            handled = EnumHandling.PreventSubsequent;
                            return;
                        }

                        bool collarSlot = category == DogCommon.CollarCategory;
                        bool owned = DogCommon.GetOwnerUid(entity) != null;

                        collarInHandForThisSlot = collarSlot && IsClaimCollar(itemslot.Itemstack);

                        if (collarSlot)
                        {
                            // 2. Claiming comes first: a collar may go onto a dog nobody owns, but only if
                            //    this player has no other dog. Checked before the item leaves the hand.
                            if (IsClaimCollar(itemslot.Itemstack) && !owned)
                            {
                                string claimError = GetClaimError(player);
                                if (claimError != null)
                                {
                                    if (server) DogCommon.SendError(serverPlayer, claimError);
                                    handled = EnumHandling.PreventSubsequent;
                                    return;
                                }
                            }

                            // 3. Something is already worn there: swap in place, so replacing one collar
                            //    with another never leaves the dog unowned in between.
                            if (!gearSlot.Empty)
                            {
                                handled = EnumHandling.PreventSubsequent;
                                if (server)
                                {
                                    SwapCollarSlot(player, itemslot, gearSlot, slotIndex);
                                    ReconcileOwnership(player, collarInHandForThisSlot);
                                }
                                return;
                            }
                        }
                        else if (!owned)
                        {
                            // 4. All other gear is for owned dogs only.
                            if (server) DogCommon.SendError(serverPlayer, "collarfirst");
                            handled = EnumHandling.PreventSubsequent;
                            return;
                        }
                    }
                }
                else if (!gearSlot.Empty && IsFilledBag(gearSlot.Itemstack))
                {
                    // The vanilla rule stands (a bag must be emptied before it comes off), but say so.
                    if (server) DogCommon.SendError(serverPlayer, "bagnotempty");
                    handled = EnumHandling.PreventSubsequent;
                    return;
                }
            }

            bool woreCollar = WearsCollar;

            base.OnInteract(byEntity, itemslot, hitPosition, mode, ref handled);

            if (server && attachKey) ReconcileOwnership(player, collarInHandForThisSlot && !woreCollar);
        }

        private static bool IsFilledBag(ItemStack stack)
        {
            var bag = stack?.Collectible.GetCollectibleInterface<IHeldBag>();
            return bag != null && !bag.IsEmpty(stack);
        }

        private void SwapCollarSlot(EntityPlayer player, ItemSlot handSlot, ItemSlot gearSlot, int slotIndex)
        {
            ItemStack oldStack = gearSlot.Itemstack;
            ItemStack newStack = handSlot.TakeOut(1);
            if (newStack == null) return;

            gearSlot.Itemstack = newStack;
            gearSlot.MarkDirty();

            if (handSlot.Empty)
            {
                handSlot.Itemstack = oldStack;
            }
            else if (!player.TryGiveItemStack(oldStack))
            {
                entity.World.SpawnItemEntity(oldStack, entity.Pos.XYZ.Add(0, 0.5, 0));
            }
            handSlot.MarkDirty();

            entity.World.Logger.Audit("{0} swapped the collar slot of a {1} at {2}, slot {3}: {4} for {5}",
                player.GetName(), entity.Code.ToShortString(), entity.Pos.AsBlockPos, slotIndex, oldStack, newStack);

            storeInv();
            entity.World.PlaySoundAt(GlobalConstants.DefaultBuildSound, entity);
            entity.World.BlockAccessor.GetChunkAtBlockPos(entity.Pos.AsBlockPos)?.MarkModified();
        }

        /// <summary>Every bag packet (open, move items, close) goes through here, so this is the server-side bag lock.</summary>
        public override void OnReceivedClientPacket(IServerPlayer player, int packetid, byte[] data, ref EnumHandling handled)
        {
            if (!MayAccess(player?.Entity)) return;
            base.OnReceivedClientPacket(player, packetid, data, ref handled);
        }

        public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player, ref EnumHandling handled)
        {
            if (!MayAccess(player?.Entity)) return null;
            return base.GetInteractionHelp(world, es, player, ref handled);
        }

        // Nothing may slip gear onto the dog behind the checks above.
        public override bool TryGiveItemStack(ItemStack itemstack, ref EnumHandling handling) => false;

        #endregion

        #region Armor

        public override void OnEntityReceiveDamage(DamageSource damageSource, ref float damage)
        {
            base.OnEntityReceiveDamage(damageSource, ref damage);

            if (damageSource == null || damageSource.SourceEntity == null || damageSource.Type == EnumDamageType.Heal || damage <= 0 || inv == null) return;

            foreach (ItemSlot slot in inv)
            {
                if (slot.Empty) continue;
                float reduction = slot.Itemstack.Collectible.Attributes?["damageReduction"].AsFloat(0) ?? 0;
                if (reduction > 0) damage *= 1 - GameMath.Clamp(reduction, 0, 1);
            }
        }

        #endregion

        public override void OnEntityDespawn(EntityDespawnData despawn)
        {
            // A dog that is removed from the world for good (not merely unloaded) must not keep its owner
            // locked out of claiming another one. Death is already handled by the vanilla ownership system.
            if (entity.World.Side == EnumAppSide.Server && despawn != null
                && despawn.Reason != EnumDespawnReason.Unload
                && despawn.Reason != EnumDespawnReason.Disconnect
                && despawn.Reason != EnumDespawnReason.OutOfRange
                && despawn.Reason != EnumDespawnReason.Death
                && DogCommon.GetOwnerUid(entity) != null)
            {
                Ownership.RemoveOwnership(entity);
            }

            base.OnEntityDespawn(despawn);
        }
    }
}
