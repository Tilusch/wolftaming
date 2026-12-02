using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace WolfTaming
{
    /// <summary>
    /// The four combat stances an owned dog can be in. The numeric values are saved with the dog
    /// and are also the tool mode indices of the Dog Bone Flute, so do not reorder them.
    /// </summary>
    public enum EnumDogStance
    {
        Passive = 0,
        Neutral = 1,
        Protective = 2,
        Aggressive = 3
    }

    /// <summary>Why a dog may attack a given entity. None means it may not.</summary>
    public enum EnumDogTargetReason
    {
        None = 0,
        Ordered,
        SelfDefense,
        OwnerDefense,
        OwnerAssist,
        Hunt
    }

    public static class DogCommon
    {
        /// <summary>
        /// Ownership group used with the vanilla entity ownership system. It differs from the elk's
        /// "mountableanimal" group, so one player can own an elk and a dog at the same time.
        /// </summary>
        public const string OwnershipGroup = "wolftaming-dog";

        /// <summary>Wearable category shared by collars and scarves.</summary>
        public const string CollarCategory = "collar-dog";

        /// <summary>Watched attribute (int) holding the <see cref="EnumDogStance"/> of an owned dog.</summary>
        public const string StanceAttribute = "wolftamingStance";

        /// <summary>Watched attribute (bool): true (or absent) = the dog follows its owner, false = it stays.</summary>
        public const string FollowAttribute = "wolftamingFollow";

        public static readonly string[] StanceLangKeys =
        {
            "wolftaming:dogstance-passive",
            "wolftaming:dogstance-neutral",
            "wolftaming:dogstance-protective",
            "wolftaming:dogstance-aggressive"
        };

        /// <summary>Player uid of the owner as recorded by the vanilla ownership system, or null when unowned.</summary>
        public static string GetOwnerUid(Entity entity)
        {
            return entity?.WatchedAttributes.GetTreeAttribute("ownedby")?.GetString("uid");
        }

        public static EnumDogStance GetStance(Entity entity)
        {
            int value = entity.WatchedAttributes.GetInt(StanceAttribute, (int)EnumDogStance.Neutral);
            if (value < (int)EnumDogStance.Passive || value > (int)EnumDogStance.Aggressive) return EnumDogStance.Neutral;
            return (EnumDogStance)value;
        }

        public static bool IsFollowing(Entity entity)
        {
            return entity.WatchedAttributes.GetBool(FollowAttribute, true);
        }

        public static string StanceName(EnumDogStance stance, string languageCode = null)
        {
            string key = StanceLangKeys[(int)stance];
            return languageCode == null ? Lang.Get(key) : Lang.GetL(languageCode, key);
        }

        /// <summary>Shows a red error line to the player. Server side only.</summary>
        public static void SendError(IServerPlayer player, string code, params object[] args)
        {
            if (player == null) return;
            player.SendIngameError("wolftaming-" + code, Lang.GetL(player.LanguageCode, "wolftaming:dogerror-" + code, args));
        }

        /// <summary>Shows an informational chat line to the player. Server side only.</summary>
        public static void SendInfo(IServerPlayer player, string code, params object[] args)
        {
            if (player == null) return;
            player.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(player.LanguageCode, "wolftaming:doginfo-" + code, args), EnumChatType.Notification);
        }
    }
}
