using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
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
            api.RegisterEntityBehaviorClass("dognametag", typeof(EntityBehaviorDogNameTag));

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

            api.ChatCommands.Create("wolftaming")
                .WithDescription(Lang.Get("wolftaming:command-wolftaming-desc"))
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .BeginSubCommand("release")
                    .WithDescription(Lang.Get("wolftaming:command-release-desc"))
                    .HandleWith(args => OnReleaseCommand(api, args))
                .EndSubCommand();
        }

        /// <summary>
        /// Lets a player give up their dog without reaching its collar. Meant for a dog that can no longer be
        /// found; the normal way to release a dog is to take its collar off.
        /// </summary>
        private TextCommandResult OnReleaseCommand(ICoreServerAPI api, TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Lang.Get("wolftaming:dogerror-nodog"));

            var ownership = api.ModLoader.GetModSystem<ModSystemEntityOwnership>();
            if (ownership?.OwnerShipsByPlayerUid == null
                || !ownership.OwnerShipsByPlayerUid.TryGetValue(player.PlayerUID, out var byGroup)
                || byGroup == null
                || !byGroup.TryGetValue(DogCommon.OwnershipGroup, out EntityOwnership record))
            {
                return TextCommandResult.Error(Lang.GetL(player.LanguageCode, "wolftaming:dogerror-nodog"));
            }

            Entity dog = record == null ? null : api.World.GetEntityById(record.EntityId);
            if (dog != null && DogCommon.GetOwnerUid(dog) == player.PlayerUID)
            {
                // Loaded: release it properly. It keeps wearing its collar as a stray until someone claims it.
                ownership.RemoveOwnership(dog);
                dog.WatchedAttributes.RemoveAttribute(DogCommon.CollarOwnerAttribute);
                dog.GetBehavior<EntityBehaviorDogCompanion>()?.OnReleased();
            }

            if (byGroup.Remove(DogCommon.OwnershipGroup))
            {
                // Not loaded (or already gone): drop the record. The vanilla ownership check clears the
                // dog's own owner mark the next time it loads.
                api.Network.GetChannel("entityownership")?.SendPacket(new EntityOwnershipPacket() { OwnerShipByGroup = byGroup }, player);
            }

            return TextCommandResult.Success(Lang.GetL(player.LanguageCode, "wolftaming:doginfo-released"));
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
