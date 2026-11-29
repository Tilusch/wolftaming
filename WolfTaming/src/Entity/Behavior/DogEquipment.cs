using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace WolfTaming;

public class DogEquipment : EntityBehaviorAttachable
{
    public const string OwnershipGroup = "wolftaming:dog";
    private ItemSlot collarSlot;
    private ItemSlot bagSlot;
    private int bagIndex;
    private ModSystemEntityOwnership ownership;
    private AttachedContainerWorkspace bagWorkspace;
    private IPlayer bagUser;

    public DogEquipment(Entity entity) : base(entity) { }

    public static void Register(ICoreAPI api) =>
        api.RegisterEntityBehaviorClass("wolftaming:dogequipment", typeof(DogEquipment));

    public override void Initialize(EntityProperties properties, JsonObject attributes)
    {
        base.Initialize(properties, attributes);
        ownership = Api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
        collarSlot = GetSlotConfigFromAPName("CollarAP");
        bagSlot = GetSlotConfigFromAPName("BackPackAP");
        bagIndex = bagSlot == null ? -1 : Inventory.GetSlotId(bagSlot);
    }

    public override void AfterInitialized(bool onFirstSpawn)
    {
        base.AfterInitialized(onFirstSpawn);
        if (Api.Side == EnumAppSide.Server && !IsCollar(collarSlot.Itemstack))
        {
            ownership.RemoveOwnership(entity);
        }
    }

    private static bool IsCollar(ItemStack stack) =>
        stack?.Collectible.Code.Domain == "wolftaming" && stack.Collectible.FirstCodePart() == "dogcollar";

    private long SavedDogId(string uid)
    {
        if (Api.Side == EnumAppSide.Server &&
            ownership.OwnerShipsByPlayerUid.TryGetValue(uid, out var groups) &&
            groups.TryGetValue(OwnershipGroup, out var record))
        {
            return record.EntityId;
        }
        return 0;
    }

    public static string OwnerUid(Entity dog)
    {
        var uid = dog?.WatchedAttributes.GetTreeAttribute("ownedby")?.GetString("uid");
        var gear = dog?.GetBehavior<DogEquipment>();
        if (uid == null || !IsCollar(gear?.collarSlot?.Itemstack)) return null;
        return gear.Api.Side == EnumAppSide.Client || gear.SavedDogId(uid) == dog.EntityId ? uid : null;
    }

    public static EntityAgent GetOwnedDog(IPlayer player, IWorldAccessor world)
    {
        if (player == null) return null;
        var ownership = world.Api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
        var groups = ownership.SelfOwnerShips;
        if (world.Side == EnumAppSide.Server && !ownership.OwnerShipsByPlayerUid.TryGetValue(player.PlayerUID, out groups)) return null;
        if (!groups.TryGetValue(OwnershipGroup, out var record)) return null;
        var dog = world.GetEntityById(record.EntityId) as EntityAgent;
        return dog?.Alive == true && OwnerUid(dog) == player.PlayerUID ? dog : null;
    }

    // Equipment needs a player to authorize the transfer. The independent mouth slot can still pick up food.
    public override bool TryGiveItemStack(ItemStack stack, ref EnumHandling handling) => false;

    public override void OnInteract(EntityAgent byEntity, ItemSlot hand, Vec3d hitPosition, EnumInteractMode mode, ref EnumHandling handled)
    {
        if (mode != EnumInteractMode.Interact || !entity.Alive || byEntity is not EntityPlayer player ||
            hand.Itemstack?.Collectible is ItemDogBoneFlute) return;

        var box = (player.EntitySelection?.SelectionBoxIndex ?? 0) - 1;
        if (box < 0 || box >= entity.GetBehavior<EntityBehaviorSelectionBoxes>().selectionBoxes.Length) return;
        var slot = GetSlotFromSelectionBoxIndex(box);
        if (slot == null) return;

        var controls = byEntity.MountedOn?.Controls ?? byEntity.Controls;
        var ownerUid = OwnerUid(entity);
        if (slot == collarSlot && controls.CtrlKey)
        {
            handled = EnumHandling.PreventSubsequent;
            if (Api.Side == EnumAppSide.Server) ChangeCollar(player, hand, ownerUid);
            return;
        }

        if (ownerUid != player.PlayerUID) return;
        if (slot == bagSlot && !slot.Empty)
        {
            if (!controls.CtrlKey)
            {
                handled = EnumHandling.PreventSubsequent;
                if (Api.Side == EnumAppSide.Client)
                {
                    OpenBag(player.Player).OnInteract(bagSlot, bagIndex, entity, byEntity, hitPosition);
                }
                return;
            }

            if (hand.Empty)
            {
                handled = EnumHandling.PreventSubsequent;
                CloseBag();
                if (Api.Side == EnumAppSide.Server)
                {
                    // A filled bag cannot go through TryGiveItemStack (survival slots reject nesting).
                    // The selected hotbar slot is empty and the item keeps its serialized contents.
                    hand.Itemstack = bagSlot.TakeOutWhole();
                    hand.MarkDirty();
                    storeInv();
                }
                return;
            }
        }

        base.OnInteract(byEntity, hand, hitPosition, mode, ref handled);
    }

