using Vintagestory.API.Common;

namespace WolfTaming
{
    /// <summary>
    /// Marks an item as a real dog collar. Putting one into a dog's collar slot claims the dog and taking it
    /// off releases it; that logic lives in <see cref="EntityBehaviorDogGear"/>. Scarves fit the same slot
    /// but are ordinary items, so a scarf alone never makes a dog yours.
    /// </summary>
    public class ItemDogCollar : Item
    {
    }
}
