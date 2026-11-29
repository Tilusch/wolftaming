using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The vanilla pursuit, with the choice of quarry handed to <see cref="EntityBehaviorDogCompanion"/>.
    /// Path finding, re-pathing, leaping and circling are all inherited.
    /// </summary>
    public class AiTaskDogSeekEntity : AiTaskSeekEntity
    {
        private EntityBehaviorDogCompanion companion;

        public AiTaskDogSeekEntity(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
            tamingGenerations = float.MaxValue;
            retaliateAttacks = false;
        }

        public override void AfterInitialize()
        {
            base.AfterInitialize();
            companion = entity.GetBehavior<EntityBehaviorDogCompanion>();
        }

        public override bool ShouldExecute()
        {
            if (companion == null || !companion.CombatPossible) return false;

            long now = entity.World.ElapsedMilliseconds;
            if (cooldownUntilMs > now) return false;
            if (!PreconditionsSatisfied()) return false;

            // Known threats and orders are acted on at once.
            Entity target = companion.GetPriorityTarget();
            float range = Math.Max(seekingRange * 1.5f, companion.EngageRange);
            if (target != null && !CanSense(target, range)) target = null;

            // Hunting is a throttled search, like the vanilla task.
            if (target == null && companion.MayHuntNow && now - lastSearchTotalMs >= searchWaitMs)
            {
                lastSearchTotalMs = now;
                range = seekingRange;
                target = partitionUtil.GetNearestEntity(
                    entity.Pos.XYZ,
                    seekingRange,
                    e => companion.GetTargetReason(e) == EnumDogTargetReason.Hunt && CanSense(e, seekingRange),
                    EnumEntitySearchType.Creatures
                );
            }

            if (target == null) return false;

            targetEntity = target;
            targetPos = target.Pos.XYZ;

            // The vanilla pursuit gives up as soon as the quarry is farther than NowSeekRange.
            double distance = entity.Pos.DistanceTo(targetPos);
            NowSeekRange = (float)Math.Max(range, distance + 8);

            // Already in contact: the bite task takes it from here.
            if (entity.Pos.SquareDistanceTo(targetPos) > MinDistanceToTarget()) return true;

            targetEntity = null;
            return false;
        }

        protected override bool ShouldRetaliateForRange(float range) => false;

        public override bool IsTargetableEntity(Entity e, float range)
        {
            return companion != null && companion.IsValidTarget(e) && CanSense(e, range);
        }

        public override bool IsTargetableEntityNoTagsNoAll(Entity e, float range) => IsTargetableEntity(e, range);

        public override bool IsTargetableEntityNoTagsAll(Entity e, float range) => IsTargetableEntity(e, range);

        public override bool CanSensePlayer(EntityPlayer eplr, double range)
        {
            return targetablePlayerMode(eplr.Player) && entity.Pos.Dimension == eplr.Pos.Dimension;
        }

        public override bool ContinueExecute(float dt)
        {
            if (targetEntity == null || companion == null || !companion.IsValidTarget(targetEntity)) return false;
            return base.ContinueExecute(dt);
        }

        public override void FinishExecute(bool cancelled)
        {
            base.FinishExecute(cancelled);
            targetEntity = null;
        }

        // Herd alarms from other creatures must not be able to hand this dog a target behind the policy's back.
        public override bool Notify(string key, object data) => false;

        public void ForgetTarget()
        {
            ClearAttacker();
            targetEntity = null;
        }
    }
}
