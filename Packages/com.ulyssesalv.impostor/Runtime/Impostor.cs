using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

namespace ImpostorPlugin
{
    /// <summary>Authoring settings. A baked prefab has no Impostor component.</summary>
    [DisallowMultipleComponent]
    [MovedFrom(true, "ImpostorPlugin", "ImposterSystem", "Impostor")]
    public sealed class Impostor : MonoBehaviour
    {
        [SerializeField] private int _atlasResolution = 1024;
        [SerializeField] private int _framesCount = 8;
        [SerializeField] private bool _isHemiSphere;

        [SerializeField] private bool _disableParallax;

        public bool DisableParallax => _disableParallax;
        public int AtlasResolution => _atlasResolution;
        public int FramesCount => _framesCount;
        public bool IsHemisphere => _isHemiSphere;
    }
}
