using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The single place that decides whom an adult dog may fight. The dog's pursuit and bite tasks ask
    /// <see cref="GetTargetReason"/> for every candidate and again before every bite, so a stance change,
    /// a call-off or a flute recall takes effect at once.
    /// </summary>
    public class EntityBehaviorDogCompanion : EntityBehavior
    {
        private string[] huntCodesExact = Array.Empty<string>();
        private string[] huntCodesBeginsWith = Array.Empty<string>();

        private float engageRange = 45f;
        private float orderRange = 60f;
        private long orderDurationMs = 60000;
        private long huntPauseMs = 10000;
        private bool vanillaRecallReruns;

        // Everything below is transient server state: it is rebuilt from scratch when the dog loads.
        private readonly Dictionary<long, long> selfAttackers = new Dictionary<long, long>();
        private readonly List<long> candidateBuffer = new List<long>();
        private long orderedTargetId;
        private long orderedUntilMs;
        private long ignoreEventsBeforeMs = long.MinValue;
        private long huntSuppressedUntilMs;
        private long lastCombatMs = long.MinValue / 2;
        private bool recallActive;
        private long recallBlocksCombatUntilMs;
        private long recallSelfStartMs = long.MinValue / 2;
        private bool recallStartedByFlute;
        private bool recallArrived;

        /// <summary>For this long after a flute call the dog does nothing but come: no fighting at all.</summary>
        private const long RecallGraceMs = 6000;

        private ICoreServerAPI sapi;
        private DogOwnerEvents ownerEvents;
        private AiTaskManager taskManager;

        public EntityBehaviorDogCompanion(Entity entity) : base(entity)
        {
        }

        public override string PropertyName() => "wolftamingdogcompanion";

        public float EngageRange => engageRange;
        public float OrderRange => orderRange;
        public bool RecallActive => recallActive;

        public string OwnerUid => DogCommon.GetOwnerUid(entity);
        public EnumDogStance Stance => DogCommon.GetStance(entity);

        /// <summary>Follow or stay, as chosen by the owner with the flute. A newly collared dog follows.</summary>
        public bool Following => DogCommon.IsFollowing(entity);

        /// <summary>A dog nobody owns behaves like a neutral one: it only defends itself.</summary>
        public EnumDogStance EffectiveStance => OwnerUid == null ? EnumDogStance.Neutral : Stance;

        public override void Initialize(EntityProperties properties, JsonObject attributes)
        {
            base.Initialize(properties, attributes);

            List<string> exact = new List<string>();
            List<string> beginsWith = new List<string>();
            foreach (string code in attributes["huntEntityCodes"].AsArray<string>(Array.Empty<string>()))
            {
                if (string.IsNullOrEmpty(code)) continue;
                if (code.EndsWith('*')) beginsWith.Add(code.Substring(0, code.Length - 1));
                else exact.Add(code);
            }
            huntCodesExact = exact.ToArray();
            huntCodesBeginsWith = beginsWith.ToArray();

            engageRange = attributes["engageRange"].AsFloat(45f);
            orderRange = attributes["orderRange"].AsFloat(60f);
            orderDurationMs = (long)(attributes["orderDurationSeconds"].AsFloat(60f) * 1000);
            huntPauseMs = (long)(attributes["huntPauseSeconds"].AsFloat(10f) * 1000);
            vanillaRecallReruns = attributes["vanillaRecallReruns"].AsBool(false);

            sapi = entity.World.Api as ICoreServerAPI;
        }

        public override void AfterInitialized(bool onFirstSpawn)
        {
            base.AfterInitialized(onFirstSpawn);
            if (sapi == null) return;

            ownerEvents = sapi.ModLoader.GetModSystem<Wolftaming>()?.OwnerEvents;

            // Dogs saved by an older version may carry the vanilla "mortally wounded" state, which switched
            // their natural regeneration off. That state no longer exists for dogs, so drop what it left behind.
            if (entity.WatchedAttributes.HasAttribute("healthState"))
            {
                foreach (string key in new[] { "healthState", "mortallyWoundedTotalHours", "healthHealed", "regenSpeed" })
                {
                    entity.WatchedAttributes.RemoveAttribute(key);
                }
            }

            taskManager = entity.GetBehavior<EntityBehaviorTaskAI>()?.TaskManager;
            if (taskManager != null)
            {
                taskManager.OnTaskStarted += OnTaskStarted;
                taskManager.OnTaskStopped += OnTaskStopped;
                taskManager.OnShouldExecuteTask += OnShouldExecuteTask;
            }
        }

        #region Task manager hooks

        private void OnTaskStarted(IAiTask task)
        {
            if (!(task is AiTaskComeToOwner)) return;

            long now = entity.World.ElapsedMilliseconds;
            recallActive = true;

            // The vanilla task starts in two ways: the flute starts it directly, and for a while after that it
            // may start again on its own. Only its own restarts pass through OnShouldExecuteTask just before.
            recallStartedByFlute = now - recallSelfStartMs > 50 || now < recallSelfStartMs;
            recallSelfStartMs = long.MinValue / 2;

            if (recallStartedByFlute)
            {
                // A call: whatever the dog was fighting is forgotten, and for a few seconds it only comes.
                recallArrived = false;
                Disengage(false);
                recallBlocksCombatUntilMs = now + RecallGraceMs;
            }
        }

        private void OnTaskStopped(IAiTask task)
        {
            long now = entity.World.ElapsedMilliseconds;
            if (task is AiTaskComeToOwner)
            {
                recallActive = false;

                // Did the run end because the dog reached its owner? Then the call has done its job: a dog
                // that follows is kept close by its ordinary following, and a dog that was told to stay stays
                // where it arrived. The vanilla task's automatic re-runs are no longer wanted
                // (see OnShouldExecuteTask).
                Entity owner = (sapi?.World.PlayerByUid(OwnerUid ?? "") as IServerPlayer)?.Entity;
                if (owner != null && owner.Pos.Dimension == entity.Pos.Dimension && entity.Pos.SquareDistanceTo(owner.Pos) <= 5 * 5)
                {
                    recallArrived = true;
                }

                if (recallStartedByFlute)
                {
                    // Back with its owner, the dog starts with a clean slate: something that snapped at it on
                    // the way does not send it running off again. Only a new hit starts a new fight.
                    selfAttackers.Clear();
                    ClearOrder();
                }
                huntSuppressedUntilMs = Math.Max(huntSuppressedUntilMs, now + huntPauseMs);
            }
            else if (task is AiTaskDogMeleeAttack || task is AiTaskDogSeekEntity)
            {
                lastCombatMs = now;
            }
        }

        private bool OnShouldExecuteTask(IAiTask task)
        {
            // Stay: an owned dog that was told to stay does not wander off.
            if (task is AiTaskWander && OwnerUid != null && !Following) return false;

            if (task is AiTaskComeToOwner)
            {
                // A flute call starts the vanilla recall directly and never comes through here, so the call
                // itself is exactly the elk's. What does come through here are the vanilla task's own re-runs:
                // for 20 seconds after every start it may start again, and every re-run renews those 20
                // seconds. They are kept for what they are needed for, another try after a run that did not
                // get the dog to its owner, and skipped where they would work against the two things a dog
                // has and an elk does not:
                //   - Follow / Stay: once a run has brought the dog to its owner, or the owner has given a
                //     Follow or Stay command since. A following dog then follows at its normal pace; a dog
                //     that was told to stay must not be pulled after its owner again.
                //   - stances: while the dog is fighting, has a reason to, or has an attack order.
                // Set "vanillaRecallReruns": true on this behavior to keep every vanilla re-run regardless.
                if (!vanillaRecallReruns && (recallArrived || HasActiveOrder() || IsFightingNow() || GetPriorityTarget() != null)) return false;
                recallSelfStartMs = entity.World.ElapsedMilliseconds;
            }
            return true;
        }

        #endregion

        #region Target policy

        public bool CombatPossible
        {
            get { return sapi != null && entity.Alive && entity.World.ElapsedMilliseconds >= recallBlocksCombatUntilMs && EffectiveStance != EnumDogStance.Passive; }
        }

        /// <summary>True while a pursuit or bite is running, and for a moment after, so following does not interrupt a fight.</summary>
        public bool InCombat
        {
            get
            {
                if (taskManager == null) return false;
                if (entity.World.ElapsedMilliseconds - lastCombatMs < 1500) return true;
                foreach (IAiTask task in taskManager.ActiveTasksBySlot)
                {
                    if (task is AiTaskDogMeleeAttack || task is AiTaskDogSeekEntity) return true;
                }
                return false;
            }
        }

        public bool MayHuntNow
        {
            get
            {
                return CombatPossible
                    && !recallActive
                    && EffectiveStance == EnumDogStance.Aggressive
                    && entity.World.ElapsedMilliseconds >= huntSuppressedUntilMs;
            }
        }

        private bool IsFightingNow()
        {
            if (taskManager == null) return false;
            foreach (IAiTask task in taskManager.ActiveTasksBySlot)
            {
                if (task is AiTaskDogMeleeAttack || task is AiTaskDogSeekEntity) return true;
            }
            return false;
        }

        private bool HasActiveOrder()
        {
            if (orderedTargetId == 0) return false;
            if (entity.World.ElapsedMilliseconds >= orderedUntilMs || Stance < EnumDogStance.Protective || OwnerUid == null)
            {
                return false;
            }
            Entity target = entity.World.GetEntityById(orderedTargetId);
            return target != null && target.Alive;
        }

        private bool PvpAllowed(string ownerUid)
        {
            if (!sapi.Server.Config.AllowPvP) return false;
            IServerPlayer owner = sapi.World.PlayerByUid(ownerUid) as IServerPlayer;
            return owner == null || owner.HasPrivilege(Privilege.attackplayers);
        }

        private static bool IsCombatant(Entity e)
        {
            return e is EntityAgent && e.Alive && e.IsInteractable && !(e is EntityTradingHumanoid) && e.GetBehavior<EntityBehaviorHealth>() != null;
        }

        /// <summary>
        /// Rules that hold in every stance and for explicit orders too: never the owner, never the owner's
        /// other animals, and no players or other players' animals unless the server allows PvP.
        /// </summary>
        private bool IsProtectedFromDog(Entity e, string ownerUid)
        {
            if (ownerUid == null) return false;

            if (e is EntityPlayer player)
            {
                return player.PlayerUID == ownerUid || !PvpAllowed(ownerUid);
            }

            string otherOwnerUid = DogCommon.GetOwnerUid(e);
            if (otherOwnerUid == null) return false;
            return otherOwnerUid == ownerUid || !PvpAllowed(ownerUid);
        }

        private bool IsHuntSpecies(Entity e)
        {
            if (e is EntityPlayer) return false;
            string path = e.Code.Path;
            for (int i = 0; i < huntCodesExact.Length; i++)
            {
                if (path == huntCodesExact[i]) return true;
            }
            for (int i = 0; i < huntCodesBeginsWith.Length; i++)
            {
                if (path.StartsWith(huntCodesBeginsWith[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private bool IsFresh(long eventMs, long now)
        {
            return eventMs != long.MinValue && eventMs > ignoreEventsBeforeMs && now - eventMs <= DogOwnerEvents.MemoryMs;
        }

        /// <summary>
        /// Says whether, and why, this dog may attack the given entity right now.
        ///   Passive    - nothing.
        ///   Neutral    - whoever damaged the dog.
        ///   Protective - also whoever damaged the owner, whatever the owner hit, and ordered targets.
        ///   Aggressive - also the configured hunt species.
        /// </summary>
        public EnumDogTargetReason GetTargetReason(Entity e)
        {
            if (sapi == null || e == null || !entity.Alive || e.EntityId == entity.EntityId) return EnumDogTargetReason.None;
            if (!IsCombatant(e) || e.Pos.Dimension != entity.Pos.Dimension) return EnumDogTargetReason.None;

            long now = entity.World.ElapsedMilliseconds;
            if (now < recallBlocksCombatUntilMs) return EnumDogTargetReason.None;

            string ownerUid = OwnerUid;
            EnumDogStance stance = ownerUid == null ? EnumDogStance.Neutral : Stance;
            if (stance == EnumDogStance.Passive) return EnumDogTargetReason.None;
            if (IsProtectedFromDog(e, ownerUid)) return EnumDogTargetReason.None;

            bool takesOwnerSide = ownerUid != null && stance >= EnumDogStance.Protective;

            if (takesOwnerSide && orderedTargetId == e.EntityId && now < orderedUntilMs) return EnumDogTargetReason.Ordered;

            if (selfAttackers.TryGetValue(e.EntityId, out long hurtMs) && IsFresh(hurtMs, now)) return EnumDogTargetReason.SelfDefense;

            if (takesOwnerSide && ownerEvents != null)
            {
                if (IsFresh(ownerEvents.AttackedPlayerAtMs(ownerUid, e.EntityId), now)) return EnumDogTargetReason.OwnerDefense;
                if (IsFresh(ownerEvents.HitByPlayerAtMs(ownerUid, e.EntityId), now)) return EnumDogTargetReason.OwnerAssist;
            }

            if (stance == EnumDogStance.Aggressive && !recallActive && now >= huntSuppressedUntilMs && IsHuntSpecies(e)) return EnumDogTargetReason.Hunt;

            return EnumDogTargetReason.None;
        }

        public bool IsValidTarget(Entity e)
        {
            return GetTargetReason(e) != EnumDogTargetReason.None;
        }

        /// <summary>
        /// The most urgent known target: an ordered one first, then whoever hurt the dog, then whoever
        /// hurt the owner, then whatever the owner hit. Hunting is searched for separately by the pursuit task.
        /// </summary>
        public Entity GetPriorityTarget()
        {
            if (!CombatPossible) return null;

            candidateBuffer.Clear();
            if (orderedTargetId != 0) candidateBuffer.Add(orderedTargetId);
            foreach (long id in selfAttackers.Keys)
            {
                if (!candidateBuffer.Contains(id)) candidateBuffer.Add(id);
            }
            string ownerUid = OwnerUid;
            if (ownerUid != null && ownerEvents != null) ownerEvents.CollectCandidates(ownerUid, candidateBuffer);

            Entity best = null;
            int bestRank = int.MaxValue;
            double bestDistSq = double.MaxValue;

            foreach (long id in candidateBuffer)
            {
                Entity e = entity.World.GetEntityById(id);
                EnumDogTargetReason reason = GetTargetReason(e);
                if (reason == EnumDogTargetReason.None) continue;

                float range = reason == EnumDogTargetReason.Ordered ? orderRange : engageRange;
                double distSq = entity.Pos.SquareDistanceTo(e.Pos);
                if (distSq > range * range) continue;

                int rank = (int)reason;
                if (rank < bestRank || (rank == bestRank && distSq < bestDistSq))
                {
                    best = e;
                    bestRank = rank;
                    bestDistSq = distSq;
                }
            }

            return best;
        }

        #endregion

        #region Damage memory

        public override void OnEntityReceiveDamage(DamageSource damageSource, ref float damage)
        {
            if (sapi == null || damage <= 0 || damageSource == null || damageSource.Type == EnumDamageType.Heal) return;

            Entity cause = damageSource.GetCauseEntity();
            if (cause == null || cause.EntityId == entity.EntityId) return;

            long now = entity.World.ElapsedMilliseconds;
            if (selfAttackers.Count > 16)
            {
                List<long> stale = new List<long>();
                foreach (var pair in selfAttackers)
                {
                    if (!IsFresh(pair.Value, now)) stale.Add(pair.Key);
                }
                foreach (long id in stale) selfAttackers.Remove(id);
                if (selfAttackers.Count > 16) selfAttackers.Clear();
            }
            selfAttackers[cause.EntityId] = now;
        }

        #endregion

        #region Owner commands (server side, the caller has already resolved the player)

        public bool IsOwnedBy(IPlayer player)
        {
            string ownerUid = OwnerUid;
            return player != null && ownerUid != null && ownerUid == player.PlayerUID;
        }

        /// <summary>Returns null on success, otherwise the error code to show.</summary>
        public string TrySetStance(IServerPlayer byPlayer, EnumDogStance stance)
        {
            if (sapi == null) return "notavailable";
            if (!IsOwnedBy(byPlayer)) return "notyourdog";
            if (!entity.Alive) return "notavailable";

            EnumDogStance previous = Stance;
            entity.WatchedAttributes.SetInt(DogCommon.StanceAttribute, (int)stance);

            if (stance < EnumDogStance.Protective) ClearOrder();
            if (stance == EnumDogStance.Passive)
            {
                Disengage(false);
            }
            else if (previous == EnumDogStance.Passive)
            {
                // Whatever happened while the dog was passive stays forgiven: leaving Passive must not
                // start a fight over an old hit.
                selfAttackers.Clear();
                ignoreEventsBeforeMs = entity.World.ElapsedMilliseconds;
            }
            return null;
        }

        /// <summary>Returns null on success, otherwise the error code to show.</summary>
        public string TryOrderAttack(IServerPlayer byPlayer, Entity target)
        {
            if (sapi == null) return "notavailable";
            if (!IsOwnedBy(byPlayer)) return "notyourdog";
            if (!entity.Alive) return "notavailable";
            if (Stance < EnumDogStance.Protective) return "attack-stance";

            if (target == null || target.EntityId == entity.EntityId || !IsCombatant(target)
                || target.Pos.Dimension != entity.Pos.Dimension || IsProtectedFromDog(target, OwnerUid))
            {
                return "attack-invalid";
            }
            if (entity.Pos.SquareDistanceTo(target.Pos) > orderRange * orderRange) return "attack-toofar";

            long now = entity.World.ElapsedMilliseconds;

            // An order given during a recall replaces the recall.
            if (recallActive) StopRecall();
            recallBlocksCombatUntilMs = 0;

            orderedTargetId = target.EntityId;
            orderedUntilMs = now + orderDurationMs;
            huntSuppressedUntilMs = 0;

            // Drop a pursuit of anything else so the next AI tick picks up the ordered target.
            StopCombatTasks(target.EntityId);
            return null;
        }

        /// <summary>Returns null on success, otherwise the error code to show.</summary>
        public string TryCallOff(IServerPlayer byPlayer)
        {
            if (sapi == null) return "notavailable";
            if (!IsOwnedBy(byPlayer)) return "notyourdog";
            Disengage(true);
            return null;
        }

        /// <summary>Follow (true) or stay (false). Returns null on success, otherwise the error code to show.</summary>
        public string TrySetFollowing(IServerPlayer byPlayer, bool follow)
        {
            if (sapi == null) return "notavailable";
            if (!IsOwnedBy(byPlayer)) return "notyourdog";
            if (!entity.Alive) return "notavailable";

            entity.WatchedAttributes.SetBool(DogCommon.FollowAttribute, follow);

            // The latest command wins over an earlier flute call: no automatic re-runs of that call from here
            // on. Following takes over, or the dog stays.
            recallArrived = true;

            if (!follow && taskManager != null)
            {
                // Stay where you are: stop walking after the owner or around, also in the middle of a call.
                StopRecall();
                for (int slot = 0; slot < AiTaskManager.ActiveTasksSlotsNumber; slot++)
                {
                    IAiTask active = taskManager.ActiveTasksBySlot[slot];
                    if (active is AiTaskDogFollowOwner || active is AiTaskWander) taskManager.StopTask(slot);
                }
                entity.GetBehavior<EntityBehaviorTaskAI>()?.PathTraverser?.Stop();
            }
            return null;
        }

        /// <summary>Called when a collar claims this dog. A newly claimed dog always starts out neutral and following.</summary>
        public void OnClaimed()
        {
            entity.WatchedAttributes.SetInt(DogCommon.StanceAttribute, (int)EnumDogStance.Neutral);
            entity.WatchedAttributes.SetBool(DogCommon.FollowAttribute, true);
            Disengage(false);
        }

        /// <summary>Called when the collar comes off. The dog drops whatever it was doing for its former owner.</summary>
        public void OnReleased()
        {
            entity.WatchedAttributes.SetInt(DogCommon.StanceAttribute, (int)EnumDogStance.Neutral);
            entity.WatchedAttributes.SetBool(DogCommon.FollowAttribute, true);
            Disengage(false);

            // A call that is still under way ends with the ownership: a released dog neither keeps walking
            // to its former owner nor gets teleported to them.
            StopRecall();
            recallArrived = false;
        }

        /// <summary>
        /// Cancels a flute call that is under way. The vanilla recall task does not stop the path walker when
        /// it is stopped, so the dog would walk out the rest of its path; that is stopped here as well.
        /// </summary>
        private void StopRecall()
        {
            recallActive = false;
            if (taskManager == null) return;

            foreach (IAiTask task in taskManager.AllTasks)
            {
                if (task is AiTaskComeToOwner recall) recall.allowTeleportCount = 0;
            }

            bool stopped = false;
            for (int slot = 0; slot < AiTaskManager.ActiveTasksSlotsNumber; slot++)
            {
                if (taskManager.ActiveTasksBySlot[slot] is AiTaskComeToOwner)
                {
                    taskManager.StopTask(slot);
                    stopped = true;
                }
            }
            if (stopped) entity.GetBehavior<EntityBehaviorTaskAI>()?.PathTraverser?.Stop();
        }

        private void ClearOrder()
        {
            orderedTargetId = 0;
            orderedUntilMs = 0;
        }

        /// <summary>
        /// Stops the pursuit, cancels a bite that has not landed yet and forgets every grudge.
        /// Only damage that happens after this moment can start a new fight.
        /// </summary>
        public void Disengage(bool pauseHunting)
        {
            long now = entity.World.ElapsedMilliseconds;

            ClearOrder();
            selfAttackers.Clear();
            ignoreEventsBeforeMs = now;
            if (pauseHunting) huntSuppressedUntilMs = Math.Max(huntSuppressedUntilMs, now + huntPauseMs);

            StopCombatTasks(0);
        }

        private void StopCombatTasks(long exceptTargetId)
        {
            if (taskManager == null) return;

            for (int slot = 0; slot < AiTaskManager.ActiveTasksSlotsNumber; slot++)
            {
                IAiTask task = taskManager.ActiveTasksBySlot[slot];
                if (task is AiTaskDogMeleeAttack || task is AiTaskDogSeekEntity)
                {
                    Entity current = (task as AiTaskBaseTargetable)?.targetEntity;
                    if (exceptTargetId != 0 && current != null && current.EntityId == exceptTargetId) continue;
                    taskManager.StopTask(slot);
                }
            }

            foreach (IAiTask task in taskManager.AllTasks)
            {
                if (task is AiTaskDogMeleeAttack melee && !IsActive(melee)) melee.ForgetTarget();
                else if (task is AiTaskDogSeekEntity seek && !IsActive(seek)) seek.ForgetTarget();
            }
        }

        private bool IsActive(IAiTask task)
        {
            foreach (IAiTask active in taskManager.ActiveTasksBySlot)
            {
                if (ReferenceEquals(active, task)) return true;
            }
            return false;
        }

        #endregion

        public override void GetInfoText(StringBuilder infotext)
        {
            base.GetInfoText(infotext);
            if (!entity.Alive) return;

            if (OwnerUid != null)
            {
                infotext.AppendLine(Lang.Get("wolftaming:doginfo-stance", DogCommon.StanceName(Stance)));
                infotext.AppendLine(Lang.Get(Following ? "wolftaming:doginfo-mode-follow" : "wolftaming:doginfo-mode-stay"));
            }
            else
            {
                infotext.AppendLine(Lang.Get("wolftaming:doginfo-unclaimed"));
            }
        }
    }
}
