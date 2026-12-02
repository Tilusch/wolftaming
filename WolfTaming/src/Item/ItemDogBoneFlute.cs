using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The Dog Bone Flute is the vanilla bone flute pointed at the dog ownership group instead of the elk's.
    ///
    ///   Right click            - call the dog. This is the unchanged vanilla flute code: same sound, cooldown,
    ///                            range limit and recall task as for an elk.
    ///   Shift + right click    - order the dog to attack the creature you are looking at (Protective/Aggressive).
    ///   Tool mode key (F)      - choose the stance, tell the dog to follow or stay, call it off, or give the
    ///                            attack order from the menu (Shift makes a rider dismount, the menu does not).
    ///
    /// Every command is validated and carried out on the server.
    /// </summary>
    public class ItemDogBoneFlute : ItemFlute
    {
        public const int FollowToolMode = 4;
        public const int StayToolMode = 5;
        public const int CallOffToolMode = 6;
        public const int AttackToolMode = 7;
        public const float AttackOrderLookRange = 24f;
        private const long CommandCooldownMs = 500;

        private SkillItem[] toolModes;
        private readonly Dictionary<string, long> lastCommandMsByPlayerUid = new Dictionary<string, long>();

        public ItemDogBoneFlute()
        {
            GroupCode = DogCommon.OwnershipGroup;
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);

            toolModes = new SkillItem[]
            {
                new SkillItem() { Code = new AssetLocation("wolftaming", "stance-passive"), Name = Lang.Get("wolftaming:dogstance-passive") },
                new SkillItem() { Code = new AssetLocation("wolftaming", "stance-neutral"), Name = Lang.Get("wolftaming:dogstance-neutral") },
                new SkillItem() { Code = new AssetLocation("wolftaming", "stance-protective"), Name = Lang.Get("wolftaming:dogstance-protective") },
                new SkillItem() { Code = new AssetLocation("wolftaming", "stance-aggressive"), Name = Lang.Get("wolftaming:dogstance-aggressive") },
                new SkillItem() { Code = new AssetLocation("wolftaming", "follow"), Name = Lang.Get("wolftaming:dogcommand-follow"), Linebreak = true },
                new SkillItem() { Code = new AssetLocation("wolftaming", "stay"), Name = Lang.Get("wolftaming:dogcommand-stay") },
                new SkillItem() { Code = new AssetLocation("wolftaming", "calloff"), Name = Lang.Get("wolftaming:dogcommand-calloff") },
                new SkillItem() { Code = new AssetLocation("wolftaming", "attack"), Name = Lang.Get("wolftaming:dogcommand-attack") }
            };

            if (api is ICoreClientAPI capi)
            {
                // Letter icons for the tool mode menu and the HUD. They are decoration: if drawing one fails,
                // the menu still works with its hover texts.
                string[] letters = { "Pa", "Ne", "Pr", "Ag", "Fo", "St", "X", "At" };
                try
                {
                    for (int i = 0; i < toolModes.Length; i++) toolModes[i].WithLetterIcon(capi, letters[i]);
                }
                catch (System.Exception e)
                {
                    api.Logger.Warning("[wolftaming] Could not create the dog flute's tool mode icons: " + e.Message);
                }
            }
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            if (toolModes != null)
            {
                foreach (SkillItem mode in toolModes) mode?.Dispose();
                toolModes = null;
            }
            base.OnUnloaded(api);
        }

        #region Finding the player's dog

        private Entity FindOwnedDogServer(IServerPlayer player)
        {
            var ownership = api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
            if (ownership?.OwnerShipsByPlayerUid == null) return null;
            if (!ownership.OwnerShipsByPlayerUid.TryGetValue(player.PlayerUID, out var byGroup) || byGroup == null) return null;
            if (!byGroup.TryGetValue(GroupCode, out EntityOwnership record) || record == null) return null;

            Entity dog = api.World.GetEntityById(record.EntityId);
            if (dog == null || DogCommon.GetOwnerUid(dog) != player.PlayerUID) return null;
            return dog;
        }

        private bool HasDogRecordServer(IServerPlayer player)
        {
            var ownership = api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
            return ownership?.OwnerShipsByPlayerUid != null
                && ownership.OwnerShipsByPlayerUid.TryGetValue(player.PlayerUID, out var byGroup)
                && byGroup != null
                && byGroup.ContainsKey(GroupCode);
        }

        private Entity FindOwnedDogClient()
        {
            var ownership = api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
            if (ownership?.SelfOwnerShips == null) return null;
            if (!ownership.SelfOwnerShips.TryGetValue(GroupCode, out EntityOwnership record) || record == null) return null;
            return api.World.GetEntityById(record.EntityId);
        }

        /// <summary>Resolves the calling player's loaded dog and tells them why not if there is none.</summary>
        private EntityBehaviorDogCompanion ResolveCompanion(IServerPlayer player)
        {
            Entity dog = FindOwnedDogServer(player);
            EntityBehaviorDogCompanion companion = dog?.GetBehavior<EntityBehaviorDogCompanion>();
            if (companion == null)
            {
                DogCommon.SendError(player, HasDogRecordServer(player) ? "dogfaraway" : "nodog");
                return null;
            }
            return companion;
        }

        #endregion

        #region Right click: recall, or attack order while sneaking

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            EntityControls controls = byEntity.MountedOn?.Controls ?? byEntity.Controls;

            if (!controls.ShiftKey)
            {
                // Plain use: the vanilla flute, untouched. The only addition is a guard that lets the vanilla
                // code run only for the caller's own living dog that has the recall task (the vanilla code
                // would throw without the task).
                if (api.Side == EnumAppSide.Server && !CanRunVanillaRecall(byEntity)) return;
                base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
                return;
            }

            // Shift held: an attack order. Always claim the click so it does not fall through to the dog's
            // gear slots or to whatever else is under the crosshair.
            handling = EnumHandHandling.PreventDefault;

            if (api.Side != EnumAppSide.Server) return;
            if (!firstEvent) return;       // holding the button down is one order, not one every few ticks
            if ((byEntity as EntityPlayer)?.Player is not IServerPlayer player) return;

            long now = api.World.ElapsedMilliseconds;
            if (lastCommandMsByPlayerUid.TryGetValue(player.PlayerUID, out long last) && now >= last && now - last < CommandCooldownMs) return;
            lastCommandMsByPlayerUid[player.PlayerUID] = now;

            OrderAttack(player);
        }

        private bool CanRunVanillaRecall(EntityAgent byEntity)
        {
            if ((byEntity as EntityPlayer)?.Player is not IServerPlayer player) return false;

            var ownership = api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
            if (ownership?.OwnerShipsByPlayerUid == null) return false;
            if (!ownership.OwnerShipsByPlayerUid.TryGetValue(player.PlayerUID, out var byGroup) || byGroup == null) return true;
            if (!byGroup.TryGetValue(GroupCode, out EntityOwnership record) || record == null) return true;

            Entity owned = api.World.GetEntityById(record.EntityId);
            if (owned == null) return true;

            // Only the caller's own living, collared dog is ever called. The record and the dog's owner mark
            // normally agree; if they ever do not, nothing is called.
            if (!owned.Alive || DogCommon.GetOwnerUid(owned) != player.PlayerUID) return false;

            var taskManager = owned.GetBehavior<EntityBehaviorTaskAI>()?.TaskManager;
            return taskManager != null && taskManager.AllTasks.Any(task => task is AiTaskComeToOwner);
        }

        private void OrderAttack(IServerPlayer player)
        {
            EntityBehaviorDogCompanion companion = ResolveCompanion(player);
            if (companion == null) return;

            Entity dog = companion.entity;
            EntityPlayer eplr = player.Entity;

            // The target is found by the server along the player's line of sight. What the client claims
            // to be looking at is not trusted, and this reaches further than the normal interaction range.
            BlockSelection blockSel = null;
            EntitySelection entitySel = null;
            Vec3d from = eplr.Pos.XYZ.Add(eplr.LocalEyePos);
            api.World.RayTraceForSelection(from, eplr.Pos.Pitch, eplr.Pos.Yaw, AttackOrderLookRange, ref blockSel, ref entitySel,
                (pos, block) => block.CollisionBoxes != null && block.CollisionBoxes.Length > 0,      // grass and flowers do not hide a target
                e => e.EntityId != eplr.EntityId && e.EntityId != dog.EntityId && e is EntityAgent && e.Alive && e.IsInteractable);

            Entity target = entitySel?.Entity;
            if (target == null)
            {
                DogCommon.SendError(player, "attack-notarget");
                return;
            }

            string error = companion.TryOrderAttack(player, target);
            if (error != null)
            {
                DogCommon.SendError(player, error);
                return;
            }

            DogCommon.SendInfo(player, "attack", target.GetName());
        }

        #endregion

        #region Tool modes: stance and call-off

        public override SkillItem[] GetToolModes(ItemSlot slot, IClientPlayer forPlayer, BlockSelection blockSel)
        {
            return toolModes;
        }

        public override int GetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSelection)
        {
            // Shown as the highlighted entry of the tool mode dialog and as the HUD icon while the flute is held.
            if (api.Side != EnumAppSide.Client) return -1;

            Entity dog = FindOwnedDogClient();
            if (dog == null || byPlayer == null || DogCommon.GetOwnerUid(dog) != byPlayer.PlayerUID) return -1;
            return (int)DogCommon.GetStance(dog);
        }

        public override void SetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSelection, int toolMode)
        {
            // The client only sends the request. The dog's stance is changed by the server and comes back
            // through the dog's synced attributes.
            if (byPlayer is not IServerPlayer player) return;
            if (toolMode < 0 || toolMode > AttackToolMode) return;

            if (toolMode == AttackToolMode)
            {
                OrderAttack(player);
                return;
            }

            EntityBehaviorDogCompanion companion = ResolveCompanion(player);
            if (companion == null) return;

            if (toolMode == FollowToolMode || toolMode == StayToolMode)
            {
                bool follow = toolMode == FollowToolMode;
                string followError = companion.TrySetFollowing(player, follow);
                if (followError != null) DogCommon.SendError(player, followError);
                else DogCommon.SendInfo(player, follow ? "following" : "staying");
                return;
            }

            if (toolMode == CallOffToolMode)
            {
                string callOffError = companion.TryCallOff(player);
                if (callOffError != null) DogCommon.SendError(player, callOffError);
                else DogCommon.SendInfo(player, "calledoff");
                return;
            }

            EnumDogStance stance = (EnumDogStance)toolMode;
            string error = companion.TrySetStance(player, stance);
            if (error != null) DogCommon.SendError(player, error);
            else DogCommon.SendInfo(player, "stanceset", DogCommon.StanceName(stance, player.LanguageCode));
        }

        #endregion

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            WorldInteraction[] help = new WorldInteraction[]
            {
                new WorldInteraction()
                {
                    ActionLangCode = "wolftaming:heldhelp-dogflute-call",
                    MouseButton = EnumMouseButton.Right
                },
                new WorldInteraction()
                {
                    ActionLangCode = "wolftaming:heldhelp-dogflute-attack",
                    HotKeyCode = "shift",
                    MouseButton = EnumMouseButton.Right
                },
                new WorldInteraction()
                {
                    ActionLangCode = "wolftaming:heldhelp-dogflute-stance",
                    HotKeyCode = "toolmodeselect",
                    MouseButton = EnumMouseButton.None
                }
            };

            WorldInteraction[] baseHelp = base.GetHeldInteractionHelp(inSlot);
            return baseHelp == null ? help : help.Append(baseHelp);
        }
    }
}
