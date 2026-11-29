using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace WolfTaming
{
    /// <summary>
    /// Server-side memory of who recently hurt a player and whom a player recently hurt.
    /// Protective and aggressive dogs read it to defend and assist their owner.
    /// Records are plain entity ids with timestamps, so nothing is kept alive and nothing is saved.
    /// </summary>
    public class DogOwnerEvents
    {
        public const long MemoryMs = 30000;

        private class Record
        {
            public readonly Dictionary<long, long> Attackers = new Dictionary<long, long>();
            public readonly Dictionary<long, long> Victims = new Dictionary<long, long>();
        }

        private readonly Dictionary<string, Record> recordsByPlayerUid = new Dictionary<string, Record>();
        private readonly ICoreServerAPI sapi;

        public DogOwnerEvents(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
        }

        public void Attach()
        {
            sapi.Event.OnEntitySpawn += AddSensor;
            sapi.Event.OnEntityLoaded += AddSensor;
            sapi.Event.PlayerJoin += player => AddSensor(player.Entity);
            sapi.Event.PlayerDisconnect += player => recordsByPlayerUid.Remove(player.PlayerUID);
        }

        private void AddSensor(Entity entity)
        {
            if (entity is not EntityAgent) return;
            if (entity.GetBehavior<EntityBehaviorDogThreatSensor>() != null) return;
            entity.AddBehavior(new EntityBehaviorDogThreatSensor(entity, this));
        }

        private Record GetRecord(string playerUid, bool create)
        {
            if (!recordsByPlayerUid.TryGetValue(playerUid, out Record record) && create)
            {
                recordsByPlayerUid[playerUid] = record = new Record();
            }
            return record;
        }

        private static void Remember(Dictionary<long, long> map, long entityId, long nowMs)
        {
            if (map.Count > 32)
            {
                List<long> stale = new List<long>();
                foreach (var pair in map)
                {
                    if (nowMs - pair.Value > MemoryMs) stale.Add(pair.Key);
                }
                foreach (long id in stale) map.Remove(id);
                if (map.Count > 32) map.Clear();
            }
            map[entityId] = nowMs;
        }

        public void NotePlayerAttackedBy(string playerUid, Entity attacker)
        {
            Remember(GetRecord(playerUid, true).Attackers, attacker.EntityId, sapi.World.ElapsedMilliseconds);
        }

        public void NotePlayerHit(string playerUid, Entity victim)
        {
            Remember(GetRecord(playerUid, true).Victims, victim.EntityId, sapi.World.ElapsedMilliseconds);
        }

        /// <summary>When the given entity last damaged the player, or long.MinValue.</summary>
        public long AttackedPlayerAtMs(string playerUid, long entityId)
        {
            Record record = GetRecord(playerUid, false);
            return record != null && record.Attackers.TryGetValue(entityId, out long ms) ? ms : long.MinValue;
        }

        /// <summary>When the player last damaged the given entity, or long.MinValue.</summary>
        public long HitByPlayerAtMs(string playerUid, long entityId)
        {
            Record record = GetRecord(playerUid, false);
            return record != null && record.Victims.TryGetValue(entityId, out long ms) ? ms : long.MinValue;
        }

        /// <summary>Ids of everything that recently fought the player, most useful first is up to the caller.</summary>
        public void CollectCandidates(string playerUid, List<long> into)
        {
            Record record = GetRecord(playerUid, false);
            if (record == null) return;
            long now = sapi.World.ElapsedMilliseconds;
            foreach (var pair in record.Attackers)
            {
                if (now - pair.Value <= MemoryMs) into.Add(pair.Key);
            }
            foreach (var pair in record.Victims)
            {
                if (now - pair.Value <= MemoryMs && !into.Contains(pair.Key)) into.Add(pair.Key);
            }
        }
    }

    /// <summary>
    /// Passive listener added to creatures and players on the server. It only reports damage that
    /// involves a player to <see cref="DogOwnerEvents"/>; it never changes the damage.
    /// </summary>
    public class EntityBehaviorDogThreatSensor : EntityBehavior
    {
        private readonly DogOwnerEvents events;

        public EntityBehaviorDogThreatSensor(Entity entity, DogOwnerEvents events) : base(entity)
        {
            this.events = events;
        }

        public override string PropertyName() => "wolftamingthreatsensor";

        public override void OnEntityReceiveDamage(DamageSource damageSource, ref float damage)
        {
            if (damage <= 0 || damageSource == null || damageSource.Type == EnumDamageType.Heal) return;

            Entity cause = damageSource.GetCauseEntity();
            if (cause == null || cause.EntityId == entity.EntityId) return;

            if (entity is EntityPlayer victim && victim.PlayerUID != null)
            {
                events.NotePlayerAttackedBy(victim.PlayerUID, cause);
            }
            if (cause is EntityPlayer attacker && attacker.PlayerUID != null)
            {
                events.NotePlayerHit(attacker.PlayerUID, entity);
            }
        }
    }
}
