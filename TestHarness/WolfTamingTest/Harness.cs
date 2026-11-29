// Test-only scenario runner for the headless 1.22.7 dedicated server.
// Scenarios drive the server exclusively through real client packets sent by bot players and then
// read the resulting server state (entity attributes, inventories, AI tasks, the ownership registry).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.Server;

namespace WolfTamingTest
{
    public sealed class Wait
    {
        public Func<bool> Until; public int TimeoutMs; public string What; public bool Quiet;
        public static Wait Ms(int ms) => new Wait { Until = () => false, TimeoutMs = ms, What = null };
        /// <summary>Waits for a condition and records a PASS/FAIL check under the given name.</summary>
        public static Wait For(string what, Func<bool> until, int timeoutMs = 10000) => new Wait { Until = until, TimeoutMs = timeoutMs, What = what };
        /// <summary>Waits for a condition without recording a check (setup steps).</summary>
        public static Wait Until_(Func<bool> until, int timeoutMs = 10000) => new Wait { Until = until, TimeoutMs = timeoutMs, What = null, Quiet = true };
    }

    public partial class HarnessSystem : ModSystem
    {
        public const string DogGroup = "wolftaming-dog";
        public const string ElkGroup = "mountableanimal";
        public const string StanceAttr = "wolftamingStance";

        ICoreServerAPI sapi;
        ServerMain server;
        BotNetServer net;
        readonly Dictionary<string, Bot> bots = new Dictionary<string, Bot>();

        IEnumerator<Wait> running; Wait current; long currentDeadline; string scenarioName;
        readonly List<object> checks = new List<object>();
        readonly Dictionary<string, object> facts = new Dictionary<string, object>();
        int failed, passed;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            server = (ServerMain)api.World;
            net = new BotNetServer();
            server.MainSockets[0] = net;      // slot 0 is unused on a dedicated server; the engine polls it like its TCP socket

            api.Event.RegisterGameTickListener(Tick, 20);

