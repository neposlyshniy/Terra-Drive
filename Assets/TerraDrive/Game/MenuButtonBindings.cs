using UnityEngine;

namespace TerraDrive.Game
{
    [CreateAssetMenu(menuName = "Terra Drive/Menu button bindings")]
    public sealed class MenuButtonBindings : ScriptableObject
    {
        [Tooltip("Up, Down, Left, Right, Submit, Back/Pause. 0 is unassigned. Verify numbers on the actual wheel.")]
        public int[] buttons = new int[6];
    }
}
