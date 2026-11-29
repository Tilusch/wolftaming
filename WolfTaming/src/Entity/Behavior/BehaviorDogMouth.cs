using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace WolfTaming
{
    public class BehaviorDogMouth : EntityBehaviorMouthInventory
    {
        public BehaviorDogMouth(Entity entity) : base(entity) { }

        public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition,
            EnumInteractMode mode, ref EnumHandling handled)
        {
            if (mode != EnumInteractMode.Interact || byEntity is not EntityPlayer ||
                byEntity.Controls.Sneak || !entity.Alive || itemslot?.Itemstack == null) return;

            var held = itemslot.Itemstack.Collectible;
            if (held is ItemDogToy || !acceptStacks.Exists(stack => stack.Collectible == held)) return;

            handled = EnumHandling.PreventSubsequent;
            if (entity.World.Side == EnumAppSide.Server)
            {
                // The vanilla mouth slot holds one item. useinventory credits growth only after eating it.
                itemslot.TryPutInto(entity.World, ((EntityAgent)entity).LeftHandItemSlot, 1);
            }
        }
    }
}
