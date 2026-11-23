using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.API.Unity.Worlds
{
    /// <summary>
    /// Optional component for Terrain objects to map TerrainLayers to explicit surface tags.
    /// </summary>
    [RequireComponent(typeof(Terrain))]
    public class TerrainSurfaceTagProvider : MonoBehaviour
    {
        [Serializable]
        public class LayerTagMapping
        {
            public TerrainLayer terrainLayer;
            public List<string> tags = new List<string>();
        }

        [Tooltip("Map specific TerrainLayer assets to custom tags.")]
        public List<LayerTagMapping> layerMappings = new List<LayerTagMapping>();

        [Tooltip("If true and a layer is mapped, ignores the raw TerrainLayer/Texture asset names.")]
        public bool overrideImplicitNames = true;

        public bool TryGetTagsForLayer(TerrainLayer layer, out List<string> mappedTags, out bool shouldOverride)
        {
            mappedTags = null;
            shouldOverride = overrideImplicitNames;

            if (layer == null) return false;

            for (int i = 0; i < layerMappings.Count; i++)
            {
                if (layerMappings[i].terrainLayer == layer)
                {
                    mappedTags = layerMappings[i].tags;
                    return true;
                }
            }

            return false;
        }
    }
}
