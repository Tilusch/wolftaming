using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WolfTaming
{
    public class Wolftaming : ModSystem
    {
        /// <summary>Server only: who recently hurt which player, and whom players recently hurt.</summary>
        public DogOwnerEvents OwnerEvents { get; private set; }

        public override void Start(ICoreAPI api)
        {
            base.Start(api);

            api.RegisterItemClass("dogtoy", typeof(ItemDogToy));
            api.RegisterItemClass("ItemDogCollar", typeof(ItemDogCollar));
            api.RegisterItemClass("ItemDogBoneFlute", typeof(ItemDogBoneFlute));

            api.RegisterEntityBehaviorClass("doggear", typeof(EntityBehaviorDogGear));
            api.RegisterEntityBehaviorClass("dogcompanion", typeof(EntityBehaviorDogCompanion));
            api.RegisterEntityBehaviorClass("doghandfeed", typeof(EntityBehaviorHandFeed));

            AiTaskRegistry.Register<AiTaskPlayFetch>("playfetch");
            AiTaskRegistry.Register<AiTaskStayCloseToShepherd>("stayclosetoshepherd");
            AiTaskRegistry.Register<AiTaskDogMeleeAttack>("dogmeleeattack");
            AiTaskRegistry.Register<AiTaskDogSeekEntity>("dogseekentity");
            AiTaskRegistry.Register<AiTaskDogFollowOwner>("dogfollowowner");
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            api.Event.PlayerCreate += player => GiveSecretDoggo(api, player);

            OwnerEvents = new DogOwnerEvents(api);
            OwnerEvents.Attach();
        }

        private void GiveSecretDoggo(ICoreServerAPI api, IServerPlayer player)
        {
            // Peachwolf updated the models -> Peachwolf gets his very own peach wolf
            if (player.PlayerUID == "eJNd6SdFvvE028GvnRfJM2Yp")
            {
                player.InventoryManager.TryGiveItemstack(new ItemStack(api.World.GetItem(new AssetLocation("wolftaming:creature-dog-peach-female"))));
            }
        }
    }
}
