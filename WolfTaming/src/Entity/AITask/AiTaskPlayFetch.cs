using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace WolfTaming
{
    public class AiTaskPlayFetch : AiTaskBase
    {
        private readonly float moveSpeed;
        private EntityItem toy;
        private EntityPlayer thrower;
        private bool returning;

        public AiTaskPlayFetch(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig)
            : base(entity, taskConfig, aiConfig)
        {
            moveSpeed = taskConfig["movespeed"].AsFloat(0.03f);
        }

        public void OfferToy(EntityItem thrownToy, EntityPlayer player)
        {
            if (thrower == null && CanPlayWith(player))
            {
                toy = thrownToy;
                thrower = player;
            }
        }

        private bool CanPlayWith(EntityPlayer player)
        {
            return player != null && player.Alive && !player.ShouldDespawn &&
                (entity.Code.EndVariant() == "pup" || DogEquipment.OwnerUid(entity) == player.PlayerUID);
        }

        public override bool ShouldExecute()
        {
            if (toy != null && toy.Alive && !toy.ShouldDespawn && CanPlayWith(thrower) &&
                entity.LeftHandItemSlot.Empty && entity.Pos.SquareDistanceTo(toy.Pos) < 30 * 30)
            {
                return true;
            }

            ClearThrow();
            return false;
        }

        public override void StartExecute()
        {
            base.StartExecute();
            WalkTo(toy);
        }

        public override bool ContinueExecute(float dt)
        {
            if (!CanPlayWith(thrower)) return false;
            if (returning)
            {
                if (entity.LeftHandItemSlot.Itemstack?.Collectible is not ItemDogToy) return false;
                pathTraverser.CurrentTarget.Set(thrower.Pos.XYZ);
                if (entity.Pos.SquareDistanceTo(thrower.Pos) < 4)
                {
                    entity.World.SpawnItemEntity(entity.LeftHandItemSlot.TakeOutWhole(), entity.Pos.XYZ);
                    return false;
                }
            }
            else
            {
                if (toy == null || !toy.Alive || toy.ShouldDespawn) return false;
                pathTraverser.CurrentTarget.Set(toy.Pos.XYZ);
                if (entity.Pos.SquareDistanceTo(toy.Pos) < 2)
                {
                    if (new DummySlot(toy.Itemstack).TryPutInto(entity.World, entity.LeftHandItemSlot) == 0) return false;
                    toy.Die(EnumDespawnReason.PickedUp);
                    returning = true;
                    WalkTo(thrower);
                }
            }
            return pathTraverser.Active;
        }

        private void WalkTo(Entity target)
        {
            pathTraverser.WalkTowards(target.Pos.XYZ, moveSpeed, target.CollisionBox.XSize + 0.2f, () => { }, () => { });
        }

        public override void FinishExecute(bool cancelled)
        {
            base.FinishExecute(cancelled);
            pathTraverser.Stop();
            ClearThrow();
        }

        private void ClearThrow()
        {
            toy = null;
            thrower = null;
            returning = false;
        }
    }
}
