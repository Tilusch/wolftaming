using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming;

public class AiTaskFollowDogOwner : AiTaskStayCloseToEntity
{
    public AiTaskFollowDogOwner(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig)
        : base(entity, taskConfig, aiConfig)
    {
        // The fast gait can catch up anywhere in the normal simulation radius.
        range = taskConfig["searchRange"].AsFloat(entity.SimulationRange);
    }

    private EntityPlayer Owner()
    {
        string uid = DogEquipment.OwnerUid(entity);
        if (uid == null || entity.World.PlayerByUid(uid) is not IServerPlayer { ConnectionState: EnumClientState.Playing } player)
            return null;
        return player.Entity;
    }

    private bool CanFollow(Entity owner) =>
        owner != null && owner.Alive && owner.Pos.Dimension == entity.Pos.Dimension &&
        entity.Pos.SquareDistanceTo(owner.Pos) <= range * range && entity.GetBehavior<DogCombat>().CurrentTarget == null;

    public override bool ShouldExecute()
    {
        if (!PreconditionsSatisfied() || world.ElapsedMilliseconds < cooldownUntilMs) return false;
        targetEntity = Owner();
        return CanFollow(targetEntity) && entity.Pos.SquareDistanceTo(targetEntity.Pos) > maxDistance * maxDistance;
    }

    public override bool ContinueExecute(float dt) =>
        targetEntity == Owner() && CanFollow(targetEntity) && base.ContinueExecute(dt);

    public override void FinishExecute(bool cancelled)
    {
        base.FinishExecute(cancelled);
        pathTraverser.Stop();
    }
}
