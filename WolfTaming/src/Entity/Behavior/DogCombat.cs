using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming;

public enum DogStance { Passive, Neutral, Protective, Aggressive }

public class DogCombat(Entity entity) : EntityBehavior(entity)
{
    private const string StanceKey = "wolftamingStance";
    private const long EngagementMemoryMs = 30000;
    private AiTaskManager tasks;
    private float pursuitRange;
    private Entity target;
    private DogStance requiredStance;
    private long targetExpires;
    private long dismissedId;

    public override string PropertyName() => "dogcombat";
    public DogStance Stance => (DogStance)entity.WatchedAttributes.GetInt(StanceKey, (int)DogStance.Neutral);

    public static void Register(ICoreAPI api)
    {
        api.RegisterEntityBehaviorClass("dogcombat", typeof(DogCombat));
        AiTaskRegistry.Register<AiTaskDogSeek>("dogseek");
        AiTaskRegistry.Register<AiTaskDogMelee>("dogmelee");
        AiTaskRegistry.Register<AiTaskFollowDogOwner>("followdogowner");

        if (api is ICoreServerAPI server)
        {
            server.Event.OnEntityLoaded += ObserveCombat;
            server.Event.OnEntitySpawn += ObserveCombat;
        }
    }

    // Watching the victim's health covers both melee hits and projectiles, whose
    // source entity is the projectile and whose cause entity is its shooter.
    private static void ObserveCombat(Entity victim)
    {
        if (victim is not EntityAgent || victim.GetBehavior<EntityBehaviorHealth>() is not { } health) return;
        health.onDamaged += (damage, source) =>
        {
            if (damage > 0 && source.Type != EnumDamageType.Heal)
            {
                Entity cause = source.GetCauseEntity();
                if (victim is EntityPlayer defender) ReportOwnerCombat(defender, cause);
                if (cause is EntityPlayer attacker) ReportOwnerCombat(attacker, victim);
                if (cause?.GetBehavior<DogCombat>() is { } dog && dog.target == victim)
                    dog.targetExpires = victim.World.ElapsedMilliseconds + EngagementMemoryMs;
            }
            return damage;
        };
    }

    private static void ReportOwnerCombat(EntityPlayer owner, Entity opponent)
    {
        DogEquipment.GetOwnedDog(owner.Player, owner.World)?.GetBehavior<DogCombat>()
            ?.Remember(opponent, DogStance.Protective);
    }

    public override void AfterInitialized(bool onFirstSpawn)
    {
        tasks = entity.GetBehavior<EntityBehaviorTaskAI>().TaskManager;
        pursuitRange = tasks.GetTask<AiTaskDogSeek>().Range;
        tasks.OnTaskStarted += task =>
        {
            // ItemFlute already checked health, cooldown, loaded status and range.
            if (task is AiTaskComeToOwner) DismissTarget();
        };
    }

    public override void OnEntityReceiveDamage(DamageSource source, ref float damage)
    {
        if (damage > 0 && source.Type != EnumDamageType.Heal)
            Remember(source.GetCauseEntity(), DogStance.Neutral);
    }

    private bool IsOwner(EntityPlayer player) =>
        player != null && entity.Api.Side == EnumAppSide.Server && entity.Alive &&
        DogEquipment.OwnerUid(entity) == player.PlayerUID;

    public Entity CurrentTarget
    {
        get
        {
            if (target != null && (entity.World.ElapsedMilliseconds > targetExpires ||
                Stance < requiredStance || !CanAttack(target)))
                target = null;
            return target;
        }
    }

    private bool CanAttack(Entity candidate)
    {
        if (candidate is not EntityAgent || candidate == entity || !candidate.Alive ||
            !candidate.IsInteractable || candidate.ShouldDespawn || candidate.State == EnumEntityState.Despawned ||
            candidate.Pos.Dimension != entity.Pos.Dimension || candidate.Pos.SquareDistanceTo(entity.Pos) > pursuitRange * pursuitRange)
            return false;

        string uid = DogEquipment.OwnerUid(entity);
        if (uid == null || candidate.WatchedAttributes.GetTreeAttribute("ownedby")?.GetString("uid") == uid)
            return false;
        if (candidate is not EntityPlayer player) return true;
        return player.PlayerUID != uid && player.Player is IServerPlayer { ConnectionState: EnumClientState.Playing } &&
            player.Player.WorldData.CurrentGameMode is not (EnumGameMode.Creative or EnumGameMode.Spectator) &&
            ((ICoreServerAPI)entity.Api).Server.Config.AllowPvP &&
            entity.World.PlayerByUid(uid)?.HasPrivilege("attackplayers") == true;
    }

    private bool Remember(Entity candidate, DogStance minimum)
    {
        if (Stance < minimum || tasks == null || tasks.IsTaskActive<AiTaskComeToOwner>() || !CanAttack(candidate))
            return false;
        target = candidate;
        requiredStance = minimum;
        targetExpires = entity.World.ElapsedMilliseconds + EngagementMemoryMs;
        if (candidate.EntityId == dismissedId) dismissedId = 0;
        return true;
    }

    internal bool CanHunt(Entity candidate) => candidate.EntityId != dismissedId && CanAttack(candidate);

    internal void ForgetDepartedTarget()
    {
        if (dismissedId != 0 && !CanAttack(entity.World.GetEntityById(dismissedId))) dismissedId = 0;
    }

    internal void Hunt(Entity candidate)
    {
        if (candidate != null) Remember(candidate, DogStance.Aggressive);
    }

    private void DismissTarget()
    {
        if (target != null) dismissedId = target.EntityId;
        target = null;
        tasks?.StopTask<AiTaskDogSeek>();
        tasks?.StopTask<AiTaskDogMelee>();
    }

    public bool SetStance(EntityPlayer owner, DogStance stance)
    {
        if (!IsOwner(owner) || !Enum.IsDefined(stance)) return false;
        if (Stance != stance)
        {
            DismissTarget();
            entity.WatchedAttributes.SetInt(StanceKey, (int)stance);
            dismissedId = 0;
        }
        return true;
    }

    public bool Attack(EntityPlayer owner, Entity candidate)
    {
        if (!IsOwner(owner) || Stance < DogStance.Protective || !CanAttack(candidate)) return false;
        tasks.StopTask<AiTaskComeToOwner>();
        DismissTarget();
        return Remember(candidate, DogStance.Protective);
    }

    public bool CallOff(EntityPlayer owner)
    {
        if (!IsOwner(owner)) return false;
        DismissTarget();
        return true;
    }

    public void ResetOwnership()
    {
        DismissTarget();
        if (tasks?.IsTaskActive<AiTaskComeToOwner>() == true)
        {
            tasks.StopTask<AiTaskComeToOwner>();
            entity.GetBehavior<EntityBehaviorTaskAI>().PathTraverser.Stop();
        }
        tasks?.StopTask<AiTaskFollowDogOwner>();
        dismissedId = 0;
        entity.WatchedAttributes.SetInt(StanceKey, (int)DogStance.Neutral);
    }
}