    private void ChangeCollar(EntityPlayer player, ItemSlot hand, string ownerUid)
    {
        bool claiming = ownerUid == null;
        bool newCollar = IsCollar(hand.Itemstack);
        if (claiming)
        {
            if (!newCollar) return;
            long previous = SavedDogId(player.PlayerUID);
            if (previous != 0 && previous != entity.EntityId)
            {
                if (player.Player is IServerPlayer serverPlayer)
                {
                    serverPlayer.SendIngameError("alreadyownsdog", Lang.GetL(serverPlayer.LanguageCode, "wolftaming:alreadyownsdog"));
                }
                return;
            }
        }
        else if (ownerUid != player.PlayerUID) return;

        // TryFlipWith validates both slots before transferring either item, including swapping a scarf.
        if (!collarSlot.TryFlipWith(hand)) return;
        if (claiming)
        {
            ownership.ClaimOwnership(entity, player);
        }
        else if (!newCollar)
        {
            CloseBag();
            ownership.RemoveOwnership(entity);
        }

        if (claiming || !newCollar) entity.GetBehavior<DogCombat>()?.ResetOwnership();
        storeInv();
        Api.World.PlaySoundAt(GlobalConstants.DefaultBuildSound, entity, player.Player);
    }

    private AttachedContainerWorkspace OpenBag(IPlayer player)
    {
        bagUser = player;
        return bagWorkspace ??= new AttachedContainerWorkspace(entity, storeInv);
    }

    private void CloseBag()
    {
        bagWorkspace?.Close(bagUser);
        bagUser = null;
        bagWorkspace = null;
    }

    public override void OnReceivedClientPacket(IServerPlayer player, int packetid, byte[] data, ref EnumHandling handled)
    {
        // The attached GUI sends inventory packets independently of OnInteract.
        if (bagSlot?.Empty != false || packetid >> CollectibleBehaviorHeldBag.PacketIdBitShift != bagIndex) return;
        if (!entity.Alive || OwnerUid(entity) != player.PlayerUID) return;
        var access = new Entity.CachedAccessPerms(entity, player);
        if (!access.IsInteractingPlayerAllowedTo(EnumBlockAccessFlags.None, true, "dog backpack")) return;

        int message = packetid & ((1 << CollectibleBehaviorHeldBag.PacketIdBitShift) - 1);
        if (message == (int)AttachedContainerWorkspace.EntityClientPacketId.OpenAttachedInventory)
        {
            OpenBag(player);
        }
        bagWorkspace?.OnReceivedClientPacket(player, message, data, bagSlot, bagIndex, ref handled);
    }

    public override void OnGameTick(float deltaTime)
    {
        base.OnGameTick(deltaTime);
        if (bagUser == null) return;
        if (bagWorkspace.WrapperInv?.HasOpened(bagUser) != true)
        {
            bagUser = null;
            bagWorkspace = null;
        }
        else if (bagSlot.Empty || OwnerUid(entity) != bagUser.PlayerUID) CloseBag();
    }

    public override void OnEntityDespawn(EntityDespawnData despawn)
    {
        CloseBag();
        base.OnEntityDespawn(despawn);
    }

    public override void OnEntityDeath(DamageSource damageSourceForDeath)
    {
        CloseBag();
        base.OnEntityDeath(damageSourceForDeath);
        // Vanilla ModSystemEntityOwnership releases the saved group in OnEntityDeath.
    }

    public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player, ref EnumHandling handled)
    {
        int box = es.SelectionBoxIndex - 1;
        if (!entity.Alive || box < 0 || box >= entity.GetBehavior<EntityBehaviorSelectionBoxes>().selectionBoxes.Length) return [];

        string owner = OwnerUid(entity);
        if (owner != null)
            return owner == player.PlayerUID ? base.GetInteractionHelp(world, es, player, ref handled) : [];

        if (GetSlotFromSelectionBoxIndex(box) != collarSlot) return [];
        return ObjectCacheUtil.GetOrCreate<WorldInteraction[]>(world.Api, "wolftaming:claimhint", () =>
        [
            new WorldInteraction
            {
                ActionLangCode = "wolftaming:claim-dog",
                HotKeyCode = "ctrl",
                MouseButton = EnumMouseButton.Right,
                Itemstacks = world.SearchItems(new AssetLocation("wolftaming:dogcollar-*"))
                    .Select(item => new ItemStack(item)).ToArray()
            }
        ]);
    }

    public override void OnEntityReceiveDamage(DamageSource source, ref float damage)
    {
        if (source.SourceEntity == null || source.Type == EnumDamageType.Heal) return;
        foreach (var slot in Inventory)
        {
            damage *= 1 - (slot.Itemstack?.ItemAttributes?["damageReduction"].AsFloat() ?? 0);
        }
    }
}
