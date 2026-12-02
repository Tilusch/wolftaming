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
    /// the Dog Bone Flute's job and uses the separate vanilla recall task. The owner switches following
    /// on and off with the flute's Follow and Stay commands.
    ///
    /// JSON: the vanilla keys (movespeed, maxDistance, animation ...) plus the optional maxFollowDistance,
    /// beyond which this block leaves the job to a faster block.
    /// </summary>
    public class AiTaskDogFollowOwner : AiTaskStayCloseToEntity
    {
        private EntityBehaviorDogCompanion companion;
        private readonly float maxFollowDistance;

        public AiTaskDogFollowOwner(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
            maxFollowDistance = taskConfig["maxFollowDistance"].AsFloat(0);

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

        private bool IsTiedUp()
        {
            var clothIds = entity.GetBehavior<EntityBehaviorRopeTieable>()?.ClothIds;
            return clothIds?.value != null && clothIds.value.Length > 0;
        }

        public override bool ShouldExecute()
        {
            if (entity.World.ElapsedMilliseconds < cooldownUntilMs) return false;
            if (!PreconditionsSatisfied()) return false;
            if (companion != null && (!companion.Following || companion.InCombat || companion.RecallActive)) return false;
            if (IsTiedUp()) return false;      // a dog on a rope stays where it is tied

            Entity owner = ResolveOwner();
            if (owner == null)
            {
                targetEntity = null;
                return false;
            }

            double distSq = entity.Pos.SquareDistanceTo(owner.Pos);
            if (distSq <= maxDistance * maxDistance) return false;
            if (maxFollowDistance > 0 && distSq > maxFollowDistance * maxFollowDistance) return false;

            targetEntity = owner;
            return true;
        }

        public override bool ContinueExecute(float dt)
        {
            if (targetEntity == null || !targetEntity.Alive) return false;
            if (DogCommon.GetOwnerUid(entity) == null || !DogCommon.IsFollowing(entity)) return false;

            // The path finder only reaches so far. When it found no route because the owner is too far ahead,
            // head straight for the owner instead of standing still; a proper path is searched again on the
            // next start, once the dog is closer.
            if (!stuck && !pathTraverser.Active && entity.Pos.SquareDistanceTo(targetEntity.Pos) > 6 * 6)
            {
                pathTraverser.WalkTowards(targetEntity.Pos.XYZ, moveSpeed, targetEntity.SelectionBox.XSize + 0.2f, OnGoalReached, OnStuck);
            }

            return base.ContinueExecute(dt);
        }

        public override void FinishExecute(bool cancelled)
        {
            base.FinishExecute(cancelled);
            // The vanilla base leaves the shared path traverser running. Stop it so that the task that takes
            // over (pursuit, recall) starts with a free traverser.
            pathTraverser.Stop();
        }
    }
}
