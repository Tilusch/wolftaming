using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The vanilla pursuit, with the choice of quarry handed to <see cref="EntityBehaviorDogCompanion"/>.
    /// Path finding, re-pathing, leaping and circling are all inherited. Two things are added for hunts
    /// (the Aggressive stance), because a dog that may hunt every creature is nearly always on a hunt:
    /// quarry it finds no way to is given up at once, and a hunt is dropped for anything more urgent.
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
                if (target != null) companion.OnHuntStarted(target);
            }

            if (target == null) return false;

            targetEntity = target;
            targetPos = target.Pos.XYZ;
            companion.OnEngaged(target, false);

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
            if (targetEntity == null || companion == null) return false;

            EnumDogTargetReason reason = companion.GetTargetReason(targetEntity);
            if (reason == EnumDogTargetReason.None) return false;

            if (reason == EnumDogTargetReason.Hunt)
            {
                // The path search found no way to the quarry (the vanilla task then switches to circling it):
                // a pen, a cave below, the far bank. Leave it alone and let the next search take another.
                if (attackPattern != EnumAttackPattern.DirectAttack)
                {
                    companion.LeaveQuarryAlone(targetEntity.EntityId);
                    return false;
                }

                // An attacker, the owner's fight or an order comes before a hunt. A running task is not asked
                // again whether it should start, so the switch has to be made from here. Only for a target
                // that ShouldExecute will take up, or the dog would drop every hunt and start none.
                Entity urgent = companion.GetPriorityTarget();
                if (urgent != null && urgent.EntityId != targetEntity.EntityId && CanSense(urgent, Math.Max(seekingRange * 1.5f, companion.EngageRange)))
                {
                    companion.OnHuntPutAside(targetEntity.EntityId);
                    return false;
                }
            }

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
