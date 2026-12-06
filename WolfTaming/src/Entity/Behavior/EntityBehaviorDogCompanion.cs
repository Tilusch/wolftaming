using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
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
        /// <summary>Server side saved attribute: the spot a dog that was told to stay hunts around.</summary>
        private const string HuntPostAttribute = "wolftamingHuntPost";

        // What an Aggressive dog hunts on its own. All of it comes from the behavior's JSON, see Initialize.
        private string[] huntCodes = Array.Empty<string>();
        private string[] neverHuntCodes = Array.Empty<string>();
        private bool huntBredAnimals;
        private float huntLeashRange = 40f;
        private float huntStayRange = 20f;
        private long huntPatienceMs = 20000;
        private long huntGiveUpMs = 120000;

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
        private readonly Dictionary<AssetLocation, bool> huntableByCode = new Dictionary<AssetLocation, bool>();
        private readonly Dictionary<long, long> quarrySinceMs = new Dictionary<long, long>();
        private long lastPursuedId, lastBittenId;
        private long leashAtMs = long.MinValue;
        private bool leashAllowsHunting;
        private double leashX, leashY, leashZ;
        private float leashRange;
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

            // Hunting, the Aggressive stance. "*" may stand anywhere in a code; a code without a domain is
            // compared with the creature's code without its domain, so "drifter-*" also fits another mod's
            // drifters, while "wolftaming:dog-*" names this mod's dogs only.
            //   huntEntityCodes       what is hunted; ["*"] = every creature
            //   neverHuntEntityCodes  what is not hunted even so
            //   huntBredAnimals       false = animals born in captivity (generation 1 and up) are spared
            //   huntLeashRange        a following dog only hunts what is within this many blocks of its owner
            //   huntStayRange         a dog that stays only hunts what is within this many blocks of its spot
            //   huntPatienceSeconds   a hunt that brings no bite for this long is given up
            //   huntGiveUpSeconds     and that animal is then left alone for this long
            huntCodes = CodeList(attributes["huntEntityCodes"]);
            neverHuntCodes = CodeList(attributes["neverHuntEntityCodes"]);
            huntBredAnimals = attributes["huntBredAnimals"].AsBool(false);
            huntLeashRange = attributes["huntLeashRange"].AsFloat(40f);
            huntStayRange = attributes["huntStayRange"].AsFloat(20f);
            huntPatienceMs = (long)(attributes["huntPatienceSeconds"].AsFloat(20f) * 1000);
            huntGiveUpMs = (long)(attributes["huntGiveUpSeconds"].AsFloat(120f) * 1000);

            engageRange = attributes["engageRange"].AsFloat(45f);
            orderRange = attributes["orderRange"].AsFloat(60f);
            orderDurationMs = (long)(attributes["orderDurationSeconds"].AsFloat(60f) * 1000);
            huntPauseMs = (long)(attributes["huntPauseSeconds"].AsFloat(10f) * 1000);
            vanillaRecallReruns = attributes["vanillaRecallReruns"].AsBool(false);

            sapi = entity.World.Api as ICoreServerAPI;
        }

        private static string[] CodeList(JsonObject json)
        {
            List<string> codes = new List<string>();
            foreach (string code in json.AsArray<string>(Array.Empty<string>()))
            {
                if (!string.IsNullOrWhiteSpace(code)) codes.Add(code.Trim());
            }
            return codes.ToArray();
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

                // A dog that was told to stay now stays where the call took it, so that is its post from here on.
                if (!Following && OwnerUid != null) SetHuntPost();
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
                long now = entity.World.ElapsedMilliseconds;
                return CombatPossible
                    && !recallActive
                    && EffectiveStance == EnumDogStance.Aggressive
                    && now >= huntSuppressedUntilMs
                    && HuntLeash(now);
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

        #region Hunting (Aggressive)

        /// <summary>
        /// What an Aggressive dog goes for on its own: every living land creature whose code fits
        /// huntEntityCodes ("*" = all of them), with the exceptions below. None of this limits self-defence,
        /// the defence of the owner or an attack order.
        /// </summary>
        private bool IsQuarry(Entity e, long now)
        {
            if (!IsHuntableCode(e.Code)) return false;

            // People, and everything that is or can be somebody's: never on the dog's own initiative.
            if (e is EntityPlayer || e is EntityAnimalBot) return false;
            if (DogCommon.GetOwnerUid(e) != null || e.WatchedAttributes.GetString("guardedPlayerUid") != null) return false;
            if (e.GetBehavior<EntityBehaviorOwnable>() != null || e.GetBehavior<EntityBehaviorCommandable>() != null) return false;

            // A dog hunts on land. What swims or flies is out of its reach.
            if (e.Properties.Habitat != EnumHabitat.Land) return false;

            // Farm animals born in captivity. The herding task tells them from wild ones the same way.
            if (!huntBredAnimals && e.WatchedAttributes.GetInt("generation", 0) > 0) return false;

            // Quarry the dog has given up on is left alone for a while.
            if (quarrySinceMs.TryGetValue(e.EntityId, out long sinceMs))
            {
                long age = now - sinceMs;
                if (age > huntPatienceMs && age <= huntPatienceMs + huntGiveUpMs) return false;
            }

            // The leash: near the owner, or near the spot where the dog was told to stay.
            if (!HuntLeash(now)) return false;
            return e.Pos.SquareDistanceTo(leashX, leashY, leashZ) <= leashRange * leashRange;
        }

        private bool IsHuntableCode(AssetLocation code)
        {
            if (huntableByCode.TryGetValue(code, out bool known)) return known;

            bool huntable = FitsAny(huntCodes, code) && !FitsAny(neverHuntCodes, code);
            huntableByCode[code] = huntable;
            return huntable;
        }

        private static bool FitsAny(string[] patterns, AssetLocation code)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                string pattern = patterns[i];
                string text = pattern.Contains(':') ? code.Domain + ":" + code.Path : code.Path;
                if (WildcardUtil.Match(pattern, text)) return true;
            }
            return false;
        }

        /// <summary>
        /// Works out where the dog may hunt: within huntLeashRange of its owner while it follows and the
        /// owner is around, otherwise within huntStayRange of its post. The post is the spot where it was
        /// told to stay, or, when a following dog's owner is not around, the spot where it stood when that
        /// was first noticed. A hunt never takes the dog far from its post. If something else did (the
        /// defence of its owner, an order, a rope), the dog stays where that ended, like a staying dog
        /// always does, and that place is its post from then on. Returns false when the dog may not hunt
        /// at all (on a rope). The answer is kept for the current millisecond.
        /// </summary>
        private bool HuntLeash(long now)
        {
            if (leashAtMs == now) return leashAllowsHunting;

            if (DogCommon.IsTiedUp(entity))
            {
                leashAtMs = now;
                return leashAllowsHunting = false;
            }

            EntityPlayer owner = Following ? DogCommon.PresentOwner(entity) : null;
            if (owner != null)
            {
                if (entity.Attributes.HasAttribute(HuntPostAttribute)) entity.Attributes.RemoveAttribute(HuntPostAttribute);
                leashX = owner.Pos.X;
                leashY = owner.Pos.Y;
                leashZ = owner.Pos.Z;
                leashRange = huntLeashRange;
            }
            else
            {
                ITreeAttribute post = entity.Attributes.GetTreeAttribute(HuntPostAttribute) ?? SetHuntPost();
                leashX = post.GetDouble("x");
                leashY = post.GetDouble("y");
                leashZ = post.GetDouble("z");
                leashRange = huntStayRange;

                double farFromPost = huntStayRange * 1.5 + 4;
                if (entity.Pos.SquareDistanceTo(leashX, leashY, leashZ) > farFromPost * farFromPost && !IsFightingNow())
                {
                    SetHuntPost();
                    leashX = entity.Pos.X;
                    leashY = entity.Pos.Y;
                    leashZ = entity.Pos.Z;
                }
            }
            leashAtMs = now;
            return leashAllowsHunting = true;
        }

        private ITreeAttribute SetHuntPost()
        {
            ITreeAttribute post = new TreeAttribute();
            post.SetDouble("x", entity.Pos.X);
            post.SetDouble("y", entity.Pos.Y);
            post.SetDouble("z", entity.Pos.Z);
            entity.Attributes[HuntPostAttribute] = post;
            leashAtMs = long.MinValue;
            return post;
        }

        private void ClearHuntPost()
        {
            entity.Attributes.RemoveAttribute(HuntPostAttribute);
            leashAtMs = long.MinValue;
        }

        /// <summary>
        /// Told by the pursuit when its search has picked a quarry. From here the dog has
        /// huntPatienceSeconds to get a bite in, and that much again after every bite.
        /// </summary>
        public void OnHuntStarted(Entity quarry)
        {
            long now = entity.World.ElapsedMilliseconds;

            if (quarrySinceMs.TryGetValue(quarry.EntityId, out long sinceMs) && now - sinceMs <= huntPatienceMs + huntGiveUpMs) return;

            // Keep the memory small: drop what has run out, and if that is not enough, the oldest note.
            if (quarrySinceMs.Count >= 64)
            {
                List<long> over = new List<long>();
                long oldestId = 0, oldestMs = long.MaxValue;
                foreach (var pair in quarrySinceMs)
                {
                    if (now - pair.Value > huntPatienceMs + huntGiveUpMs) over.Add(pair.Key);
                    if (pair.Value < oldestMs) { oldestMs = pair.Value; oldestId = pair.Key; }
                }
                foreach (long id in over) quarrySinceMs.Remove(id);
                if (quarrySinceMs.Count >= 64) quarrySinceMs.Remove(oldestId);
            }
            quarrySinceMs[quarry.EntityId] = now;
        }

        /// <summary>
        /// Told by the pursuit and by the bite task whom they go for, whatever the reason. Disengage needs
        /// it: by the time a flute call gets there, the vanilla flute has already stopped both tasks.
        /// </summary>
        public void OnEngaged(Entity target, bool biting)
        {
            if (biting) lastBittenId = target.EntityId;
            else lastPursuedId = target.EntityId;
        }

        /// <summary>Told by the bite task when a bite has landed.</summary>
        public void OnBiteLanded(Entity target)
        {
            if (quarrySinceMs.ContainsKey(target.EntityId)) quarrySinceMs[target.EntityId] = entity.World.ElapsedMilliseconds;
        }

        /// <summary>
        /// Told by the pursuit when it drops a hunt for something more urgent. The time that fight takes
        /// must not count as a hunt without a bite, so the next hunt for this quarry starts its clock anew.
        /// </summary>
        public void OnHuntPutAside(long quarryId)
        {
            quarrySinceMs.Remove(quarryId);
        }

        /// <summary>Gives up on this quarry now: it is not hunted again for huntGiveUpSeconds.</summary>
        public void LeaveQuarryAlone(long quarryId)
        {
            if (quarryId == 0) return;
            quarrySinceMs[quarryId] = entity.World.ElapsedMilliseconds - huntPatienceMs - 1;
        }

        #endregion

        private bool IsFresh(long eventMs, long now)
        {
            return eventMs != long.MinValue && eventMs > ignoreEventsBeforeMs && now - eventMs <= DogOwnerEvents.MemoryMs;
        }

        /// <summary>
        /// Says whether, and why, this dog may attack the given entity right now.
        ///   Passive    - nothing.
        ///   Neutral    - whoever damaged the dog.
        ///   Protective - also whoever damaged the owner, whatever the owner hit, and ordered targets.
        ///   Aggressive - also every creature that <see cref="IsQuarry"/> lets it hunt.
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

            if (stance == EnumDogStance.Aggressive && !recallActive && now >= huntSuppressedUntilMs && IsQuarry(e, now)) return EnumDogTargetReason.Hunt;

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
                // An old attacker or a lapsed order may by now be nothing more than quarry. That is the search's business.
                if (reason == EnumDogTargetReason.None || reason == EnumDogTargetReason.Hunt) continue;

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

            // Stay makes this spot the dog's post: an Aggressive dog hunts around it and no farther.
            if (follow) ClearHuntPost();
            else SetHuntPost();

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
            ClearHuntPost();
            Disengage(false);
        }

        /// <summary>Called when the collar comes off. The dog drops whatever it was doing for its former owner.</summary>
        public void OnReleased()
        {
            entity.WatchedAttributes.SetInt(DogCommon.StanceAttribute, (int)EnumDogStance.Neutral);
            entity.WatchedAttributes.SetBool(DogCommon.FollowAttribute, true);
            ClearHuntPost();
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
        /// Only damage that happens after this moment can start a new fight. What the dog went for last
        /// is not hunted for a while, so an Aggressive dog that was called off or called back does not run
        /// straight after it again.
        /// </summary>
        public void Disengage(bool pauseHunting)
        {
            long now = entity.World.ElapsedMilliseconds;

            ClearOrder();
            selfAttackers.Clear();
            ignoreEventsBeforeMs = now;
            LeaveQuarryAlone(lastPursuedId);
            LeaveQuarryAlone(lastBittenId);
            lastPursuedId = lastBittenId = 0;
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
