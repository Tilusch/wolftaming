using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The vanilla bite, with the choice of victim handed to <see cref="EntityBehaviorDogCompanion"/>.
    /// Timing, reach, turning, damage and animations are all inherited.
    /// </summary>
    public class AiTaskDogMeleeAttack : AiTaskMeleeAttack
    {
        private EntityBehaviorDogCompanion companion;

        public AiTaskDogMeleeAttack(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
            // Vanilla shortens the reach of bred animals with every generation and stops them biting at
            // generation 10. A dog bites the same in every generation.
            tamingGenerations = float.MaxValue;
            // Retaliation is decided by the companion policy, not by the vanilla shortcut.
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
            if (!base.ShouldExecute()) return false;

            if (targetEntity != null) companion.OnEngaged(targetEntity, true);
            return true;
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
            // Whether a player may be fought at all (owner, PvP) is the policy's call. Here only the
            // game mode and dimension matter, not the world's creature hostility setting.
            return targetablePlayerMode(eplr.Player) && entity.Pos.Dimension == eplr.Pos.Dimension;
        }

        public override bool ContinueExecute(float dt)
        {
            if (targetEntity == null || companion == null || !companion.IsValidTarget(targetEntity)) return false;
            return base.ContinueExecute(dt);
        }

        protected override void attackTarget()
        {
            // Last check before the bite lands: a call-off, a recall or a switch to passive cancels it.
            if (targetEntity == null || companion == null || !companion.IsValidTarget(targetEntity)) return;

            Entity target = targetEntity;
            bool inReach = hasDirectContact(target, minDist, minVerDist);
            base.attackTarget();
            if (inReach) companion.OnBiteLanded(target);
        }

        public override void FinishExecute(bool cancelled)
        {
            base.FinishExecute(cancelled);
            if (cancelled && animMeta != null) entity.AnimManager.StopAnimation(animMeta.Code);
            targetEntity = null;
        }

        public void ForgetTarget()
        {
            ClearAttacker();
            targetEntity = null;
        }
    }
}
