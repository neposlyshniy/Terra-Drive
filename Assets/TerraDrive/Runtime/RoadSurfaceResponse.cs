using UnityEngine;
namespace TerraDrive.Environment
{
    [CreateAssetMenu(menuName="Terra Drive/Surface response")]
    public sealed class RoadSurfaceResponse:ScriptableObject
    {
        [Range(.25f,1)] public float forwardGrip=.58f,sidewaysGrip=.64f;
        [Range(0,.3f)] public float rollingResistance=.18f;
    }
}
