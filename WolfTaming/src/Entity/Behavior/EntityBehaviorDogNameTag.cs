using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace WolfTaming
{
    /// <summary>
    /// The vanilla name tag, except that a dog without a name is shown under its normal creature name
    /// instead of an empty one. Names given to dogs in older worlds stay visible.
    /// </summary>
    public class EntityBehaviorDogNameTag : EntityBehaviorNameTag
    {
        public EntityBehaviorDogNameTag(Entity entity) : base(entity)
        {
        }

        public override string GetName(ref EnumHandling handling)
        {
            if (string.IsNullOrEmpty(DisplayName)) return null;
            return base.GetName(ref handling);
        }
    }
}