            string auto = Environment.GetEnvironmentVariable("WTT_SCENARIO");
            if (!string.IsNullOrEmpty(auto))
            {
                api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => Start(auto));
            }
        }

        void Start(string name)
        {
            scenarioName = name;
            var method = GetType().GetMethod("Scenario_" + name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (method == null)
            {
                sapi.Logger.Error("[wtt] unknown scenario " + name);
                Check("scenario exists: " + name, false);
                running = Empty();
                return;
            }
            running = (IEnumerator<Wait>)method.Invoke(this, null);
            sapi.Logger.Notification("[wtt] scenario '{0}' started", name);

            Check("mod wolftaming is enabled", sapi.ModLoader.IsModEnabled("wolftaming"));
            Check("PetAI is absent", !sapi.ModLoader.IsModEnabled("petai"), string.Join(",", sapi.ModLoader.Mods.Select(m => m.Info.ModID + "@" + m.Info.Version)));
            facts["gameVersion"] = GameVersion.ShortGameVersion;
            facts["mods"] = sapi.ModLoader.Mods.Select(m => m.Info.ModID + "@" + m.Info.Version).ToArray();
        }

        IEnumerator<Wait> Empty() { yield break; }

        void Tick(float dt)
        {
            if (running == null) return;
            if (current != null)
            {
                bool ok = false;
                try { ok = current.Until(); } catch (Exception e) { Check("wait:" + current.What, false, e.ToString()); }
                if (!ok && sapi.World.ElapsedMilliseconds < currentDeadline) return;
                if (current.What != null) Check(current.What, ok, ok ? null : "timeout " + current.TimeoutMs + "ms");
                current = null;
            }
            bool more;
            try { more = running.MoveNext(); }
            catch (Exception e) { Check("scenario-exception", false, e.ToString()); more = false; }
            if (more) { current = running.Current; currentDeadline = sapi.World.ElapsedMilliseconds + current.TimeoutMs; }
            else Finish();
        }

        bool Check(string name, bool pass, string detail = null)
        {
            if (pass) passed++; else failed++;
            checks.Add(new { name, pass, detail });
            sapi.Logger.Notification("[wtt] {0} {1} {2}", pass ? "PASS" : "FAIL", name, detail ?? "");
            return pass;
        }

        void Note(string key, object value)
        {
            facts[key] = value;
            sapi.Logger.Notification("[wtt] NOTE {0} = {1}", key, JsonConvert.SerializeObject(value));
        }

        void Finish()
        {
            running = null;
            foreach (var b in bots.Values)
            {
                if (b.DisconnectReason != null && b.DisconnectReason.ToLowerInvariant().Contains("exception")) Check("bot " + b.Name + " was never kicked by a server exception", false, b.DisconnectReason);
            }
            facts["botChat"] = bots.ToDictionary(b => b.Key, b => (object)b.Value.ChatLog.ToArray());
            string path = Path.Combine(GamePaths.DataPath, "wtt-report-" + scenarioName + ".json");
            File.WriteAllText(path, JsonConvert.SerializeObject(new { scenario = scenarioName, passed, failed, checks, facts }, Formatting.Indented));
            sapi.Logger.Notification("[wtt] scenario '{0}' finished, passed={1}, failed={2}, report={3}", scenarioName, passed, failed, path);
            if (Environment.GetEnvironmentVariable("WTT_EXIT") == "1")
            {
                server.ReceiveServerConsole("/stop " + (failed > 0 ? 3 : 0));
            }
        }

        // ------------------------------------------------------------------ world helpers

        Vec3d Spawnpoint => sapi.World.DefaultSpawnPosition.XYZ;

        Vec3d Ground(double x, double z)
        {
            int y = sapi.World.BlockAccessor.GetTerrainMapheightAt(new BlockPos((int)x, 0, (int)z, 0));
            return new Vec3d(x, y + 1, z);
        }

        Entity Spawn(string code, Vec3d pos, string tag = null)
        {
            EntityProperties type = sapi.World.GetEntityType(new AssetLocation(code));
            if (type == null) throw new Exception("no entity type " + code);
            Entity e = sapi.World.ClassRegistry.CreateEntity(type);
            e.Pos.SetPos(pos.X, pos.Y, pos.Z);
            e.Pos.SetYaw(0);
            if (tag != null) e.WatchedAttributes.SetString("wttTag", tag);
            sapi.World.SpawnEntity(e);
            return e;
        }

        Entity FindTagged(string tag) => sapi.World.LoadedEntities.Values.FirstOrDefault(e => e.WatchedAttributes.GetString("wttTag") == tag);

        void Console(string cmd) => server.ReceiveServerConsole(cmd);
        static string P(EntityPos p) => $"{p.X:0.0},{p.Y:0.0},{p.Z:0.0}";
        static string Code(ItemSlot s) => s?.Itemstack?.Collectible?.Code?.ToString();
        static string Code(Entity e) => e?.Code?.ToString();

        // ------------------------------------------------------------------ bot helpers

        Bot Join(string name)
        {
            var bot = new Bot(net, name, "WttUid" + name);     // stable uid: it is the save key across restarts
            bots[name] = bot;
            return bot;
        }

        IEnumerable<Wait> JoinSurvival(params Bot[] who)
        {
            yield return Wait.For("bots joined: " + string.Join(",", who.Select(b => b.Name)), () => who.All(b => b.Playing), 30000);
            foreach (var b in who) Console("/gamemode " + b.Name + " survival");
            yield return Wait.Until_(() => who.All(b => b.Playing && b.Player.WorldData.CurrentGameMode == EnumGameMode.Survival), 5000);
            yield return Wait.Ms(500);
        }

        IEnumerable<Wait> MoveTo(Bot b, Vec3d pos)
        {
            // Position packets are rejected beyond 128 blocks per step; a server teleport covers long distances.
            if (b.Entity.Pos.DistanceTo(pos) > 100)
            {
                bool done = false;
                b.Entity.TeleportToDouble(pos.X, pos.Y, pos.Z, () => done = true);
                yield return Wait.Until_(() => done && b.Entity.Pos.DistanceTo(pos) < 1, 30000);
                yield return Wait.Ms(300);
            }
            else
            {
                b.SendPosition(pos.X, pos.Y, pos.Z, b.Entity.Pos.Yaw, b.Entity.Pos.Pitch);
                yield return Wait.Until_(() => b.Entity.Pos.DistanceTo(pos) < 0.2, 3000);
            }
        }

        /// <summary>Stands the bot right next to an entity (interactions need the entity within reach).</summary>
        IEnumerable<Wait> StandNextTo(Bot b, Entity e, double dist = 1.6)
        {
            Vec3d p = new Vec3d(e.Pos.X + dist, e.Pos.Y, e.Pos.Z);
            foreach (var w in MoveTo(b, p)) yield return w;
        }

        ItemSlot Hotbar(Bot b, int slot) => b.Player.InventoryManager.GetHotbarInventory()[slot];
        ItemSlot Active(Bot b) => b.Player.InventoryManager.ActiveHotbarSlot;

        int HotbarSlotOf(Bot b, string codeContains)
        {
            for (int i = 0; i < 10; i++) if (Code(Hotbar(b, i))?.Contains(codeContains) == true) return i;
            return -1;
        }

        int CountInHotbar(Bot b, string codeContains)
        {
            int n = 0;
            for (int i = 0; i < 10; i++) if (Code(Hotbar(b, i))?.Contains(codeContains) == true) n += Hotbar(b, i).StackSize;
            return n;
        }

        /// <summary>Puts an item stack into a free hotbar slot of the bot (server side, like /giveitem).</summary>
        int Give(Bot b, string code, int quantity = 1)
        {
            var loc = new AssetLocation(code);
            CollectibleObject coll = (CollectibleObject)sapi.World.GetItem(loc) ?? sapi.World.GetBlock(loc);
            if (coll == null) throw new Exception("no such item " + code);
            for (int i = 0; i < 10; i++)
            {
                if (Hotbar(b, i).Empty)
                {
                    Hotbar(b, i).Itemstack = new ItemStack(coll, quantity);
                    Hotbar(b, i).MarkDirty();
                    return i;
                }
            }
            throw new Exception("hotbar full for " + b.Name);
        }

        void ClearHotbar(Bot b)
        {
            for (int i = 0; i < 10; i++) { Hotbar(b, i).Itemstack = null; Hotbar(b, i).MarkDirty(); }
        }

        IEnumerable<Wait> Hold(Bot b, int slot)
        {
            b.SelectHotbarSlot(slot);
            yield return Wait.Until_(() => b.Player.InventoryManager.ActiveHotbarSlotNumber == slot, 3000);
        }

        IEnumerable<Wait> HoldEmpty(Bot b)
        {
            int slot = Enumerable.Range(0, 10).First(i => Hotbar(b, i).Empty);
            foreach (var w in Hold(b, slot)) yield return w;
        }

        int BoxIndexFor(Entity e, string apCode)
        {
            var boxes = e.GetBehavior<EntityBehaviorSelectionBoxes>()?.selectionBoxes;
            if (boxes == null) return -1;
            for (int i = 0; i < boxes.Length; i++) if (boxes[i].AttachPoint.Code == apCode) return i + 1;   // 0 = the entity's own box
            return -1;
        }

        string[] BoxCodes(Entity e) => e.GetBehavior<EntityBehaviorSelectionBoxes>()?.selectionBoxes.Select(x => x.AttachPoint.Code).ToArray() ?? Array.Empty<string>();

        IEnumerable<Wait> WaitForBoxes(Entity e)
        {
            // server-side selection boxes are filled in on the first ticks after spawn
            yield return Wait.Until_(() => BoxCodes(e).Length > 0, 8000);
        }

        /// <summary>Ctrl + right click on a gear slot of an entity with whatever the bot holds (or an empty hand).</summary>
        IEnumerable<Wait> CtrlClick(Bot b, Entity e, string apCode, int settleMs = 350)
        {
            int box = BoxIndexFor(e, apCode);
            if (box <= 0) throw new Exception("entity " + e.Code + " has no selection box " + apCode + " (has: " + string.Join(",", BoxCodes(e)) + ")");
            b.Key(EnumEntityAction.CtrlKey, true);
            b.EntityInteraction(e, 1, box);
            yield return Wait.Ms(settleMs);
            b.Key(EnumEntityAction.CtrlKey, false);
            yield return Wait.Ms(60);
        }

        /// <summary>Plain right click on the entity (box 0) or one of its gear slots.</summary>
        IEnumerable<Wait> Click(Bot b, Entity e, string apCode = null, int settleMs = 250)
        {
            int box = apCode == null ? 0 : BoxIndexFor(e, apCode);
            b.EntityInteraction(e, 1, box);
            yield return Wait.Ms(settleMs);
        }

        /// <summary>
        /// Uses the held item like a right mouse press and release. A real client sends this packet only when the
        /// item handled the click on the client, which the flute always does (outside its cooldown).
        /// </summary>
        IEnumerable<Wait> UseHeldItem(Bot b, bool sneak = false)
        {
            if (sneak) { b.Key(EnumEntityAction.ShiftKey, true); b.Key(EnumEntityAction.Sneak, true); yield return Wait.Ms(80); }
            b.HandInteraction(EnumHandInteractNw.StartHeldItemUse, EnumHandInteract.HeldItemInteract);
            yield return Wait.Ms(150);
            b.HandInteraction(EnumHandInteractNw.StopHeldItemUse, EnumHandInteract.HeldItemInteract, null, -1, false, 1);
            yield return Wait.Ms(80);
            if (sneak) { b.Key(EnumEntityAction.ShiftKey, false); b.Key(EnumEntityAction.Sneak, false); yield return Wait.Ms(60); }
        }

        // ------------------------------------------------------------------ state readers

        ModSystemEntityOwnership Ownership => sapi.ModLoader.GetModSystem<ModSystemEntityOwnership>();

        static string OwnerUid(Entity e) => e?.WatchedAttributes.GetTreeAttribute("ownedby")?.GetString("uid");

        EntityOwnership Record(Bot b, string group)
        {
            if (Ownership.OwnerShipsByPlayerUid.TryGetValue(b.Uid, out var byGroup) && byGroup != null && byGroup.TryGetValue(group, out var rec)) return rec;
            return null;
        }

        static int Stance(Entity e) => e.WatchedAttributes.GetInt(StanceAttr, 1);
        static float Health(Entity e) => e.GetBehavior<EntityBehaviorHealth>()?.Health ?? -1;

        static AiTaskManager Tasks(Entity e) => e.GetBehavior<EntityBehaviorTaskAI>()?.TaskManager;

        static string[] ActiveTasks(Entity e)
            => Tasks(e)?.ActiveTasksBySlot.Where(t => t != null).Select(t => t.GetType().Name).ToArray() ?? Array.Empty<string>();

        static bool TaskActive(Entity e, string typeName) => ActiveTasks(e).Contains(typeName);

        static bool Fighting(Entity e) => TaskActive(e, "AiTaskDogMeleeAttack") || TaskActive(e, "AiTaskDogSeekEntity");

        static Entity CombatTarget(Entity e)
        {
            foreach (var t in Tasks(e)?.ActiveTasksBySlot ?? Array.Empty<IAiTask>())
            {
                if (t is AiTaskBaseTargetable tt && (t.GetType().Name == "AiTaskDogMeleeAttack" || t.GetType().Name == "AiTaskDogSeekEntity") && tt.targetEntity != null) return tt.targetEntity;
            }
            return null;
        }

        ItemSlot GearSlot(Entity e, string apCode)
        {
            var att = e.GetBehavior<EntityBehaviorAttachable>();
            int box = BoxIndexFor(e, apCode);
            return box <= 0 ? null : att?.GetSlotFromSelectionBoxIndex(box - 1);
        }

        string GearCode(Entity e, string apCode) => Code(GearSlot(e, apCode));

        bool SawMessage(Bot b, string contains) => b.ChatLog.Any(m => m != null && m.Contains(contains));

        int MessageCount(Bot b, string contains) => b.ChatLog.Count(m => m != null && m.Contains(contains));

        /// <summary>Hurts an entity as if another entity had bitten it. Used to stage "X attacked Y" deterministically.</summary>
        static bool Hurt(Entity victim, Entity attacker, float damage)
        {
            return victim.ReceiveDamage(new DamageSource
            {
                Source = attacker is EntityPlayer ? EnumDamageSource.Player : EnumDamageSource.Entity,
                SourceEntity = attacker,
                Type = EnumDamageType.BluntAttack,
                DamageTier = 0,
                KnockbackStrength = 0
            }, damage);
        }

        JsonObject TaskConfig(Entity e, string taskCode)
        {
            foreach (JsonObject behavior in e.Properties.Server.BehaviorsAsJsonObj)
            {
                if (behavior["code"].AsString() != "taskai") continue;
                foreach (JsonObject task in behavior["aitasks"].AsArray())
                {
                    if (task["code"].AsString() == taskCode) return task;
                }
            }
            return null;
        }

        IEnumerable<Wait> LeaveAll()
        {
            foreach (var b in bots.Values) if (b.Playing) b.Leave();
            yield return Wait.Until_(() => sapi.World.AllOnlinePlayers.Length == 0, 5000);
        }
    }
}
