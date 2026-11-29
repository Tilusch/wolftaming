using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// Everyday following: a collared dog walks after its owner. This is the vanilla "stay close to entity"
    /// task aimed at the owner instead of at a species. It never teleports. Calling the dog from far away is
    /// the Dog Bone Flute's job and uses the separate vanilla recall task.
    /// </summary>
    public class AiTaskDogFollowOwner : AiTaskStayCloseToEntity
    {
        private EntityBehaviorDogCompanion companion;

        public AiTaskDogFollowOwner(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
            // Never use the teleport of the base task, whatever the JSON says.
            allowTeleport = false;
            allowTeleportCount = 0;
        }

        public override void AfterInitialize()
        {
            base.AfterInitialize();
            companion = entity.GetBehavior<EntityBehaviorDogCompanion>();
        }

        private Entity ResolveOwner()
        {
            string ownerUid = DogCommon.GetOwnerUid(entity);
            if (ownerUid == null) return null;

            IServerPlayer owner = entity.World.PlayerByUid(ownerUid) as IServerPlayer;
            if (owner == null || owner.ConnectionState != EnumClientState.Playing) return null;

            EntityPlayer ownerEntity = owner.Entity;
            if (ownerEntity == null || !ownerEntity.Alive || ownerEntity.Pos.Dimension != entity.Pos.Dimension) return null;
            if (owner.WorldData.CurrentGameMode == EnumGameMode.Spectator) return null;

            return ownerEntity;
        }

        public override bool ShouldExecute()
        {
            if (entity.World.ElapsedMilliseconds < cooldownUntilMs) return false;
            if (!PreconditionsSatisfied()) return false;
            if (companion != null && (companion.InCombat || companion.RecallActive)) return false;

            Entity owner = ResolveOwner();
            if (owner == null)
            {
                targetEntity = null;
                return false;
            }

            double distSq = entity.Pos.SquareDistanceTo(owner.Pos);
            if (distSq <= maxDistance * maxDistance || distSq > range * range) return false;

            targetEntity = owner;
            return true;
        }

        public override bool ContinueExecute(float dt)
        {
            if (targetEntity == null || !targetEntity.Alive) return false;
            if (DogCommon.GetOwnerUid(entity) == null) return false;
            return base.ContinueExecute(dt);
        }
    }
}
