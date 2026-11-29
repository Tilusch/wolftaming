using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace WolfTaming;

public class AiTaskDogSeek(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig)
    : AiTaskSeekEntity(entity, taskConfig, aiConfig)
{
    private DogCombat combat;
    public float Range => seekingRange;

    public override void AfterInitialize()
    {
        base.AfterInitialize();
        combat = entity.GetBehavior<DogCombat>();
    }

    public override bool ShouldExecute()
    {
        long now = world.ElapsedMilliseconds;
        if (!PreconditionsSatisfied() || now < cooldownUntilMs) return false;
        NowSeekRange = seekingRange;
        targetEntity = combat.CurrentTarget;
        if (targetEntity == null && combat.Stance == DogStance.Aggressive && now >= lastSearchTotalMs + searchWaitMs)
        {
            lastSearchTotalMs = now;
            combat.ForgetDepartedTarget();
            var prey = partitionUtil.GetNearestInteractableEntity(entity.Pos.XYZ, seekingRange,
                e => IsTargetableEntity(e, seekingRange) && combat.CanHunt(e));
            combat.Hunt(prey);
            targetEntity = combat.CurrentTarget;
        }
        if (targetEntity == null) return false;
        targetPos = targetEntity.Pos.XYZ;
        return GetDistanceToTarget() > MinDistanceToTarget();
    }

    public override bool ContinueExecute(float dt) =>
        targetEntity == combat.CurrentTarget && base.ContinueExecute(dt);

    // Vanilla herd alarms must not override the player's stance or target.
    public override bool Notify(string key, object data) => false;
}

public class AiTaskDogMelee(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig)
    : AiTaskMeleeAttack(entity, taskConfig, aiConfig)
{
    private DogCombat combat;

    public override void AfterInitialize()
    {
        base.AfterInitialize();
        combat = entity.GetBehavior<DogCombat>();
    }

    public override bool ShouldExecute()
    {
        long now = world.ElapsedMilliseconds;
        if (now < lastCheckOrAttackMs + attackDurationMs || now < cooldownUntilMs || !PreconditionsSatisfied()) return false;
        targetEntity = combat.CurrentTarget;
        if (targetEntity == null || !hasDirectContact(targetEntity, minDist, minVerDist)) return false;
        lastCheckOrAttackMs = now;
        damageInflicted = false;
        return true;
    }

    public override bool ContinueExecute(float dt) =>
        targetEntity == combat.CurrentTarget && base.ContinueExecute(dt);

    public override void FinishExecute(bool cancelled)
    {
        base.FinishExecute(cancelled);
        if (cancelled && animMeta != null) entity.AnimManager.StopAnimation(animMeta.Code);
    }
}
