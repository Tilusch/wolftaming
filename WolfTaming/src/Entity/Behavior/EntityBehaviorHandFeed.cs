using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// Lets a player put one piece of food straight into an animal's mouth with a right click.
    /// What counts as food is whatever the animal's vanilla mouth inventory accepts (bones and raw meat for
    /// wolves and dogs), except the dog toy, which is thrown rather than fed. Eating, counting portions and
    /// growing up are left to the vanilla eat task and the vanilla grow behavior.
    /// </summary>
    public class EntityBehaviorHandFeed : EntityBehavior
    {
        private bool showGrowProgress;
        private float portionsToGrow;

        private float lastSyncedSaturation = -1;
        private float syncAccum;
        private ItemStack[] foodStacks;

        public EntityBehaviorHandFeed(Entity entity) : base(entity)
        {
        }

        public override string PropertyName() => "wolftaminghandfeed";

        public override void Initialize(EntityProperties properties, JsonObject attributes)
        {
            base.Initialize(properties, attributes);
            showGrowProgress = attributes["showGrowProgress"].AsBool(false);
            portionsToGrow = attributes["portionsToGrow"].AsFloat(0);
        }

        private ItemStack[] FoodStacks
        {
            get
            {
                if (foodStacks != null) return foodStacks;

                List<ItemStack> stacks = new List<ItemStack>();
                var mouth = entity.GetBehavior<EntityBehaviorMouthInventory>();
                if (mouth?.acceptStacks != null)
                {
                    foreach (ItemStack stack in mouth.acceptStacks)
                    {
                        if (stack?.Collectible == null || stack.Collectible is ItemDogToy) continue;
                        stacks.Add(stack);
                    }
                }
                return foodStacks = stacks.ToArray();
            }
        }

        private float PortionsEaten => entity.WatchedAttributes.GetTreeAttribute("hunger")?.GetFloat("saturation") ?? 0;

        private bool IsFullyFed => showGrowProgress && portionsToGrow > 0 && PortionsEaten >= portionsToGrow;

        private bool IsFood(ItemStack held)
        {
            if (held?.Collectible?.Code == null) return false;
            foreach (ItemStack food in FoodStacks)
            {
                if (food.Class == held.Class && food.Collectible.Code.Equals(held.Collectible.Code)) return true;
            }
            return false;
        }

        public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode, ref EnumHandling handled)
        {
            if (mode != EnumInteractMode.Interact || !entity.Alive) return;
            if (byEntity is not EntityPlayer || itemslot == null || itemslot.Empty) return;

            // Ctrl + right click is reserved for putting gear on.
            EntityControls controls = byEntity.MountedOn?.Controls ?? byEntity.Controls;
            if (controls.CtrlKey) return;

            if (!IsFood(itemslot.Itemstack)) return;

            ItemSlot mouthSlot = (entity as EntityAgent)?.LeftHandItemSlot;
            if (mouthSlot == null) return;

            // Food in hand always means "feed": do not let the click open a backpack or do anything else.
            handled = EnumHandling.PreventSubsequent;

            if (entity.World.Side != EnumAppSide.Server || !mouthSlot.Empty) return;

            // A pup that has eaten enough is about to grow up. Food handed to it now would be lost with it.
            if (IsFullyFed) return;

            ItemStack morsel = itemslot.TakeOut(1);
            if (morsel == null) return;

            mouthSlot.Itemstack = morsel;
            mouthSlot.MarkDirty();
            itemslot.MarkDirty();
        }

        public override void OnGameTick(float deltaTime)
        {
            // The vanilla eat task counts portions on the server but does not tell clients. Pass the count on
            // every few seconds so the progress line below stays current.
            if (!showGrowProgress || entity.World.Side != EnumAppSide.Server) return;

            syncAccum += deltaTime;
            if (syncAccum < 3) return;
            syncAccum = 0;

            float saturation = entity.WatchedAttributes.GetTreeAttribute("hunger")?.GetFloat("saturation") ?? 0;
            if (saturation != lastSyncedSaturation)
            {
                lastSyncedSaturation = saturation;
                entity.WatchedAttributes.MarkPathDirty("hunger");
            }
        }

        public override void GetInfoText(StringBuilder infotext)
        {
            base.GetInfoText(infotext);
            if (!showGrowProgress || portionsToGrow <= 0 || !entity.Alive) return;

            if (IsFullyFed)
            {
                // The vanilla grow check waits until the adult fits where the pup stands.
                infotext.AppendLine(Lang.Get("wolftaming:pupinfo-ready"));
            }
            else
            {
                infotext.AppendLine(Lang.Get("wolftaming:pupinfo-fed", (int)PortionsEaten, (int)portionsToGrow));
            }
        }

        public override void OnEntityDespawn(EntityDespawnData despawn)
        {
            // Growing up replaces the animal without the usual death handling, which would silently delete
            // whatever it still carries in its mouth. Drop it instead.
            if (entity.World.Side == EnumAppSide.Server && despawn != null && despawn.Reason == EnumDespawnReason.Expire)
            {
                ItemSlot mouthSlot = (entity as EntityAgent)?.LeftHandItemSlot;
                if (mouthSlot != null && !mouthSlot.Empty)
                {
                    entity.World.SpawnItemEntity(mouthSlot.TakeOutWhole(), entity.Pos.XYZ.Add(0, 0.25, 0));
                    mouthSlot.MarkDirty();
                }
            }
            base.OnEntityDespawn(despawn);
        }

        public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player, ref EnumHandling handled)
        {
            if (!entity.Alive || FoodStacks.Length == 0) return null;
            if (es != null && es.SelectionBoxIndex > 0) return null;

            return new WorldInteraction[]
            {
                new WorldInteraction()
                {
                    ActionLangCode = "wolftaming:entityhelp-feed",
                    MouseButton = EnumMouseButton.Right,
                    Itemstacks = FoodStacks
                }
            };
        }
    }
}
