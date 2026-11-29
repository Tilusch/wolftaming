using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming
{
    public class ItemDogBoneFlute : ItemFlute
    {
        private static readonly string[] CommandCodes =
            { "neutral", "passive", "protective", "aggressive", "attack", "calloff" };
        private SkillItem[] modes;

        public ItemDogBoneFlute()
        {
            GroupCode = DogEquipment.OwnershipGroup;
            HeldPriorityInteract = true;
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            if (api is not ICoreClientAPI client) return;

            modes = new SkillItem[CommandCodes.Length];
            for (int i = 0; i < modes.Length; i++)
            {
                string code = CommandCodes[i];
                modes[i] = new SkillItem
                {
                    Code = new AssetLocation("wolftaming", code),
                    Name = Lang.Get("wolftaming:dogcommand-" + code)
                }.WithLetterIcon(client, (i + 1).ToString());
            }
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            if (modes != null)
            {
                foreach (SkillItem mode in modes) mode.Dispose();
            }
            base.OnUnloaded(api);
        }

        public override SkillItem[] GetToolModes(ItemSlot slot, IClientPlayer player, BlockSelection selection) => modes;

        public override int GetToolMode(ItemSlot slot, IPlayer player, BlockSelection selection)
            => Math.Clamp(slot.Itemstack.Attributes.GetInt("toolMode"), 0, CommandCodes.Length - 1);

        public override void SetToolMode(ItemSlot slot, IPlayer player, BlockSelection selection, int toolMode)
        {
            if (toolMode < 0 || toolMode >= CommandCodes.Length) return;
            slot.Itemstack.Attributes.SetInt("toolMode", toolMode);
            slot.MarkDirty();
        }

        public override void GetHeldItemInfo(ItemSlot slot, StringBuilder description, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(slot, description, world, withDebugInfo);
            string code = CommandCodes[GetToolMode(slot, null, null)];
            description.AppendLine(Lang.Get("wolftaming:dogflute-selected", Lang.Get("wolftaming:dogcommand-" + code)));
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel,
            EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (byEntity is not EntityPlayer owner) return;
            if (!owner.Controls.ShiftKey)
            {
                base.OnHeldInteractStart(slot, owner, blockSel, entitySel, firstEvent, ref handling);
                return;
            }

            handling = EnumHandHandling.PreventDefault;
            if (api.Side != EnumAppSide.Server || !firstEvent || owner.Player is not IServerPlayer player) return;

            var combat = DogEquipment.GetOwnedDog(player, api.World)?.GetBehavior<DogCombat>();
            if (combat == null)
            {
                player.SendIngameError("dogunavailable", Lang.GetL(player.LanguageCode, "wolftaming:dogflute-unavailable"));
                return;
            }

            string command = CommandCodes[GetToolMode(slot, player, blockSel)];
            bool accepted = command switch
            {
                "neutral" => combat.SetStance(owner, DogStance.Neutral),
                "passive" => combat.SetStance(owner, DogStance.Passive),
                "protective" => combat.SetStance(owner, DogStance.Protective),
                "aggressive" => combat.SetStance(owner, DogStance.Aggressive),
                "attack" => entitySel?.Entity != null && combat.Attack(owner, entitySel.Entity),
                "calloff" => combat.CallOff(owner),
                _ => false
            };
            if (accepted)
            {
                player.SendLocalisedMessage(GlobalConstants.CurrentChatGroup, "wolftaming:dogflute-accepted",
                    Lang.GetL(player.LanguageCode, "wolftaming:dogcommand-" + command));
            }
            else
            {
                string reason = command == "attack" ? "attack-refused" : "unavailable";
                player.SendIngameError("dogcommandrefused", Lang.GetL(player.LanguageCode, "wolftaming:dogflute-" + reason));
            }
        }
    }
}
